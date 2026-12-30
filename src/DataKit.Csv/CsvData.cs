using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.IO;

namespace DataKit.Csv;

/// <summary>
/// 默认 CSV 服务的静态入口
/// </summary>
public static class CsvData
{
    #region Prop
    /// <summary>
    /// 无状态共享实例
    /// </summary>
    public static ICsvService Default { get; } = new CsvService();
    #endregion

    #region 持续写入
    /// <summary>
    /// 独占打开记录追加会话，已有文件先完整校验
    /// </summary>
    /// <typeparam name="T">对象、数组或列表行类型</typeparam>
    /// <param name="path">文件路径，父目录须存在</param>
    /// <param name="options">会话设置，默认直接写入</param>
    /// <param name="token">打开阶段取消令牌</param>
    /// <returns>调用方负责释放的写入器</returns>
    public static CsvWriteSession<T> OpenWriter<T>(
        string path,
        CsvSessionOptions? options = null,
        CancellationToken token = default
    ) => OpenWriterAsync<T>(path, options, token).GetAwaiter().GetResult();

    /// <summary>
    /// 异步独占打开记录追加会话，已有文件先完整校验
    /// </summary>
    /// <typeparam name="T">对象、数组或列表行类型</typeparam>
    /// <param name="path">文件路径，父目录须存在</param>
    /// <param name="options">会话设置，默认直接写入</param>
    /// <param name="token">打开阶段取消令牌</param>
    /// <returns>调用方负责释放的写入器</returns>
    public static Task<CsvWriteSession<T>> OpenWriterAsync<T>(
        string path,
        CsvSessionOptions? options = null,
        CancellationToken token = default
    ) => CsvWriteSession<T>.Open(path, null, options ?? new(), token);

    /// <summary>
    /// 独占打开表行追加会话，已有文件先完整校验
    /// </summary>
    /// <param name="path">文件路径，父目录须存在</param>
    /// <param name="schema">提供列定义的源表，调用方保留所有权</param>
    /// <param name="options">会话设置，默认直接写入</param>
    /// <param name="token">打开阶段取消令牌</param>
    /// <returns>调用方负责释放的写入器</returns>
    public static CsvWriteSession<DataRow> OpenTableWriter(
        string path,
        DataTable schema,
        CsvSessionOptions? options = null,
        CancellationToken token = default
    ) => OpenTableWriterAsync(path, schema, options, token).GetAwaiter().GetResult();

    /// <summary>
    /// 异步独占打开表行追加会话，已有文件先完整校验
    /// </summary>
    /// <param name="path">文件路径，父目录须存在</param>
    /// <param name="schema">提供列定义的源表，调用方保留所有权</param>
    /// <param name="options">会话设置，默认直接写入</param>
    /// <param name="token">打开阶段取消令牌</param>
    /// <returns>调用方负责释放的写入器</returns>
    public static Task<CsvWriteSession<DataRow>> OpenTableWriterAsync(
        string path,
        DataTable schema,
        CsvSessionOptions? options = null,
        CancellationToken token = default
    ) =>
        CsvWriteSession<DataRow>.Open(
            path,
            schema ?? throw new System.ArgumentNullException(nameof(schema)),
            options ?? new(),
            token
        );
    #endregion

    #region 记录与表格读写
    /// <inheritdoc cref="ICsvService.Read{T}(CsvInput,CsvOptions,CancellationToken)" />
    public static IEnumerable<T> Read<T>(
        CsvInput source,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.Read<T>(source, options, token);

    /// <inheritdoc cref="ICsvService.ReadAsync{T}(CsvInput,CsvOptions,CancellationToken)" />
    public static IAsyncEnumerable<T> ReadAsync<T>(
        CsvInput source,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.ReadAsync<T>(source, options, token);

    /// <inheritdoc cref="ICsvService.ReadTable(CsvInput,DataTable,CsvOptions,CancellationToken)" />
    public static DataTable ReadTable(
        CsvInput source,
        DataTable? schema = null,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.ReadTable(source, schema, options, token);

    /// <inheritdoc cref="ICsvService.ReadTableAsync(CsvInput,DataTable,CsvOptions,CancellationToken)" />
    public static Task<DataTable> ReadTableAsync(
        CsvInput source,
        DataTable? schema = null,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.ReadTableAsync(source, schema, options, token);

    /// <inheritdoc cref="ICsvService.Write{T}(CsvOutput,IEnumerable{T},CsvOptions,CancellationToken)" />
    public static void Write<T>(
        CsvOutput target,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.Write<T>(target, rows, options, token);

    /// <inheritdoc cref="ICsvService.WriteAsync{T}(CsvOutput,IEnumerable{T},CsvOptions,CancellationToken)" />
    public static Task WriteAsync<T>(
        CsvOutput target,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.WriteAsync<T>(target, rows, options, token);

    /// <inheritdoc cref="ICsvService.WriteAsync{T}(CsvOutput,IAsyncEnumerable{T},CsvOptions,CancellationToken)" />
    public static Task WriteAsync<T>(
        CsvOutput target,
        IAsyncEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.WriteAsync<T>(target, rows, options, token);

    /// <inheritdoc cref="ICsvService.WriteTable(CsvOutput,DataTable,CsvOptions,CancellationToken)" />
    public static void WriteTable(
        CsvOutput target,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.WriteTable(target, table, options, token);

    /// <inheritdoc cref="ICsvService.WriteTableAsync(CsvOutput,DataTable,CsvOptions,CancellationToken)" />
    public static Task WriteTableAsync(
        CsvOutput target,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.WriteTableAsync(target, table, options, token);

    /// <inheritdoc cref="ICsvService.Append{T}(string,IEnumerable{T},CsvOptions,CancellationToken)" />
    public static void Append<T>(
        string path,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.Append<T>(path, rows, options, token);

    /// <inheritdoc cref="ICsvService.AppendAsync{T}(string,IEnumerable{T},CsvOptions,CancellationToken)" />
    public static Task AppendAsync<T>(
        string path,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.AppendAsync<T>(path, rows, options, token);

    /// <inheritdoc cref="ICsvService.AppendAsync{T}(string,IAsyncEnumerable{T},CsvOptions,CancellationToken)" />
    public static Task AppendAsync<T>(
        string path,
        IAsyncEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.AppendAsync<T>(path, rows, options, token);

    /// <inheritdoc cref="ICsvService.AppendTable(string,DataTable,CsvOptions,CancellationToken)" />
    public static void AppendTable(
        string path,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.AppendTable(path, table, options, token);

    /// <inheritdoc cref="ICsvService.AppendTableAsync(string,DataTable,CsvOptions,CancellationToken)" />
    public static Task AppendTableAsync(
        string path,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Default.AppendTableAsync(path, table, options, token);
    #endregion

    #region 导入校验
    /// <summary>
    /// 逐行验证对象，默认遇首错停止，不接管外部流，取消时抛出异常
    /// </summary>
    /// <typeparam name="T">记录类型</typeparam>
    /// <param name="source">输入路径、流或文本读取器</param>
    /// <param name="rules">导入规则</param>
    /// <param name="validation">收集和保留策略</param>
    /// <param name="options">输入与映射约定</param>
    /// <param name="token">取消令牌</param>
    /// <returns>统计、错误及按需保留的有效记录</returns>
    public static Task<ImportResult<T>> ValidateAsync<T>(
        CsvInput source,
        ImportRules<T>? rules = null,
        ImportOptions? validation = null,
        CsvOptions? options = null,
        CancellationToken token = default
    )
        where T : new() => CsvService.ValidateAsync(source, rules, validation, options, token);

    /// <summary>
    /// 新建带标题的安全文本报告，可替换说明列，目标存在时失败
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="errors">错误记录</param>
    /// <param name="format">自定义说明生成器</param>
    /// <param name="token">取消令牌</param>
    /// <returns>报告写入任务</returns>
    public static Task WriteErrorsAsync(
        string path,
        IEnumerable<ImportError> errors,
        Func<ImportError, string>? format = null,
        CancellationToken token = default
    )
    {
        if (errors == null)
            throw new ArgumentNullException(nameof(errors));
        return WriteAsync<string[]>(
            path,
            errors.Select(error => error.Fields(format)),
            new CsvOptions
            {
                Headers = ImportError.Headers,
                Save = new() { Mode = FileSaveMode.CreateNew },
            },
            token
        );
    }
    #endregion
}
