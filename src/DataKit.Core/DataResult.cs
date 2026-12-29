using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading.Tasks;

namespace DataKit.Core;

/// <summary>
/// 已完成的数据操作结果，取消和调用错误仍通过异常报告
/// </summary>
/// <remarks>仅包装单次操作，不改变流的所有权、文件提交策略或延迟执行时机。异步操作请使用 RunAsync。</remarks>
public class DataResult
{
    #region Prop
    /// <summary>
    /// 操作是否成功，与返回值是否为空无关
    /// </summary>
    public bool IsSuccess => Exception == null;

    /// <summary>
    /// 失败分类，成功时为空
    /// </summary>
    public DataErrorCode? ErrorCode { get; }

    /// <summary>
    /// 异常消息，成功时为空字符串
    /// </summary>
    public string Message => Exception?.Message ?? string.Empty;

    /// <summary>
    /// 失败涉及的文件路径，成功或未知时为空
    /// </summary>
    public string? FilePath { get; }

    /// <summary>
    /// 原数据异常提供的位置，无法定位时为空
    /// </summary>
    public DataErrorLocation? Location => (Exception as DataKitException)?.Location;

    /// <summary>
    /// 保留内部异常链的原始异常，成功时为空
    /// </summary>
    public Exception? Exception { get; }
    #endregion


    #region Ctor
    /// <summary>
    /// 从同一个异常推导状态和诊断信息
    /// </summary>
    /// <param name="error">操作抛出的异常，成功时为空</param>
    /// <param name="filePath">备用路径</param>
    internal DataResult(Exception? error, string? filePath)
    {
        if (error == null)
            return;

        // 异常筛选器内抛出的异常会被运行时忽略，在进入处理器后恢复取消。
        for (var cause = error.InnerException; cause != null; cause = cause.InnerException)
            if (cause is OperationCanceledException)
                ExceptionDispatchInfo.Capture(cause).Throw();

        Exception = error;
        FilePath =
            (error as DataKitException)?.FilePath
            ?? (error as FileNotFoundException)?.FileName
            ?? filePath;
        ErrorCode = error switch
        {
            DataKitException data => data.ErrorCode,
            FileNotFoundException or DirectoryNotFoundException => DataErrorCode.FileNotFound,
            UnauthorizedAccessException => DataErrorCode.AccessDenied,
            DecoderFallbackException or EncoderFallbackException => DataErrorCode.InvalidEncoding,
            IOException io
                when io.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021) =>
                DataErrorCode.FileInUse,
            IOException => DataErrorCode.IoFailed,
            _ => throw new ArgumentException("不支持的异常类型。", nameof(error)),
        };
    }
    #endregion


    #region 执行数据操作
    /// <summary>
    /// 同步执行无返回值的数据操作，将数据和文件错误转换为结果
    /// </summary>
    /// <param name="operation">同步操作，请在此完成延迟枚举</param>
    /// <param name="filePath">异常未提供路径时使用的文件名或路径，可为空</param>
    /// <returns>操作结果</returns>
    /// <exception cref="ArgumentNullException">未提供操作</exception>
    /// <exception cref="OperationCanceledException">操作已取消</exception>
    /// <example><code>var result = DataResult.Run(() =&gt; JsonData.Write(path, 42), path);</code></example>
    public static DataResult Run(Action operation, string? filePath = null)
    {
        if (operation == null)
            throw new ArgumentNullException(nameof(operation));

        try
        {
            operation();
            return new DataResult(null, null);
        }
        catch (Exception error) when (CanConvert(error))
        {
            return new DataResult(error, filePath);
        }
    }

    /// <summary>
    /// 同步执行有返回值的数据操作，将数据和文件错误转换为结果
    /// </summary>
    /// <typeparam name="T">操作返回的类型，可包含空值</typeparam>
    /// <param name="operation">同步操作，请在此完成延迟枚举</param>
    /// <param name="filePath">异常未提供路径时使用的文件名或路径，可为空</param>
    /// <returns>操作结果，成功时保留原值</returns>
    /// <exception cref="ArgumentNullException">未提供操作</exception>
    /// <exception cref="OperationCanceledException">操作已取消</exception>
    /// <example><code>var result = DataResult.Run(() =&gt; JsonData.Read&lt;int&gt;(path), path);</code></example>
    /// <exception cref="ArgumentException">操作返回任务，应使用 RunAsync</exception>
    public static DataResult<T> Run<T>(Func<T> operation, string? filePath = null)
    {
        if (operation == null)
            throw new ArgumentNullException(nameof(operation));

        if (typeof(Task).IsAssignableFrom(typeof(T)))
            throw new ArgumentException("异步操作请使用 RunAsync。", nameof(operation));

        try
        {
            return new DataResult<T>(operation(), null, null);
        }
        catch (Exception error) when (CanConvert(error))
        {
            return new DataResult<T>(default, error, filePath);
        }
    }

    /// <summary>
    /// 异步等待无返回值的数据操作，将数据和文件错误转换为结果
    /// </summary>
    /// <param name="operation">返回任务的操作，取消令牌传给底层方法</param>
    /// <param name="filePath">异常未提供路径时使用的文件名或路径，可为空</param>
    /// <returns>包含操作结果的任务</returns>
    /// <exception cref="ArgumentNullException">未提供操作</exception>
    /// <exception cref="OperationCanceledException">操作已取消</exception>
    /// <example><code>var result = await DataResult.RunAsync(() =&gt; JsonData.WriteAsync(path, 42), path);</code></example>
    public static async Task<DataResult> RunAsync(Func<Task> operation, string? filePath = null)
    {
        if (operation == null)
            throw new ArgumentNullException(nameof(operation));

        try
        {
            await operation().ConfigureAwait(false);
            return new DataResult(null, null);
        }
        catch (Exception error) when (CanConvert(error))
        {
            return new DataResult(error, filePath);
        }
    }

    /// <summary>
    /// 异步等待有返回值的数据操作，将数据和文件错误转换为结果
    /// </summary>
    /// <typeparam name="T">操作返回的类型，可包含空值</typeparam>
    /// <param name="operation">返回任务的操作，取消令牌传给底层方法</param>
    /// <param name="filePath">异常未提供路径时使用的文件名或路径，可为空</param>
    /// <returns>包含操作结果的任务，成功时保留原值</returns>
    /// <exception cref="ArgumentNullException">未提供操作</exception>
    /// <exception cref="OperationCanceledException">操作已取消</exception>
    /// <example><code>var result = await DataResult.RunAsync(() =&gt; JsonData.ReadAsync&lt;int&gt;(path), path);</code></example>
    public static async Task<DataResult<T>> RunAsync<T>(
        Func<Task<T>> operation,
        string? filePath = null
    )
    {
        if (operation == null)
            throw new ArgumentNullException(nameof(operation));

        try
        {
            return new DataResult<T>(await operation().ConfigureAwait(false), null, null);
        }
        catch (Exception error) when (CanConvert(error))
        {
            return new DataResult<T>(default, error, filePath);
        }
    }
    #endregion


    #region 异常筛选
    /// <summary>
    /// 仅转换已知操作错误，排除格式引擎包装的程序错误和严重异常
    /// </summary>
    /// <param name="error">操作抛出的异常</param>
    /// <returns>是否可转换为失败结果</returns>
    private static bool CanConvert(Exception error)
    {
        if (
            error
            is not (
                DataKitException
                or IOException
                or UnauthorizedAccessException
                or DecoderFallbackException
                or EncoderFallbackException
            )
        )
            return false;

        for (var cause = error.InnerException; cause != null; cause = cause.InnerException)
        {
            if (
                cause
                is OutOfMemoryException
                    or StackOverflowException
                    or AccessViolationException
                    or ArgumentNullException
                    or ArgumentOutOfRangeException
                    or NullReferenceException
                    or IndexOutOfRangeException
                    or ObjectDisposedException
                    or AggregateException
                    or System.Threading.ThreadAbortException
            )
                return false;
        }

        return true;
    }
    #endregion
}

/// <summary>
/// 带返回值的数据操作结果
/// </summary>
/// <typeparam name="T">成功时的返回类型</typeparam>
public sealed class DataResult<T> : DataResult
{
    #region Prop
    /// <summary>
    /// 成功时为原值，允许为空或默认值，失败时为默认值。请先检查 <see cref="DataResult.IsSuccess"/>
    /// </summary>
    public T? Value { get; }
    #endregion


    #region Ctor
    /// <summary>
    /// 仅在操作成功时保留返回值
    /// </summary>
    /// <param name="value">操作返回值</param>
    /// <param name="error">操作异常，成功时为空</param>
    /// <param name="filePath">备用路径</param>
    internal DataResult(T? value, Exception? error, string? filePath)
        : base(error, filePath)
    {
        Value = error == null ? value : default;
    }
    #endregion
}
