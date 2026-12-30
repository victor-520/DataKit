using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.IO;
using ExcelDataReader;
using MiniExcelLib;
using MiniExcelLib.OpenXml;

namespace DataKit.Excel;

/// <summary>
/// 隔离引擎、文件格式和内存预算
/// </summary>
internal static class ExcelCodec
{
    #region Field
    /// <summary>
    /// 输入文件的字节上限
    /// </summary>
    internal const int MaxBytes = 32 * 1024 * 1024;

    /// <summary>
    /// 所有表从 A1 展开后的坐标预算
    /// </summary>
    internal const int MaxCells = 1000000;
    #endregion

#if NET8_0_OR_GREATER
    #region Ctor
    /// <summary>
    /// 为旧版二进制工作簿启用 Windows 代码页
    /// </summary>
    static ExcelCodec() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    #endregion
#endif

    #region 工作簿读取
    /// <summary>
    /// 按扩展名选择文件格式并检查实际内容
    /// </summary>
    /// <param name="path">源路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>工作簿快照</returns>
    internal static async Task<ExcelWorkbook> OpenAsync(string path, CancellationToken token)
    {
        var binary = IsBinary(path, false);
        ExcelWorkbook? result = null;
        await DataFile
            .ReadAsync(
                path,
                async (s, t) =>
                {
                    result = await ReadAsync(s, path, binary, t).ConfigureAwait(false);
                },
                token
            )
            .ConfigureAwait(false);
        return result!;
    }

    /// <summary>
    /// 按流内容识别输入格式
    /// </summary>
    /// <param name="stream">源流</param>
    /// <param name="leaveOpen">是否保留流</param>
    /// <param name="token">取消令牌</param>
    /// <returns>工作簿快照</returns>
    internal static async Task<ExcelWorkbook> OpenAsync(
        Stream stream,
        bool leaveOpen,
        CancellationToken token
    )
    {
        ExcelWorkbook? result = null;
        await StreamGuard
            .UseAsync(
                stream,
                FileAccess.Read,
                async (s, t) =>
                {
                    result = await ReadAsync(s, null, null, t).ConfigureAwait(false);
                },
                token,
                leaveOpen
            )
            .ConfigureAwait(false);
        return result!;
    }

    /// <summary>
    /// 缓冲不可定位输入，解析各表并保留空行列的坐标
    /// </summary>
    /// <param name="source">源流</param>
    /// <param name="path">源路径</param>
    /// <param name="binary">是否要求二进制格式，空值自动识别</param>
    /// <param name="token">取消令牌</param>
    /// <param name="capture">模板模式保留同次读取的原包副本</param>
    /// <returns>工作簿快照</returns>
    internal static async Task<ExcelWorkbook> ReadAsync(
        Stream source,
        string? path,
        bool? binary,
        CancellationToken token,
        Action<byte[]>? capture = null
    )
    {
        using var data = new MemoryStream();
        var buffer = new byte[81920];
        int count;
        while (
            (count = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false))
            > 0
        )
        {
            CheckLimit(data.Length + count, MaxBytes);
            data.Write(buffer, 0, count);
        }
        data.Position = 0;
        try
        {
            using var reader = CreateReader(data, path, binary, buffer, token);
            var book = new ExcelWorkbook(path);
            long remaining = MaxCells;
            do
            {
                token.ThrowIfCancellationRequested();
                var sheet = book.AddSheet(reader.Name);
                int row = 0;
                long area = 0;
                while (reader.Read())
                {
                    token.ThrowIfCancellationRequested();
                    row++;
                    area = Math.Max(area, (long)row * reader.FieldCount);
                    CheckLimit(area, remaining);
                    for (int i = 0; i < reader.FieldCount; i++)
                    {
                        var value = reader.GetValue(i);
                        if (value != null && value != DBNull.Value)
                            sheet.SetValue(row, i + 1, value);
                    }
                }
                remaining -= area;
            } while (reader.NextResult());
            capture?.Invoke(data.ToArray());
            return book;
        }
        catch (Exception ex)
            when (ex is not (DataKitException or OperationCanceledException or OutOfMemoryException)
            )
        {
            throw new DataKitException(
                DataErrorCode.InvalidFormat,
                "无法解析 Excel 工作簿。",
                ex,
                path
            );
        }
    }

    /// <summary>
    /// 共享格式、解压预算与单遍读取配置
    /// </summary>
    /// <param name="data">从起点读取的源流</param>
    /// <param name="path">源文件名</param>
    /// <param name="binary">是否限定为旧格式</param>
    /// <param name="buffer">校验缓冲区</param>
    /// <param name="token">取消令牌</param>
    /// <returns>由调用方释放的读取器</returns>
    private static IExcelDataReader CreateReader(
        Stream data,
        string? path,
        bool? binary,
        byte[] buffer,
        CancellationToken token
    )
    {
        try
        {
            CheckLimit(data.Length, MaxBytes);
            var zip = data.ReadByte() == 80 && data.ReadByte() == 75;
            data.Position = 0;
            if (data.Length < 8 || binary == zip)
                throw new InvalidDataException("文件头与工作簿格式不符。");
            if (zip)
                ValidateArchive(data, buffer, token);
            data.Position = 0;
            var config = new ExcelReaderConfiguration { LeaveOpen = true, SinglePassMode = true };
            return zip
                ? ExcelReaderFactory.CreateOpenXmlReader(data, config)
                : ExcelReaderFactory.CreateBinaryReader(data, config);
        }
        catch (Exception ex)
            when (ex is not (DataKitException or OperationCanceledException or OutOfMemoryException)
            )
        {
            throw new DataKitException(
                DataErrorCode.InvalidFormat,
                "无法打开 Excel 工作簿。",
                ex,
                path
            );
        }
    }

    /// <summary>
    /// 在路径流有效期内处理选定工作表
    /// </summary>
    /// <param name="path">源文件</param>
    /// <param name="sheet">目标名称</param>
    /// <param name="consume">同步消费读取器</param>
    /// <param name="token">取消令牌</param>
    /// <returns>文件读取任务</returns>
    /// <param name="validating">仅校验时归类切换工作表的引擎异常</param>
    internal static Task VisitAsync(
        string path,
        string sheet,
        Action<IExcelDataReader> consume,
        CancellationToken token,
        bool validating = false
    )
    {
        var binary = IsBinary(path, false);
        return DataFile.ReadAsync(
            path,
            (stream, t) =>
            {
                using var reader = CreateReader(stream, path, binary, new byte[81920], t);
                do
                {
                    t.ThrowIfCancellationRequested();
                    if (string.Equals(sheet, reader.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        consume(reader);
                        return Task.CompletedTask;
                    }
                } while (validating ? NextSheet(reader, path) : reader.NextResult());
                throw new DataKitException(
                    DataErrorCode.SheetNotFound,
                    "找不到指定工作表。",
                    filePath: path,
                    location: new DataErrorLocation(sheetName: sheet)
                );
            },
            token
        );
    }

    /// <summary>
    /// 将切换工作表时的引擎结构错误转换为文件级诊断
    /// </summary>
    /// <param name="reader">工作簿读取器</param>
    /// <param name="path">文件路径</param>
    /// <returns>存在下一张表时为真</returns>
    private static bool NextSheet(IExcelDataReader reader, string path)
    {
        try
        {
            return reader.NextResult();
        }
        catch (Exception ex)
            when (ex
                    is not (
                        OperationCanceledException
                        or OutOfMemoryException
                        or DataKitException
                        or IOException
                    )
            )
        {
            throw new DataKitException(
                DataErrorCode.InvalidFormat,
                "无法解析后续工作表。",
                ex,
                path
            );
        }
    }
    #endregion

    #region 工作簿保存
    /// <summary>
    /// 校验目标后委托公共文件提交策略
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="workbook">源工作簿</param>
    /// <param name="options">保存策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>保存任务</returns>
    internal static Task SaveAsync(
        string path,
        ExcelWorkbook workbook,
        FileSaveOptions? options,
        CancellationToken token
    )
    {
        IsBinary(path, true);
        ValidateWorkbook(workbook);
        return DataFile.SaveAsync(path, (s, t) => WriteAsync(s, workbook, t), options, token);
    }

    /// <summary>
    /// 先在内存完成导出，再从当前位置写入目标流
    /// </summary>
    /// <param name="target">可写流</param>
    /// <param name="workbook">数据快照</param>
    /// <param name="token">取消令牌</param>
    /// <returns>导出任务</returns>
    internal static async Task WriteAsync(
        Stream target,
        ExcelWorkbook workbook,
        CancellationToken token
    )
    {
        ValidateWorkbook(workbook);
        var tables = new Dictionary<string, object>();
        try
        {
            long remaining = MaxCells;
            foreach (var sheet in workbook.Sheets)
            {
                token.ThrowIfCancellationRequested();
                var range = sheet.UsedRange;
                var table = new DataTable { Locale = CultureInfo.InvariantCulture };
                tables.Add(sheet.Name, table);
                if (range is not { } bounds)
                    continue;
                long area = (long)bounds.LastRow * bounds.LastColumn;
                CheckLimit(area, remaining);
                remaining -= area;
                for (int i = 1; i <= bounds.LastColumn; i++)
                    table.Columns.Add("C" + i, typeof(object));
                for (int row = 1; row <= bounds.LastRow; row++)
                {
                    token.ThrowIfCancellationRequested();
                    var values = new object?[bounds.LastColumn];
                    for (int col = 1; col <= bounds.LastColumn; col++)
                        values[col - 1] = ExcelWorksheet.ExportValue(sheet.GetValue(row, col));
                    table.Rows.Add(values);
                }
            }
            await ExportAsync(target, tables, token).ConfigureAwait(false);
        }
        finally
        {
            foreach (DataTable table in tables.Values)
                table.Dispose();
        }
    }

    /// <summary>
    /// 按行导出单表，验证成品后安全替换文件
    /// </summary>
    /// <param name="path">目标文件</param>
    /// <param name="sheet">工作表名</param>
    /// <param name="rows">延迟生成的记录</param>
    /// <param name="token">取消令牌</param>
    /// <returns>保存任务</returns>
    /// <param name="options">报告使用仅新建策略</param>
    internal static Task SaveRowsAsync(
        string path,
        string sheet,
        IEnumerable<Dictionary<string, object?>> rows,
        CancellationToken token,
        FileSaveOptions? options = null
    )
    {
        IsBinary(path, true);
        var tables = new Dictionary<string, object> { { sheet, rows } };
        return DataFile.SaveAsync(path, (s, t) => ExportAsync(s, tables, t), options, token);
    }

    /// <summary>
    /// 复用安全导出设置，在复制前检查压缩包
    /// </summary>
    /// <param name="target">输出流</param>
    /// <param name="tables">各工作表的数据源</param>
    /// <param name="token">取消令牌</param>
    /// <returns>写入任务</returns>
    private static async Task ExportAsync(
        Stream target,
        Dictionary<string, object> tables,
        CancellationToken token
    )
    {
        using var data = new MemoryStream();
        try
        {
            var settings = new OpenXmlConfiguration
            {
                AutoFilter = false,
                FreezeRowCount = 0,
                EnableWriteFilePath = false,
                EnableConvertByteArray = false,
                Culture = CultureInfo.InvariantCulture,
            };
            await MiniExcelV2
                .Exporters.GetOpenXmlExporter()
                .ExportAsync(
                    data,
                    tables,
                    printHeader: false,
                    configuration: settings,
                    cancellationToken: token
                )
                .ConfigureAwait(false);
            CheckLimit(data.Length, MaxBytes);
            data.Position = 0;
            ValidateArchive(data, new byte[81920], token);
        }
        catch (Exception ex)
            when (ex is not (DataKitException or OperationCanceledException or OutOfMemoryException)
            )
        {
            throw new DataKitException(DataErrorCode.SaveFailed, "无法生成 xlsx 工作簿。", ex);
        }
        token.ThrowIfCancellationRequested();
        data.Position = 0;
        await data.CopyToAsync(target, 81920, token).ConfigureAwait(false);
        if (target.CanSeek && target.Position < target.Length)
            target.SetLength(target.Position);
    }

    /// <summary>
    /// 拒绝保存缺少工作表的工作簿
    /// </summary>
    /// <param name="workbook">待保存的工作簿</param>
    private static void ValidateWorkbook(ExcelWorkbook workbook)
    {
        if (workbook == null)
            throw new ArgumentNullException(nameof(workbook));
        if (workbook.SheetCount == 0)
            throw new DataKitException(DataErrorCode.InvalidSheet, "至少需要一张工作表。");
    }
    #endregion

    #region 格式与限额
    /// <summary>
    /// 校验工作簿结构并按解压后的实际读取量累计预算
    /// </summary>
    /// <param name="data">位于起点的工作簿</param>
    /// <param name="buffer">复用的分块缓冲区</param>
    /// <param name="token">取消令牌</param>
    internal static void ValidateArchive(Stream data, byte[] buffer, CancellationToken token)
    {
        using var archive = new ZipArchive(data, ZipArchiveMode.Read, true);
        CheckLimit(archive.Entries.Count, 4096);
        if (
            archive.GetEntry("xl/workbook.xml") == null
            || archive.GetEntry("xl/vbaProject.bin") != null
        )
            throw new InvalidDataException("需要标准 xlsx 工作簿。");
        long remaining = 128L * 1024 * 1024;
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            CheckLimit(entry.Length, remaining);
            using var stream = entry.Open();
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
            {
                token.ThrowIfCancellationRequested();
                CheckLimit(count, remaining);
                remaining -= count;
            }
        }
    }

    /// <summary>
    /// 检查读写方向允许的扩展名
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="writing">是否写入</param>
    /// <returns>读取 xls 时为真</returns>
    internal static bool IsBinary(string path, bool writing)
    {
        if (path == null)
            throw new ArgumentNullException(nameof(path));
        if (string.IsNullOrWhiteSpace(path) || Directory.Exists(path))
            throw new ArgumentException("需要文件路径。", nameof(path));
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!writing && string.Equals(ext, ".xls", StringComparison.OrdinalIgnoreCase))
            return true;
        throw new DataKitException(
            DataErrorCode.UnsupportedFormat,
            "仅支持读取 xls、xlsx 和写入 xlsx。",
            filePath: path
        );
    }

    /// <summary>
    /// 在展开数据前检查剩余预算
    /// </summary>
    /// <param name="count">本次用量</param>
    /// <param name="limit">可用额度</param>
    internal static void CheckLimit(long count, long limit)
    {
        if (count > limit)
            throw new DataKitException(
                DataErrorCode.ResourceLimitExceeded,
                "工作簿超出大小、条目数或单元格预算。"
            );
    }
    #endregion
}
