using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DataKit.Core.IO;

/// <summary>
/// 校验流能力并按约定释放资源
/// </summary>
internal static class StreamGuard
{
    #region 流访问
    /// <summary>
    /// 从当前位置访问流，校验通过后按所有权约定处理成功、异常和取消
    /// </summary>
    /// <param name="stream">输入或输出流</param>
    /// <param name="access">回调所需的访问能力</param>
    /// <param name="action">不得关闭或保留流的回调</param>
    /// <param name="token">取消令牌</param>
    /// <param name="leaveOpen">默认由调用方释放流</param>
    /// <returns>表示流操作及必要清理的任务</returns>
    /// <exception cref="NotSupportedException">流不支持所需操作</exception>
    internal static async Task UseAsync(
        Stream stream,
        FileAccess access,
        Func<Stream, CancellationToken, Task> action,
        CancellationToken token = default,
        bool leaveOpen = true
    )
    {
        if (stream == null)
            throw new ArgumentNullException(nameof(stream));
        if (action == null)
            throw new ArgumentNullException(nameof(action));
        if (access is not (FileAccess.Read or FileAccess.Write or FileAccess.ReadWrite))
            throw new ArgumentOutOfRangeException(nameof(access));
        Exception? failure = null;
        try
        {
            if (
                (access & FileAccess.Read) != 0 && !stream.CanRead
                || (access & FileAccess.Write) != 0 && !stream.CanWrite
            )
                throw new NotSupportedException("流不支持指定的访问方式。");
            token.ThrowIfCancellationRequested();
            await action(stream, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            if (!leaveOpen)
            {
                try
                {
                    stream.Dispose();
                }
                catch (Exception cleanup) when (failure != null)
                {
                    failure.Data["DataKit.DisposeError"] = cleanup;
                }
            }
        }
    }
    #endregion
}
