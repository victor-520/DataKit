using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;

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
}
