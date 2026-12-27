using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.IO;
using Xunit;

namespace DataKit.Excel.Tests;

/// <summary>
/// 验证工作簿格式、坐标和资源所有权
/// </summary>
public sealed class ExcelTests
{
    #region 数据往返
    /// <summary>
    /// 多表数据保留类型转换、有效范围和空白位置
    /// </summary>
    [Fact]
    public async Task RoundTrip()
    {
        IExcelService service = new ExcelService();
        var book = service.Create();
        book.AddSheet("空表");
        var s = book.AddSheet("A&B");
        var date = new DateTime(2025, 11, 12, 13, 14, 15, 123);
        var id = Guid.NewGuid();
        object[] values =
        {
            "00001234567890123456",
            true,
            -123,
            1.25f,
            Math.PI,
            decimal.MaxValue,
            date,
            DayOfWeek.Monday,
            id,
            long.MinValue,
            ulong.MaxValue,
            "  ",
            "=1+2",
            false,
            0,
        };
        for (int i = 0; i < values.Length; i++)
            s.SetValue(3, i + 2, values[i]);
        s.SetValue(5, 2, (int?)42);
        using var stream = new MemoryStream();
        await service.SaveAsync(stream, book);
        stream.Position = 0;
        var copy = await service.OpenAsync(stream);
        Assert.True(stream.CanRead);
        Assert.Equal(2, copy.SheetCount);
        Assert.Null(copy.GetSheet(1).UsedRange);
        var r = copy.GetSheet("a&b");
        Assert.Same(r, copy.GetSheet(2));
        Assert.Equal((3, 2, 5, 16), r.UsedRange!.Value);
        Assert.True(r.IsColumnEmpty(1));
        Assert.True(r.IsRowEmpty(4));
        Assert.False(r.IsRowEmpty(5));
        Assert.Null(r.GetValue<int?>(4, 2));
        Assert.Equal(42, r.GetValue<int?>(5, 2));
        Assert.Equal(values[0], r.GetValue(3, 2));
        Assert.True(r.GetValue<bool>(3, 3));
        Assert.Equal(-123, r.GetValue<int>(3, 4));
        Assert.Equal(1.25f, r.GetValue<float>(3, 5));
        Assert.Equal(Math.PI, r.GetValue<double>(3, 6));
        Assert.Equal(decimal.MaxValue, r.GetValue<decimal>(3, 7));
        Assert.Equal(date, r.GetValue<DateTime>(3, 8));
        Assert.Equal(DayOfWeek.Monday, r.GetValue<DayOfWeek>(3, 9));
        Assert.Equal(id, r.GetValue<Guid?>(3, 10));
        Assert.Equal(long.MinValue, r.GetValue<long>(3, 11));
        Assert.Equal(ulong.MaxValue, r.GetValue<ulong>(3, 12));
        Assert.Equal("  ", r.GetValue(3, 13));
        Assert.Equal("=1+2", r.GetValue(3, 14));
        Assert.False(r.GetValue<bool>(3, 15));
        Assert.Equal(0, r.GetValue<int>(3, 16));
    }

    /// <summary>
    /// 用 BIFF2 的 BOF、INTEGER 和 EOF 记录独立验证旧格式
    /// </summary>
    [Fact]
    public void BinaryWorkbook()
    {
        using var stream = new MemoryStream(
            new byte[]
            {
                9,
                0,
                4,
                0,
                2,
                0,
                16,
                0,
                2,
                0,
                9,
                0,
                1,
                0,
                2,
                0,
                0,
                0,
                0,
                42,
                0,
                10,
                0,
                0,
                0,
            }
        );
        Assert.Equal(42, ExcelData.Open(stream).GetSheet(1).GetValue<int>(2, 3));
    }

    /// <summary>
    /// 故意过时的缓存不重算，无缓存按空白处理
    /// </summary>
    [Fact]
    public void FormulaCache()
    {
        var book = ExcelData.Create();
        book.AddSheet("公式");
        using var stream = new MemoryStream();
        ExcelData.Save(stream, book);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            using var output = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            output.SetLength(0);
            using var writer = new StreamWriter(output);
            writer.Write(
                """<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1"><f>1+2</f><v>99</v></c><c r="B1"><f>1+2</f></c></row></sheetData></worksheet>"""
            );
        }
        stream.Position = 0;
        var snapshot = ExcelData.Open(stream);
        var sheet = snapshot.GetSheet(1);
        Assert.Equal(99, sheet.GetValue<int>(1, 1));
        Assert.True(sheet.IsCellEmpty(1, 2));
        stream.Position = 0;
        ExcelData.Save(stream, snapshot);
        using var saved = new ZipArchive(stream, ZipArchiveMode.Read);
        using var xml = new StreamReader(saved.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        Assert.DoesNotContain("1+2", xml.ReadToEnd());
    }
    #endregion

    #region 工作表边界
    /// <summary>
    /// 校验名称、序号、移除及有效范围收缩
    /// </summary>
    [Fact]
    public void Sheets()
    {
        var book = ExcelData.Create();
        var s = book.AddSheet("A");
        book.AddSheet("B");
        Assert.Throws<DataKitException>(() => book.AddSheet("a"));
        Assert.Throws<DataKitException>(() => book.RenameSheet(1, "B"));
        Assert.Throws<DataKitException>(() => book.AddSheet("a/b"));
        book.RenameSheet(1, "新表");
        book.RemoveSheet(2);
        Assert.Same(s, book.GetSheet("新表"));
        Assert.Equal(
            DataErrorCode.SheetNotFound,
            Assert.Throws<DataKitException>(() => book.GetSheet(0)).ErrorCode
        );
        Assert.Throws<DataKitException>(() => book.GetSheet("B"));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.SetValue(0, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.GetValue(1, 16385));
        s.SetValue(1, 1, "x");
        s.SetValue(1048576, 16384, false);
        s.SetValue(1048576, 16384, null);
        Assert.Equal((1, 1, 1, 1), s.UsedRange!.Value);
        s.SetValue(1, 1, "");
        Assert.Null(s.UsedRange);
    }

    /// <summary>
    /// 校验非法标量和错误位置
    /// </summary>
    [Fact]
    public void InvalidValues()
    {
        var book = ExcelData.Create();
        using var stream = new MemoryStream();
        Assert.Throws<DataKitException>(() => ExcelData.Save(stream, book));
        var s = book.AddSheet("测量");
        Assert.Throws<ArgumentException>(() => s.SetValue(1, 1, double.NaN));
        Assert.Throws<ArgumentException>(() => s.SetValue(1, 1, new object()));
        s.SetValue(2, 3, "abc");
        var ex = Assert.Throws<DataKitException>(() => s.GetValue<int>(2, 3));
        Assert.Equal(DataErrorCode.ConversionFailed, ex.ErrorCode);
        Assert.Equal(2, ex.Location!.RowNumber);
        Assert.Equal(3, ex.Location.ColumnNumber);
        Assert.Equal(s.Name, ex.Location.SheetName);
        Assert.Throws<DataKitException>(() => s.GetValue<bool>(1, 1));
    }
    #endregion

    #region 文件与流
    /// <summary>
    /// 在解析工作表之前拒绝超出条目预算的压缩包
    /// </summary>
    [Fact]
    public void ArchiveLimit()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            for (int i = 0; i <= 4096; i++)
                archive.CreateEntry("item" + i);
        }
        stream.Position = 0;
        Assert.Equal(
            DataErrorCode.ResourceLimitExceeded,
            Assert.Throws<DataKitException>(() => ExcelData.Open(stream)).ErrorCode
        );
        Assert.True(stream.CanRead);
    }

    /// <summary>
    /// 非整数浮点值与带时区和亚毫秒精度的日期保留有效数字
    /// </summary>
    [Fact]
    public void Precision()
    {
        var book = ExcelData.Create();
        var sheet = book.AddSheet("精度");
        var date = new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc).AddTicks(7);
        sheet.SetValue(1, 1, date);
        sheet.SetValue(1, 2, 1.2345678f);
        using var stream = new MemoryStream();
        ExcelData.Save(stream, book);
        stream.Position = 0;
        var copy = ExcelData.Open(stream).GetSheet(1);
        Assert.Equal(date.ToBinary(), copy.GetValue<DateTime>(1, 1).ToBinary());
        Assert.Equal(1.2345678f, copy.GetValue<float>(1, 2));
    }

    /// <summary>
    /// 验证偏移、截断和成功后关闭
    /// </summary>
    [Fact]
    public void StreamOwnership()
    {
        var book = ExcelData.Create();
        book.AddSheet("表").SetValue(1, 1, "数据");
        using var stream = new MemoryStream();
        stream.WriteByte(10);
        stream.SetLength(100000);
        ExcelData.Save(stream, book);
        Assert.Equal(stream.Length, stream.Position);
        Assert.True(stream.Length < 100000);
        stream.Position = 1;
        Assert.Equal("数据", ExcelData.Open(stream, false).GetSheet(1).GetValue(1, 1));
        Assert.False(stream.CanRead);
        using var output = new MemoryStream();
        ExcelData.Save(output, book, false);
        Assert.False(output.CanWrite);
    }

    /// <summary>
    /// 损坏输入、能力不足及取消后依约释放
    /// </summary>
    [Fact]
    public async Task FailureDisposes()
    {
        using var bad = new MemoryStream(new byte[32]);
        Assert.Equal(
            DataErrorCode.InvalidFormat,
            Assert.Throws<DataKitException>(() => ExcelData.Open(bad, false)).ErrorCode
        );
        Assert.False(bad.CanRead);
        using var readOnly = new MemoryStream(new byte[0], false);
        Assert.Throws<NotSupportedException>(() =>
            ExcelData.Save(readOnly, ExcelData.Create(), false)
        );
        Assert.False(readOnly.CanRead);
        using var canceled = new MemoryStream();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ExcelData.OpenAsync(canceled, false, new CancellationToken(true))
        );
        Assert.False(canceled.CanRead);
    }

    /// <summary>
    /// 验证提交策略、占用冲突、失败回滚及句柄释放
    /// </summary>
    [Fact]
    public void FileLifecycle()
    {
        var dir = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))
        );
        var path = Path.Combine(dir.FullName, "data.xlsx");
        try
        {
            var book = ExcelData.Create();
            var s = book.AddSheet("S");
            s.SetValue(1, 1, 1);
            ExcelData.Save(path, book);
            Assert.Throws<IOException>(() =>
                ExcelData.Save(path, book, new FileSaveOptions { Mode = FileSaveMode.CreateNew })
            );
            var original = File.ReadAllBytes(path);
            s.SetValue(1001, 1000, 3);
            Assert.Equal(
                DataErrorCode.ResourceLimitExceeded,
                Assert.Throws<DataKitException>(() => ExcelData.Save(path, book)).ErrorCode
            );
            Assert.Equal(original, File.ReadAllBytes(path));
            s.SetValue(1001, 1000, null);
            s.SetValue(1, 1, 2);
            ExcelData.Save(path, book);
            Assert.Equal(2, ExcelData.Open(path).GetSheet(1).GetValue<int>(1, 1));
            using (
                var locked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            )
            {
                Assert.Throws<IOException>(() => ExcelData.Open(path));
                if (Path.DirectorySeparatorChar == '\\')
                    Assert.Throws<IOException>(() => ExcelData.Save(path, book));
            }
            ExcelData.Save(path, book, new FileSaveOptions { Mode = FileSaveMode.Overwrite });
            Assert.Equal(
                DataErrorCode.UnsupportedFormat,
                Assert.Throws<DataKitException>(() => ExcelData.Save(path + ".xls", book)).ErrorCode
            );
            Assert.Single(dir.GetFiles());
            File.WriteAllBytes(path, new byte[1]);
            Assert.Throws<DataKitException>(() => ExcelData.Open(path));
        }
        finally
        {
            File.Delete(path);
            dir.Delete();
        }
    }
    #endregion
}
