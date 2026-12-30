using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CsvHelper;
using DataKit.Core;
using DataKit.Core.IO;
using DataKit.Core.Text;

namespace DataKit.Csv;

/// <summary>
/// 无状态 CSV 服务，可直接注册为 ICsvService 单例
/// </summary>
public sealed class CsvService : ICsvService
{
    #region Override ICsvService
    /// <inheritdoc />
    public IEnumerable<T> Read<T>(
        CsvInput source,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Sync(Records<T>(source, options ?? new(), null, false, token));

    /// <inheritdoc />
    public IAsyncEnumerable<T> ReadAsync<T>(
        CsvInput source,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Records<T>(source, options ?? new(), null, true, token);

    /// <inheritdoc />
    public DataTable ReadTable(
        CsvInput source,
        DataTable? schema = null,
        CsvOptions? options = null,
        CancellationToken token = default
    )
    {
        var table = schema?.Clone() ?? new DataTable();
        foreach (var _ in Sync(Records<DataRow>(source, options ?? new(), table, false, token))) { }
        return table;
    }

    /// <inheritdoc />
    public async Task<DataTable> ReadTableAsync(
        CsvInput source,
        DataTable? schema = null,
        CsvOptions? options = null,
        CancellationToken token = default
    )
    {
        var table = schema?.Clone() ?? new DataTable();
        await foreach (
            var _ in Records<DataRow>(source, options ?? new(), table, true, token)
                .ConfigureAwait(false)
        ) { }
        return table;
    }

    /// <inheritdoc />
    public void Write<T>(
        CsvOutput target,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) =>
        Save(target, Sequence(rows), null, options ?? new(), false, false, token)
            .GetAwaiter()
            .GetResult();

    /// <inheritdoc />
    public Task WriteAsync<T>(
        CsvOutput target,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Save(target, Sequence(rows), null, options ?? new(), false, true, token);

    /// <inheritdoc />
    public Task WriteAsync<T>(
        CsvOutput target,
        IAsyncEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Save(target, rows, null, options ?? new(), false, true, token);

    /// <inheritdoc />
    public void WriteTable(
        CsvOutput target,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    ) =>
        Save(
                target,
                Sequence(
                    (table ?? throw new ArgumentNullException(nameof(table))).Rows.Cast<DataRow>()
                ),
                table,
                options ?? new(),
                false,
                false,
                token
            )
            .GetAwaiter()
            .GetResult();

    /// <inheritdoc />
    public Task WriteTableAsync(
        CsvOutput target,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    ) =>
        Save(
            target,
            Sequence(
                (table ?? throw new ArgumentNullException(nameof(table))).Rows.Cast<DataRow>()
            ),
            table,
            options ?? new(),
            false,
            true,
            token
        );

    /// <inheritdoc />
    public void Append<T>(
        string path,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) =>
        Save(path, Sequence(rows), null, options ?? new(), true, false, token)
            .GetAwaiter()
            .GetResult();

    /// <inheritdoc />
    public Task AppendAsync<T>(
        string path,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Save(path, Sequence(rows), null, options ?? new(), true, true, token);

    /// <inheritdoc />
    public Task AppendAsync<T>(
        string path,
        IAsyncEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    ) => Save(path, rows, null, options ?? new(), true, true, token);

    /// <inheritdoc />
    public void AppendTable(
        string path,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    ) =>
        Save(
                path,
                Sequence(
                    (table ?? throw new ArgumentNullException(nameof(table))).Rows.Cast<DataRow>()
                ),
                table,
                options ?? new(),
                true,
                false,
                token
            )
            .GetAwaiter()
            .GetResult();

    /// <inheritdoc />
    public Task AppendTableAsync(
        string path,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    ) =>
        Save(
            path,
            Sequence(
                (table ?? throw new ArgumentNullException(nameof(table))).Rows.Cast<DataRow>()
            ),
            table,
            options ?? new(),
            true,
            true,
            token
        );
    #endregion

    #region 导入校验
    /// <summary>
    /// 校验期间复用异步解析器，保留调用者传入的流或文本读取器
    /// </summary>
    /// <typeparam name="T">记录类型</typeparam>
    /// <param name="source">输入路径、流或文本读取器</param>
    /// <param name="rules">导入规则</param>
    /// <param name="validation">收集和保留策略</param>
    /// <param name="options">输入与映射约定</param>
    /// <param name="token">取消令牌</param>
    /// <returns>统计、错误及按需保留的有效记录</returns>
    internal static async Task<ImportResult<T>> ValidateAsync<T>(
        CsvInput source,
        ImportRules<T>? rules,
        ImportOptions? validation,
        CsvOptions? options,
        CancellationToken token
    )
        where T : new()
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));
        var run = new ImportRun<T>(rules, validation, source.Path, null, token);
        var operation = await DataResult
            .RunAsync(
                async () =>
                {
                    await foreach (
                        var _ in Records<T>(source, options ?? new(), null, true, token, run)
                            .ConfigureAwait(false)
                    ) { }
                },
                source.Path
            )
            .ConfigureAwait(false);
        return run.Finish(operation);
    }
    #endregion


    #region 流式读取
    /// <summary>
    /// 以同步 I/O 模式逐次拉取记录，提前退出时释放内部资源
    /// </summary>
    /// <typeparam name="T">记录类型</typeparam>
    /// <param name="rows">同步模式的记录源</param>
    /// <returns>延迟枚举</returns>
    private static IEnumerable<T> Sync<T>(IAsyncEnumerable<T> rows)
    {
        var e = rows.GetAsyncEnumerator();
        try
        {
            while (true)
            {
                // net472 将已取消的 ValueTask 转成 Task 时会丢失原令牌。
                var next = e.MoveNextAsync();
                bool found = next.IsCompleted
                    ? next.GetAwaiter().GetResult()
                    : next.AsTask().GetAwaiter().GetResult();
                if (!found)
                    yield break;
                yield return e.Current;
            }
        }
        finally
        {
            e.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// 枚举期间持有文件句柄，逐行绑定到目标类型
    /// </summary>
    /// <typeparam name="T">目标记录</typeparam>
    /// <param name="source">输入来源</param>
    /// <param name="options">格式约定</param>
    /// <param name="table">数据表接收器</param>
    /// <param name="asyncIO">是否使用异步 I/O</param>
    /// <param name="token">取消令牌</param>
    /// <returns>逐条转换的结果</returns>
    /// <param name="run">可选的逐行校验状态</param>
    private static async IAsyncEnumerable<T> Records<T>(
        CsvInput source,
        CsvOptions options,
        DataTable? table,
        bool asyncIO,
        [EnumeratorCancellation] CancellationToken token,
        ImportRun<T>? run = null
    )
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));
        token.ThrowIfCancellationRequested();
        var path = source.Path;
        var layout = new CsvLayout(typeof(T), options, path, true, table);
        using var file =
            path == null
                ? null
                : new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    16384,
                    asyncIO
                );
        using var reader =
            source.Text == null
                ? await CsvBytes
                    .Open(file ?? source.Stream!, options.Encoding, path, asyncIO, token)
                    .ConfigureAwait(false)
                : null;
        using var csv = OpenCsv(source.Text ?? reader!, options, run == null);
        long row = 0;
        int headerRow = options.HeaderRow;
        var dataStart = options.DataStartRow ?? headerRow;
        string[]? fields = null;
        while (await Next(csv, path, row + 1, asyncIO, token).ConfigureAwait(false))
        {
            row++;
            if (row < headerRow)
                continue;
            if (row == headerRow && options.HasHeader)
            {
                try
                {
                    layout.Bind(Fields(csv));
                }
                catch (DataKitException ex) when (run != null)
                {
                    var l = ex.Location;
                    throw new DataKitException(
                        ex.ErrorCode,
                        ex.Message,
                        ex,
                        path,
                        new(
                            row,
                            l?.ColumnNumber,
                            l?.ColumnName,
                            memberPath: l?.MemberPath,
                            lineNumber: csv.LineNumber
                        )
                    );
                }
                continue;
            }
            if (row < dataStart)
                continue;
            run?.Begin(row, csv.LineNumber);
            try
            {
                layout.CheckWidth(csv.FieldCount, row);
            }
            catch (DataKitException ex)
                when (run != null && ex.ErrorCode == DataErrorCode.ColumnMismatch)
            {
                run!.Width(ex);
                if (run.Stopped)
                    yield break;
                continue;
            }
            // 行宽已校验，Decode 只读取字段，缓冲区由本次枚举独享。
            fields ??= new string[csv.FieldCount];
            var item = layout.Decode<T>(Fields(csv, fields), row, run);
            if (run == null)
                yield return item;
            else
            {
                run.End(item);
                if (run.Stopped)
                    yield break;
            }
        }
        if ((row > 0 || run != null) && options.HasHeader && row < headerRow)
            throw new DataKitException(
                DataErrorCode.MissingColumn,
                "未找到绑定表头。",
                filePath: path,
                location: new(headerRow)
            );
    }

    /// <summary>
    /// 禁用分隔符猜测和容错恢复，统一由模块处理标题与行宽
    /// </summary>
    /// <param name="text">文本来源</param>
    /// <param name="options">格式约定</param>
    /// <returns>不接管文本对象的解析器</returns>
    /// <param name="skipEmpty">严格读取沿用解析器原有的空行策略</param>
    private static CsvReader OpenCsv(TextReader text, CsvOptions options, bool skipEmpty = true) =>
        CsvReader.Create(
            text,
            new CsvReaderOptions
            {
                Separator = options.Delimiter,
                HasHeader = false,
                DetectSeparatorHint = false,
                TrimWhitespace = false,
                MalformedData = CsvMalformedDataHandling.Throw,
                IncludeValuesInExceptions = false,
                TrackLineNumbers = true,
                SkipEmptyLines = skipEmpty,
            },
            true
        );

    /// <summary>
    /// 在复用解析缓冲区前复制当前记录
    /// </summary>
    /// <param name="csv">已定位的解析器</param>
    /// <param name="buffer">可复用的等宽字段数组，标题单独分配</param>
    /// <returns>解引号后的字段</returns>
    private static string[] Fields(CsvReader csv, string[]? buffer = null)
    {
        var fields = buffer ?? new string[csv.FieldCount];
        for (int i = 0; i < fields.Length; i++)
            fields[i] = csv.GetString(i);
        return fields;
    }

    /// <summary>
    /// 推进到下一条逻辑记录并统一格式与编码诊断
    /// </summary>
    /// <param name="csv">当前解析器</param>
    /// <param name="path">文件路径</param>
    /// <param name="row">预期记录号</param>
    /// <param name="asyncIO">是否异步读取</param>
    /// <param name="token">取消令牌</param>
    /// <returns>是否还有记录</returns>
    private static async ValueTask<bool> Next(
        CsvReader csv,
        string? path,
        long row,
        bool asyncIO,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var found = asyncIO ? await csv.ReadAsync(token).ConfigureAwait(false) : csv.Read();
            token.ThrowIfCancellationRequested();
            return found;
        }
        catch (CsvFormatException ex)
        {
            throw new DataKitException(
                DataErrorCode.InvalidFormat,
                "CSV 记录格式无效。",
                ex,
                path,
                new(
                    row,
                    ex.FieldIndex >= 0 ? ex.FieldIndex + 1 : null,
                    lineNumber: ex.LineNumber > 0 ? ex.LineNumber : null
                )
            );
        }
        catch (DecoderFallbackException ex)
        {
            throw new DataKitException(
                DataErrorCode.InvalidEncoding,
                "CSV 包含无效字节。",
                ex,
                path
            );
        }
    }
    #endregion

    #region 目标写入
    /// <summary>
    /// 将同步来源接入同一逐条写入流程
    /// </summary>
    /// <typeparam name="T">输入记录</typeparam>
    /// <param name="rows">同步集合</param>
    /// <returns>无预取记录源</returns>
    private static IAsyncEnumerable<T> Sequence<T>(IEnumerable<T> rows)
    {
        // 在打开覆盖目标前检查引用，仅将枚举推迟到写入时。
        if (rows == null)
            throw new ArgumentNullException(nameof(rows));
        return Enumerate();

        async IAsyncEnumerable<T> Enumerate()
        {
            await Task.CompletedTask.ConfigureAwait(false);
            foreach (var item in rows)
                yield return item;
        }
    }

    /// <summary>
    /// 按目标种类分配文件锁、提交策略和编码责任
    /// </summary>
    /// <typeparam name="T">记录类型</typeparam>
    /// <param name="target">输出描述</param>
    /// <param name="rows">逐条输入</param>
    /// <param name="table">可选表结构</param>
    /// <param name="options">写入约定</param>
    /// <param name="append">是否追加</param>
    /// <param name="asyncIO">是否异步写入</param>
    /// <param name="token">取消令牌</param>
    /// <returns>完成写入与刷新后的任务</returns>
    private static Task Save<T>(
        CsvOutput target,
        IAsyncEnumerable<T> rows,
        DataTable? table,
        CsvOptions options,
        bool append,
        bool asyncIO,
        CancellationToken token
    )
    {
        if (target == null)
            throw new ArgumentNullException(nameof(target));
        if (rows == null)
            throw new ArgumentNullException(nameof(rows));
        token.ThrowIfCancellationRequested();
        var path = target.Path;
        var layout = new CsvLayout(typeof(T), options, path, false, table);
        if (target.Text != null)
            return Emit(
                target.Text,
                rows,
                layout,
                options,
                0,
                false,
                options.NewLine,
                asyncIO,
                token
            );
        var encoding = EncodingResolver.ResolveWrite(options.Encoding);
        async Task WriteBytes(Stream stream, CancellationToken ct)
        {
            long count = 0;
            bool separator = false;
            string newline = options.NewLine;
            try
            {
                if (append && stream.Length > 0)
                {
                    (encoding, count, separator, newline) = await Inspect(
                            stream,
                            layout,
                            options,
                            path,
                            asyncIO,
                            ct
                        )
                        .ConfigureAwait(false);
                }
                using var writer = new StreamWriter(stream, encoding, 16384, true);
                await Emit(writer, rows, layout, options, count, separator, newline, asyncIO, ct)
                    .ConfigureAwait(false);
            }
            catch (EncoderFallbackException ex)
            {
                throw new DataKitException(
                    DataErrorCode.InvalidEncoding,
                    "目标编码不能表示导出字符。",
                    ex,
                    path
                );
            }
        }
        if (path != null)
            return append
                ? DataFile.AppendAsync(path, WriteBytes, token)
                : DataFile.SaveAsync(path, WriteBytes, options.Save, token);
        return StreamGuard.UseAsync(target.Stream!, FileAccess.Write, WriteBytes, token);
    }

    /// <summary>
    /// 流式验证历史文件并定位追加点，调用方须持有独占流
    /// </summary>
    /// <param name="stream">非空文件流</param>
    /// <param name="layout">输出列映射</param>
    /// <param name="options">格式约定</param>
    /// <param name="path">诊断路径</param>
    /// <param name="asyncIO">是否异步读取</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>严格编码、逻辑行数、是否缺行尾和续写行尾</returns>
    internal static async Task<(
        Encoding Encoding,
        long Count,
        bool Separator,
        string NewLine
    )> Inspect(
        Stream stream,
        CsvLayout layout,
        CsvOptions options,
        string? path,
        bool asyncIO,
        CancellationToken ct
    )
    {
        long count = 0;
        bool separator = false;
        string newline = options.NewLine;
        using var reader = await CsvBytes
            .Open(stream, options.Encoding, path, asyncIO, ct)
            .ConfigureAwait(false);
        var encoding = reader.CurrentEncoding;
        using var csv = OpenCsv(reader, options);
        while (await Next(csv, path, count + 1, asyncIO, ct).ConfigureAwait(false))
        {
            count++;
            if (count <= layout.Prefix.Length)
            {
                if (!Fields(csv).SequenceEqual(layout.Prefix[(int)count - 1]))
                    throw new DataKitException(
                        DataErrorCode.ColumnMismatch,
                        "追加表头与原文件不一致。",
                        filePath: path,
                        location: new(count)
                    );
                continue;
            }
            layout.CheckWidth(csv.FieldCount, count);
        }
        if (count > 0 && count < layout.Prefix.Length)
            throw new DataKitException(
                DataErrorCode.ColumnMismatch,
                "历史文件标题不完整。",
                filePath: path
            );
        if (count > 0)
        {
            var ending = await Ending(stream, encoding, ct).ConfigureAwait(false);
            separator = ending == null;
            newline = ending ?? newline;
        }
        stream.Position = stream.Length;
        return (encoding, count, separator, newline);
    }

    /// <summary>
    /// 为普通输出和持续会话统一创建转义引擎
    /// </summary>
    /// <param name="text">文本目标</param>
    /// <param name="options">格式约定</param>
    /// <param name="newline">实际行尾</param>
    /// <returns>保持文本目标打开的引擎</returns>
    internal static CsvWriter CreateWriter(TextWriter text, CsvOptions options, string newline) =>
        CsvWriter.Create(
            text,
            new CsvWriterOptions
            {
                Separator = options.Delimiter,
                HasHeader = false,
                NewLine = newline,
                ValidateFieldCount = options.LeadingRows.Count == 0,
            },
            true
        );

    /// <summary>
    /// 写入字段并保留单列空串记录
    /// </summary>
    /// <param name="csv">转义引擎</param>
    /// <param name="fields">已完成格式转换的字段</param>
    internal static void WriteFields(CsvWriter csv, string[] fields)
    {
        for (int i = 0; i < fields.Length; i++)
            csv.WriteField(
                fields[i],
                fields.Length == 1 && fields[i] == "" ? CsvQuoting.Always : CsvQuoting.WhenNeeded
            );
    }

    /// <summary>
    /// 检查原文件末尾的编码字节，无终止符时由首条新增记录补齐
    /// </summary>
    /// <param name="stream">已校验的文件</param>
    /// <param name="encoding">原始编码</param>
    /// <param name="token">取消令牌</param>
    /// <returns>已有行尾或空引用</returns>
    private static async Task<string?> Ending(
        Stream stream,
        Encoding encoding,
        CancellationToken token
    )
    {
        var tail = new byte[(int)Math.Min(4, stream.Length)];
        stream.Position = stream.Length - tail.Length;
        int n = 0;
        while (n < tail.Length)
        {
            int read = await stream
                .ReadAsync(tail, n, tail.Length - n, token)
                .ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException();
            n += read;
        }
        foreach (var ending in new[] { "\r\n", "\n", "\r" })
        {
            var bytes = encoding.GetBytes(ending);
            if (
                tail.Length >= bytes.Length
                && tail.Skip(tail.Length - bytes.Length).SequenceEqual(bytes)
            )
                return ending;
        }
        return null;
    }

    /// <summary>
    /// 逐行导出，只有新增记录时才补原文缺失的行尾
    /// </summary>
    /// <typeparam name="T">输入类型</typeparam>
    /// <param name="text">文本输出</param>
    /// <param name="rows">数据来源</param>
    /// <param name="layout">列映射</param>
    /// <param name="options">格式选项</param>
    /// <param name="count">已有逻辑记录数</param>
    /// <param name="separator">是否需要补行尾</param>
    /// <param name="newline">新增行使用的行尾</param>
    /// <param name="asyncIO">是否异步写入</param>
    /// <param name="token">取消令牌</param>
    /// <returns>完成刷新后的任务</returns>
    private static async Task Emit<T>(
        TextWriter text,
        IAsyncEnumerable<T> rows,
        CsvLayout layout,
        CsvOptions options,
        long count,
        bool separator,
        string newline,
        bool asyncIO,
        CancellationToken token
    )
    {
        using var csv = CreateWriter(text, options, newline);
        async ValueTask WriteRow(string[] fields)
        {
            WriteFields(csv, fields);
            if (asyncIO)
                await csv.EndRecordAsync(token).ConfigureAwait(false);
            else
                csv.EndRecord();
        }
        token.ThrowIfCancellationRequested();
        if (count == 0)
        {
            foreach (var line in layout.Prefix)
            {
                await WriteRow(line).ConfigureAwait(false);
                count++;
            }
        }
        await foreach (var item in rows.WithCancellation(token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            if (item == null)
                throw new ArgumentException("记录不能为 null。", nameof(rows));
            var fields = layout.Encode(item, ++count);
            if (separator)
            {
                if (asyncIO)
                    await text.WriteAsync(newline).ConfigureAwait(false);
                else
                    text.Write(newline);
                separator = false;
            }
            await WriteRow(fields).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();
        if (asyncIO)
        {
            await csv.FlushAsync(token).ConfigureAwait(false);
            await text.FlushAsync().ConfigureAwait(false);
        }
        else
        {
            csv.Flush();
            text.Flush();
        }
    }
    #endregion
}
