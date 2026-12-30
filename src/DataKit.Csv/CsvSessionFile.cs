using System;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CsvHelper;
using DataKit.Core;
using DataKit.Core.IO;
using DataKit.Core.Text;

namespace DataKit.Csv;

/// <summary>
/// 持有独占文件及固定格式，生产端只编码，消费端独占写入和轮换
/// </summary>
internal sealed class CsvSessionFile : IDisposable
{
    #region Field
    /// <summary>
    /// 关闭前始终预留的入口路径
    /// </summary>
    private readonly string origin;

    /// <summary>
    /// 会话内固定的刷新与轮换约定
    /// </summary>
    private readonly CsvSessionOptions settings;

    /// <summary>
    /// 复用历史校验得到的列宽和映射
    /// </summary>
    private readonly CsvLayout layout;

    /// <summary>
    /// 严格编码，已有文件以检测结果为准
    /// </summary>
    private readonly Encoding encoding;

    /// <summary>
    /// 仅由生产端访问的单记录转义缓冲
    /// </summary>
    private readonly StringWriter text = new();

    /// <summary>
    /// 保留底层文本目标的 CSV 引擎
    /// </summary>
    private readonly CsvWriter csv;

    /// <summary>
    /// 新文件标记及表头
    /// </summary>
    private readonly byte[] prefix;

    /// <summary>
    /// 首次写入前补齐的标记、标题或尾行分隔符
    /// </summary>
    private byte[] start;

    /// <summary>
    /// 当前独占文件
    /// </summary>
    private FileStream stream;

    /// <summary>
    /// 当前文件的期望字节数
    /// </summary>
    private long length;

    /// <summary>
    /// 当前文件是否已有数据行
    /// </summary>
    private bool hasRows;

    /// <summary>
    /// 当前分片所属本地日期
    /// </summary>
    private DateTime day;

    /// <summary>
    /// 本会话已轮换次数
    /// </summary>
    private int index;
    #endregion

    #region Prop
    /// <summary>
    /// 打开时校验过的逻辑行数，含表头
    /// </summary>
    internal long History { get; }

    /// <summary>
    /// 已完成文件流写入的记录数
    /// </summary>
    internal long Written => Interlocked.Read(ref written);
    private long written;

    /// <summary>
    /// 已完成刷新操作的累计条数
    /// </summary>
    internal long Flushed => Interlocked.Read(ref flushed);
    private long flushed;

    /// <summary>
    /// 已成功请求磁盘同步的累计条数
    /// </summary>
    internal long Synced => Interlocked.Read(ref synced);
    private long synced;

    /// <summary>
    /// 上次成功刷新以来的时间
    /// </summary>
    internal TimeSpan Elapsed =>
        TimeSpan.FromSeconds(
            (Stopwatch.GetTimestamp() - Interlocked.Read(ref lastFlush))
                / (double)Stopwatch.Frequency
        );
    private long lastFlush = Stopwatch.GetTimestamp();
    #endregion

    #region Ctor
    /// <summary>
    /// 固定编码、行尾和首条写入前缀
    /// </summary>
    /// <param name="file">已定位到末尾的流</param>
    /// <param name="settings">会话配置</param>
    /// <param name="layout">行映射</param>
    /// <param name="encoding">严格编码</param>
    /// <param name="count">历史逻辑行数</param>
    /// <param name="separator">是否需补行尾</param>
    /// <param name="newline">实际行尾</param>
    /// <param name="bom">新文件使用的标记</param>
    private CsvSessionFile(
        FileStream file,
        CsvSessionOptions settings,
        CsvLayout layout,
        Encoding encoding,
        long count,
        bool separator,
        string newline,
        byte[] bom
    )
    {
        stream = file;
        origin = file.Name;
        this.settings = settings;
        this.layout = layout;
        this.encoding = encoding;
        History = count;
        length = file.Length;
        hasRows = count > layout.Prefix.Length;
        day =
            length > 0 && settings.RotateDaily
                ? File.GetLastWriteTime(origin).Date
                : DateTime.Today;
        csv = CsvService.CreateWriter(text, settings.Format, newline);
        try
        {
            using var buffer = new MemoryStream();
            foreach (var line in layout.Prefix)
            {
                var bytes = Encode(line);
                buffer.Write(bytes, 0, bytes.Length);
            }
            var header = buffer.ToArray();
            prefix = new byte[bom.Length + header.Length];
            bom.CopyTo(prefix, 0);
            header.CopyTo(prefix, bom.Length);
            start =
                length == 0 ? prefix
                : count == 0 ? header
                : separator ? encoding.GetBytes(newline)
                : Array.Empty<byte>();
        }
        catch
        {
            csv.Dispose();
            throw;
        }
    }
    #endregion

    #region Override IDisposable
    /// <summary>
    /// 即使关闭失败也撤销当前分片与入口路径的预留
    /// </summary>
    public void Dispose()
    {
        try
        {
            csv.Dispose();
        }
        finally
        {
            try
            {
                stream.Dispose();
            }
            finally
            {
                DataFile.Release(stream.Name);
                if (index > 0)
                    DataFile.Release(origin);
            }
        }
    }
    #endregion

    #region 打开与历史校验
    /// <summary>
    /// 预留路径并且只在打开非空文件时执行历史扫描
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="type">数据行类型</param>
    /// <param name="table">可选表结构</param>
    /// <param name="settings">会话参数</param>
    /// <param name="token">打开取消令牌</param>
    /// <returns>负责释放预留的文件对象</returns>
    internal static async Task<CsvSessionFile> Open(
        string path,
        Type type,
        DataTable? table,
        CsvSessionOptions settings,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        settings.Validate();
        var format = settings.Format;
        var layout = new CsvLayout(type, format, path, false, table);
        var encoding = EncodingResolver.ResolveWrite(format.Encoding);
        var full = DataFile.Reserve(path);
        FileStream? file = null;
        try
        {
            file = OpenFile(full, FileMode.OpenOrCreate);
            long count = 0;
            bool separator = false;
            var newline = format.NewLine;
            byte[] bom = encoding.GetPreamble();
            if (file.Length > 0)
            {
                (encoding, count, separator, newline) = await CsvService
                    .Inspect(file, layout, format, full, true, token)
                    .ConfigureAwait(false);
                bom = EncodingResolver
                    .ResolveWrite(
                        new TextEncodingOptions
                        {
                            Encoding = encoding,
                            EmitBom = format.Encoding.EmitBom,
                        }
                    )
                    .GetPreamble();
            }
            token.ThrowIfCancellationRequested();
            return new CsvSessionFile(
                file,
                settings,
                layout,
                encoding,
                count,
                separator,
                newline,
                bom
            );
        }
        catch
        {
            try
            {
                file?.Dispose();
            }
            finally
            {
                DataFile.Release(full);
            }
            throw;
        }
    }

    /// <summary>
    /// 禁止共享写入和删除，轮换仅允许新建
    /// </summary>
    /// <param name="path">预留路径</param>
    /// <param name="mode">打开方式</param>
    /// <returns>会话拥有的缓冲文件流</returns>
    private static FileStream OpenFile(string path, FileMode mode) =>
        new(path, mode, FileAccess.ReadWrite, FileShare.None, 65536, true);
    #endregion

    #region 记录编码
    /// <summary>
    /// 入队前固定记录内容，避免调用端复用同一可变对象
    /// </summary>
    /// <param name="item">非空行</param>
    /// <param name="number">本会话从一开始的记录序号</param>
    /// <returns>带行尾的完整字节</returns>
    internal byte[] Prepare(object item, long number)
    {
        if (item == null)
            throw new ArgumentNullException(nameof(item));
        return Encode(layout.Encode(item, Math.Max(History, layout.Prefix.Length) + number));
    }

    /// <summary>
    /// 按普通追加规则转义，并在文件写入前拒绝不可表示的字符
    /// </summary>
    /// <param name="fields">已转换的逻辑字段</param>
    /// <returns>编码后的单条记录</returns>
    private byte[] Encode(string[] fields)
    {
        text.GetStringBuilder().Clear();
        CsvService.WriteFields(csv, fields);
        csv.EndRecord();
        csv.Flush();
        try
        {
            return encoding.GetBytes(text.ToString());
        }
        catch (EncoderFallbackException ex)
        {
            throw new DataKitException(
                DataErrorCode.InvalidEncoding,
                "目标编码不能表示导出字符。",
                ex,
                origin
            );
        }
    }
    #endregion

    #region 文件提交
    /// <summary>
    /// 使用单调时钟更新刷新基准，允许定时任务并发读取
    /// </summary>
    internal void ResetClock() => Interlocked.Exchange(ref lastFlush, Stopwatch.GetTimestamp());

    /// <summary>
    /// 在两条记录之间判断轮换，提交期间不响应取消
    /// </summary>
    /// <param name="row">包含行尾的完整记录</param>
    /// <returns>写入及可选刷新任务</returns>
    internal async ValueTask Append(byte[] row)
    {
        var today = settings.RotateDaily ? DateTime.Today : day;
        if (
            today != day
            || (
                settings.MaxBytes > 0
                && hasRows
                && length > settings.MaxBytes - start.Length - row.Length
            )
        )
            Rotate(DateTime.Today);
        if (start.Length > 0)
        {
            await stream.WriteAsync(start, 0, start.Length).ConfigureAwait(false);
            length += start.Length;
            start = Array.Empty<byte>();
        }
        await stream.WriteAsync(row, 0, row.Length).ConfigureAwait(false);
        length += row.Length;
        hasRows = true;
        Interlocked.Increment(ref written);
        if (
            settings.FlushEvery > 0 && Written - Flushed >= settings.FlushEvery
            || settings.FlushInterval != TimeSpan.Zero && Elapsed >= settings.FlushInterval
        )
            Flush(settings.FlushToDisk);
    }

    /// <summary>
    /// 刷新并检查流与路径长度，任一不一致即停止会话
    /// </summary>
    /// <param name="disk">是否请求操作系统同步磁盘</param>
    internal void Flush(bool disk)
    {
        stream.Flush(disk);
        if (stream.Length != length || new FileInfo(stream.Name).Length != length)
            throw new IOException("持续写入文件长度异常。");
        Interlocked.Exchange(ref flushed, Written);
        if (disk)
            Interlocked.Exchange(ref synced, Written);
        ResetClock();
    }

    /// <summary>
    /// 原分片同步后独占新建下一文件，名称冲突直接失败
    /// </summary>
    /// <param name="today">新分片日期</param>
    private void Rotate(DateTime today)
    {
        Flush(true);
        int next = checked(index + 1);
        var path = DataFile.Reserve(
            settings.RotationPath == null
                ? Path.Combine(
                    Path.GetDirectoryName(origin)!,
                    Path.GetFileNameWithoutExtension(origin)
                        + today.ToString(
                            "-yyyyMMdd-",
                            System.Globalization.CultureInfo.InvariantCulture
                        )
                        + next.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)
                        + Path.GetExtension(origin)
                )
                : settings.RotationPath(origin, today, next)
        );
        FileStream? replacement = null;
        try
        {
            replacement = OpenFile(path, FileMode.CreateNew);
            stream.Dispose();
        }
        catch
        {
            try
            {
                replacement?.Dispose();
            }
            finally
            {
                DataFile.Release(path);
            }
            throw;
        }
        if (index > 0)
            DataFile.Release(stream.Name);
        stream = replacement;
        index = next;
        length = 0;
        day = today;
        hasRows = false;
        start = prefix;
    }
    #endregion
}
