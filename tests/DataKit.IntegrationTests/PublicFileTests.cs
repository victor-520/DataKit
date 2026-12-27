using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using DataKit.Core;
using DataKit.Core.IO;
using DataKit.Csv;
using DataKit.Excel;
using DataKit.Json;
using DataKit.Xml;
using Xunit;

namespace DataKit.IntegrationTests;

/// <summary>
/// 对四种格式的文件入口执行同一组保存、故障和资源检查
/// </summary>
public sealed class PublicFileTests : IDisposable
{
    #region Field
    /// <summary>
    /// 用例独占的本地目录
    /// </summary>
    private readonly string folder = Directory
        .CreateDirectory(
            Path.Combine(Path.GetTempPath(), "DataKit-P9-" + Guid.NewGuid().ToString("N"))
        )
        .FullName;
    #endregion

    #region Override IDisposable
    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(folder))
            File.Delete(file);
        Directory.Delete(folder);
    }
    #endregion

    #region 文件边界
    /// <summary>
    /// 从缺失文件到重复保存，检查异常类型、覆盖结果和句柄释放
    /// </summary>
    /// <param name="format">文件扩展名</param>
    [Theory]
    [InlineData("csv")]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("xlsx")]
    public void Lifecycle(string format)
    {
        var path = Path.Combine(folder, "测量 #1 & [副本]+%." + format);
        var missing = Path.Combine(folder, "missing", "a." + format);
        Assert.Throws<FileNotFoundException>(() => Read(path));
        Assert.Throws<DirectoryNotFoundException>(() => Read(missing));
        Assert.Throws<DirectoryNotFoundException>(() => Write(missing, "x"));
        Assert.False(Directory.Exists(Path.GetDirectoryName(missing)));
        Write(path, "甲<&>,\"乙\"", FileSaveMode.CreateNew);
        Assert.Equal("甲<&>,\"乙\"", Read(path));
        var original = File.ReadAllBytes(path);
        Assert.Throws<IOException>(() => Write(path, "x", FileSaveMode.CreateNew));
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => Read(path));
            Assert.ThrowsAny<IOException>(() => Write(path, "x"));
        }
        Assert.Equal(original, File.ReadAllBytes(path));
        Write(path, "替换");
        Assert.Equal("替换", Read(path));
        Write(path, "1", FileSaveMode.Overwrite);
        Assert.Equal("1", Read(path));
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(path, Assert.Single(Directory.GetFiles(folder)));
    }

    /// <summary>
    /// 按当前运行时的文件系统能力验证超过传统路径长度限制的文件
    /// </summary>
    [Fact]
    public void LongPath()
    {
        var path = Path.Combine(folder, new string('a', 220) + ".json");
        Assert.True(path.Length > 260);
        try
        {
            File.WriteAllText(path, "1");
        }
        catch (IOException error) when (error is PathTooLongException or DirectoryNotFoundException)
        {
            Assert.True(Directory.Exists(folder));
            var direct = new JsonOptions { Save = new() { Mode = FileSaveMode.Overwrite } };
            Assert.Throws(error.GetType(), () => JsonData.Write(path, 2, direct));
            var readError = Assert.ThrowsAny<IOException>(() => File.ReadAllText(path));
            Assert.Throws(readError.GetType(), () => JsonData.Read<int>(path));
            Assert.Empty(Directory.GetFiles(folder));
            return;
        }
        Assert.Equal(1, JsonData.Read<int>(path));
        JsonData.Write(path, 2);
        Assert.Equal(2, JsonData.Read<int>(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(folder)));
    }

    /// <summary>
    /// 取消的读写保留原令牌和文件，后续同路径写入仍能完成
    /// </summary>
    /// <param name="format">文件扩展名</param>
    [Theory]
    [InlineData("csv")]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("xlsx")]
    public void Cancelled(string format)
    {
        var path = Path.Combine(folder, "cancel." + format);
        Write(path, "旧");
        var original = File.ReadAllBytes(path);
        var token = new CancellationToken(true);
        Assert.Equal(
            token,
            Assert.ThrowsAny<OperationCanceledException>(() => Read(path, token)).CancellationToken
        );
        Assert.Equal(
            token,
            Assert
                .ThrowsAny<OperationCanceledException>(() => Write(path, "新", token: token))
                .CancellationToken
        );
        Assert.Equal(original, File.ReadAllBytes(path));
        Write(path, "重试");
        Assert.Equal("重试", Read(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(folder)));
    }

    /// <summary>
    /// 空文档和截断文档须保留错误类别和来源路径，异常后可独占打开
    /// </summary>
    /// <param name="format">文件扩展名</param>
    /// <param name="content">损坏的样本</param>
    [Theory]
    [InlineData("csv", "v\n\"unfinished")]
    [InlineData("json", "")]
    [InlineData("json", "{\"x\":[")]
    [InlineData("xml", "")]
    [InlineData("xml", "<r><v></r>")]
    [InlineData("xlsx", "")]
    [InlineData("xlsx", "PK\u0003\u0004broken")]
    public void Corrupt(string format, string content)
    {
        var path = Path.Combine(folder, "broken." + format);
        File.WriteAllText(path, content);
        var error = Assert.Throws<DataKitException>(() => Read(path));
        Assert.Equal(DataErrorCode.InvalidFormat, error.ErrorCode);
        Assert.Equal(path, error.FilePath);
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
    #endregion

    #region 跨格式转换
    /// <summary>
    /// 切换线程区域后，默认格式保持不变，显式指定的 CSV 小数点仍生效
    /// </summary>
    /// <param name="name">当前区域名称</param>
    /// <param name="separator">指定区域使用的小数分隔符</param>
    [Theory]
    [InlineData("de-DE", ",")]
    [InlineData("zh-CN", ".")]
    public void BoundaryCulture(string name, string separator)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            const decimal amount = 1.2345678901234567890123456789m;
            const double reading = 1.2345678901234567;
            const float ratio = 1.2345678f;
            var time = new DateTime(2024, 2, 29, 23, 59, 58, DateTimeKind.Utc).AddTicks(1234567);
            var options = new CsvOptions { HasHeader = false, Delimiter = ';' };
            var path = Path.Combine(folder, "区域.csv");
            CsvData.Write(path, new[] { new[] { amount } }, options);
            Assert.Equal("1.2345678901234567890123456789\r\n", File.ReadAllText(path));
            options.Culture = CultureInfo.CurrentCulture;
            CsvData.Write(path, new[] { new[] { amount } }, options);
            Assert.Equal(
                "1" + separator + "2345678901234567890123456789\r\n",
                File.ReadAllText(path)
            );
            var value = CsvData.Read<decimal[]>(path, options).Single().Single();
            Assert.Equal(amount, value);
            var json = JsonData.Serialize(value);
            Assert.Equal("1.2345678901234567890123456789", json);
            var xml = XmlData.Serialize(JsonData.Deserialize<decimal>(json));
            Assert.Contains(">1.2345678901234567890123456789<", xml);
            var book = ExcelData.Create();
            var sheet = book.AddSheet("精度");
            sheet.SetValue(1, 1, XmlData.Deserialize<decimal>(xml));
            sheet.SetValue(1, 2, reading);
            sheet.SetValue(1, 3, ratio);
            sheet.SetValue(1, 4, JsonData.Deserialize<DateTime>(JsonData.Serialize(time)));
            using var stream = new MemoryStream();
            ExcelData.Save(stream, book);
            stream.Position = 0;
            var copy = ExcelData.Open(stream).GetSheet(1);
            Assert.Equal(amount, copy.GetValue<decimal>(1, 1));
            Assert.Equal(reading, copy.GetValue<double>(1, 2));
            Assert.Equal(ratio, copy.GetValue<float>(1, 3));
            var stamp = copy.GetValue<DateTime>(1, 4);
            Assert.Equal(time.Ticks, stamp.Ticks);
            Assert.Equal(DateTimeKind.Utc, stamp.Kind);
            CsvData.Write(path, new[] { new[] { stamp } }, options);
            Assert.Equal("2024-02-29T23:59:58.1234567Z\r\n", File.ReadAllText(path));
            Assert.Equal(
                time.ToBinary(),
                CsvData.Read<DateTime[]>(path, options).Single().Single().ToBinary()
            );
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// 只读外部流拒绝各格式写入后仍能从原位置读取
    /// </summary>
    [Fact]
    public void ReadOnlyStream()
    {
        using var stream = new MemoryStream(new byte[] { 1, 2 }, false);
        stream.Position = 1;
        Assert.Throws<NotSupportedException>(() => JsonData.Write(stream, 1));
        Assert.Throws<NotSupportedException>(() => XmlData.Write(stream, 1));
        var book = ExcelData.Create();
        book.AddSheet("数据");
        Assert.Throws<NotSupportedException>(() => ExcelData.Save(stream, book));
        Assert.Throws<NotSupportedException>(() =>
            CsvData.Write(stream, new[] { new[] { "a" } }, new() { HasHeader = false })
        );
        Assert.Equal(1, stream.Position);
        Assert.Equal(2, stream.ReadByte());
    }
    #endregion

    #region 单值读写
    /// <summary>
    /// 读取样本中唯一的数据值
    /// </summary>
    /// <param name="path">样本路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>首个数据单元的文本</returns>
    private static string? Read(string path, CancellationToken token = default) =>
        Path.GetExtension(path) switch
        {
            ".csv" => CsvData.Read<string[]>(path, token: token).Single().Single(),
            ".json" => JsonData.Read<string>(path, token: token),
            ".xml" => XmlData.Read<string>(path, token: token),
            ".xlsx" => ExcelData.Open(path, token).GetSheet(1).GetValue<string>(1, 1),
            _ => throw new ArgumentException(nameof(path)),
        };

    /// <summary>
    /// 通过各模块公开入口保存单值样本
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="value">样本值</param>
    /// <param name="mode">目标存在时的写入策略</param>
    /// <param name="token">取消令牌</param>
    private static void Write(
        string path,
        string value,
        FileSaveMode mode = FileSaveMode.SafeReplace,
        CancellationToken token = default
    )
    {
        var save = new FileSaveOptions { Mode = mode };
        switch (Path.GetExtension(path))
        {
            case ".csv":
                CsvData.Write(
                    path,
                    new[] { new[] { value } },
                    new() { Headers = new[] { "v" }, Save = save },
                    token
                );
                break;
            case ".json":
                JsonData.Write(path, value, new() { Save = save }, token);
                break;
            case ".xml":
                XmlData.Write(path, value, new() { Save = save }, token);
                break;
            case ".xlsx":
                var book = ExcelData.Create();
                book.AddSheet("数据").SetValue(1, 1, value);
                ExcelData.Save(path, book, save, token);
                break;
            default:
                throw new ArgumentException(nameof(path));
        }
    }
    #endregion
}
