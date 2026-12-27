using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.Tabular;
using Xunit;

namespace DataKit.Csv.Tests;

/// <summary>
/// 使用独立临时文件验证 CSV 合约
/// </summary>
public sealed class CsvTests : IDisposable
{
    #region Field
    /// <summary>
    /// 各用例独占的样本路径
    /// </summary>
    private readonly string path = Path.Combine(
        Directory
            .CreateDirectory(
                Path.Combine(Path.GetTempPath(), "DataKit-Csv-" + Guid.NewGuid().ToString("N"))
            )
            .FullName,
        "records.csv"
    );
    #endregion

    #region Override IDisposable
    /// <inheritdoc />
    public void Dispose()
    {
        File.Delete(path);
        Directory.Delete(Path.GetDirectoryName(path)!);
    }
    #endregion

    #region 字段边界
    /// <summary>
    /// 混合换行、引号、分隔符和空字段在追加后仍保持原始逻辑行
    /// </summary>
    /// <param name="delimiter">列分隔符</param>
    /// <param name="newline">记录行尾</param>
    [Theory]
    [InlineData(';', "\r")]
    [InlineData('\t', "\n")]
    [InlineData('|', "\r\n")]
    public void BoundaryFields(char delimiter, string newline)
    {
        var options = new CsvOptions
        {
            HasHeader = false,
            Delimiter = delimiter,
            NewLine = newline,
            NullToken = "NULL",
        };
        string?[] first = { "引\"号" + delimiter, "a\r\nb\nc\rd", null, "", "NULL" };
        string?[] second = { " ", "\"", "尾" + delimiter, "\\NULL", "" };
        CsvData.Write(path, new[] { first }, options);
        CsvData.Append(path, new[] { second }, options);
        Assert.StartsWith(
            "\"引\"\"号" + delimiter + "\"" + delimiter + "\"a\r\nb\nc\rd\"",
            File.ReadAllText(path)
        );
        Assert.Equal(new[] { first, second }, CsvData.Read<string?[]>(path, options).ToArray());
    }

    /// <summary>
    /// 数据源输出大字段后拒绝访问，安全保存及追加均保留原字节和原异常
    /// </summary>
    /// <param name="append">是否追加到原文件</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BoundaryFailure(bool append)
    {
        var options = new CsvOptions { Headers = new[] { "H" }, NewLine = "\n" };
        File.WriteAllText(path, "H\n原件", new UTF8Encoding(true));
        var before = File.ReadAllBytes(path);
        var failure = new UnauthorizedAccessException("测试数据源");
        IEnumerable<string[]> Rows()
        {
            yield return new[] { new string('a', 100000) };
            throw failure;
        }
        Assert.Same(
            failure,
            Assert.Throws<UnauthorizedAccessException>(() =>
            {
                if (append)
                    CsvData.Append(path, Rows(), options);
                else
                    CsvData.Write(path, Rows(), options);
            })
        );
        Assert.Equal(before, File.ReadAllBytes(path));
        CsvData.Append(path, new[] { new[] { "重试" } }, options);
        Assert.Equal("H\n原件\n重试\n", File.ReadAllText(path));
    }
    #endregion

    #region 同步取消
    /// <summary>
    /// 在两次拉取之间取消，异常须保留调用方令牌并释放文件
    /// </summary>
    [Fact]
    public void BoundaryCancellation()
    {
        File.WriteAllText(path, "H\n1\n2");
        using var source = new CancellationTokenSource();
        using var rows = CsvData.Read<string[]>(path, token: source.Token).GetEnumerator();
        Assert.True(rows.MoveNext());
        Assert.Equal("1", Assert.Single(rows.Current));
        source.Cancel();
        Assert.Equal(
            source.Token,
            Assert.ThrowsAny<OperationCanceledException>(() => rows.MoveNext()).CancellationToken
        );
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
    #endregion

    #region 记录与表格
    /// <summary>
    /// 复现无表头、带标记、覆盖写入的历史调用
    /// </summary>
    [Fact]
    public void Legacy()
    {
        var o = new CsvOptions
        {
            HasHeader = false,
            Encoding = new() { Encoding = Encoding.UTF8, EmitBom = true },
            Columns = new[] { new ColumnMap(1, "Number"), new ColumnMap(0, "Name") },
        };
        File.WriteAllText(path, "old");
        CsvData.Write(
            path,
            new[]
            {
                new Sample { Name = "甲", Number = 1.25 },
            },
            o
        );
        Assert.Equal(
            Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("甲,1.25\r\n")),
            File.ReadAllBytes(path)
        );
        Assert.Equal(1.25, Assert.Single(CsvData.Read<Sample>(path, o)).Number);
    }

    /// <summary>
    /// 验证自定义列名、区域、精度、日期与可空值
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task Scalars()
    {
        var o = new CsvOptions
        {
            Delimiter = ';',
            Culture = CultureInfo.GetCultureInfo("fr-FR"),
            Ignore = { "Name" },
        };
        var item = new Sample
        {
            Number = Math.PI,
            When = DateTime.UtcNow,
            Day = DayOfWeek.Wednesday,
        };
        using var stream = new MemoryStream();
        ICsvService service = new CsvService();
        await service.WriteAsync(stream, new[] { item }, o);
        Assert.Contains("3,14159", Encoding.UTF8.GetString(stream.ToArray()));
        stream.Position = 0;
        var actual = new List<Sample>();
        await foreach (var record in service.ReadAsync<Sample>(stream, o))
            actual.Add(record);
        var row = Assert.Single(actual);
        Assert.Equal(item.Number, row.Number);
        Assert.Equal(item.When, row.When);
        Assert.Equal(item.Day, row.Day);
        Assert.Null(row.Count);
        Assert.True(stream.CanRead);
    }

    /// <summary>
    /// 校验标题重排、额外列与自定义转换
    /// </summary>
    [Fact]
    public void Mapping()
    {
        var o = new CsvOptions
        {
            Columns = new[] { new ColumnMap(0, "Count", "数量"), new ColumnMap(1, "Name", "名称") },
            Converters = { ["Count"] = new Hex() },
        };
        using var reader = new StringReader("名称,额外,数量\n中文,0,FF");
        var r = Assert.Single(CsvData.Read<Sample>(reader, o));
        Assert.Equal(255, r.Count);
        using var writer = new StringWriter();
        CsvData.Write(writer, new[] { r }, o);
        Assert.Equal("数量,名称\r\nFF,中文\r\n", writer.ToString());
        writer.Write("ok");
        Assert.Equal(-1, reader.Read());
    }

    /// <summary>
    /// 验证标记转义、空字段、换行及引号
    /// </summary>
    /// <param name="marker">空值标记</param>
    [Theory]
    [InlineData("NULL")]
    [InlineData("\\N")]
    [InlineData("~")]
    public void Matrix(string marker)
    {
        var o = new CsvOptions { NullToken = marker, HasHeader = false };
        string?[] fields =
        {
            null,
            "",
            marker,
            "\\",
            "~",
            "a,b",
            "\"你好\"\r\nx\n😀",
            "  ",
            "0001",
        };
        using var w = new StringWriter();
        CsvData.Write(w, new[] { fields, fields }, o);
        Assert.Equal(
            new[] { fields, fields },
            CsvData.Read<string?[]>(new StringReader(w.ToString()), o).ToArray()
        );
    }

    /// <summary>
    /// 验证单列空文本和跨缓冲区的多行字段
    /// </summary>
    [Fact]
    public void LargeField()
    {
        var o = new CsvOptions { Headers = new[] { "H" } };
        var rows = new[] { new[] { "" }, new[] { new string('汉', 90000) + "\n\"" } };
        CsvData.Write(path, rows, o);
        Assert.Equal(rows, CsvData.Read<string[]>(path).ToArray());
    }

    /// <summary>
    /// 通过架构保留 DataTable 类型、空值和输入所有权
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task Tables()
    {
        using var t = new DataTable();
        t.Columns.Add("id", typeof(int));
        t.Columns.Add("text");
        t.Rows.Add(12, DBNull.Value);
        var o = new CsvOptions { NullToken = "NA" };
        await CsvData.WriteTableAsync(path, t, o);
        CsvData.AppendTable(path, t, o);
        await CsvData.AppendTableAsync(path, t, o);
        using var copy = await CsvData.ReadTableAsync(path, t, o);
        Assert.Equal(3, copy.Rows.Count);
        Assert.Equal(12, copy.Rows[1][0]);
        Assert.True(copy.Rows[1].IsNull(1));
        Assert.Single(t.Rows.Cast<DataRow>());
        using var plain = CsvData.ReadTable(path);
        Assert.Equal("12", plain.Rows[0][0]);
        using var w = new StringWriter();
        CsvData.WriteTable(w, t, o);
        Assert.Contains("12,NA", w.ToString());
    }

    /// <summary>
    /// 确认防护仅显式开启，保留真正负数
    /// </summary>
    /// <param name="input">风险文本</param>
    [Theory]
    [InlineData("=1+1")]
    [InlineData(" +2")]
    [InlineData("-cmd")]
    [InlineData("\t@x")]
    [InlineData("＝1")]
    public void Formulas(string input)
    {
        var o = new CsvOptions { Headers = new[] { "@a", "b" } };
        var rows = new[] { new object[] { input, -1 } };
        CsvData.Write(path, rows, o);
        Assert.Equal(input, CsvData.Read<string[]>(path).Single()[0]);
        o.ProtectFormulas = true;
        CsvData.Write(path, rows, o);
        Assert.StartsWith("'@a", File.ReadAllText(path));
        Assert.Equal(new[] { "'" + input, "-1" }, CsvData.Read<string[]>(path).Single());
    }
    #endregion

    #region 文件与编码
    /// <summary>
    /// 验证不可定位流、拆分中文前缀和二维列表
    /// </summary>
    [Fact]
    public void ForwardOnly()
    {
        var o = new CsvOptions { HasHeader = false };
        using var input = new ForwardStream(Encoding.UTF8.GetBytes("中文,甲\n乙,丙"));
        var rows = CsvData.Read<List<string>>(input, o).ToList();
        Assert.True(input.CanRead);
        Assert.Equal("中文", rows[0][0]);
        using var output = new StringWriter();
        CsvData.Write(output, rows, o);
        Assert.Equal("中文,甲\r\n乙,丙\r\n", output.ToString());
    }

    /// <summary>
    /// 编码无法表示字段时保留原文
    /// </summary>
    [Fact]
    public void BadOutput()
    {
        File.WriteAllText(path, "original");
        var o = new CsvOptions
        {
            HasHeader = false,
            Encoding = new() { Encoding = Encoding.ASCII },
        };
        var ex = Assert.Throws<DataKitException>(() =>
            CsvData.Write(path, new[] { new[] { "中文" } }, o)
        );
        Assert.Equal(DataErrorCode.InvalidEncoding, ex.ErrorCode);
        Assert.Equal("original", File.ReadAllText(path));
    }

    /// <summary>
    /// 覆盖期间追加须等待同一把锁
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task SharedLock()
    {
        var started = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var release = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        async IAsyncEnumerable<int[]> Source()
        {
            started.SetResult(true);
            await release.Task;
            yield return new[] { 1 };
        }
        var o = new CsvOptions { Headers = new[] { "id" } };
        var write = CsvData.WriteAsync(path, Source(), o);
        await Task.WhenAny(started.Task, write);
        if (write.IsFaulted)
            await write;
        var append = CsvData.AppendAsync(path, new[] { new[] { 2 } }, o);
        release.SetResult(true);
        await Task.WhenAll(write, append);
        Assert.Equal("id\r\n1\r\n2\r\n", File.ReadAllText(path));
    }

    /// <summary>
    /// 空追加保持末行不变，纯标记文件补一次表头
    /// </summary>
    [Fact]
    public void PreambleOnly()
    {
        File.WriteAllBytes(path, Encoding.Unicode.GetPreamble());
        var o = new CsvOptions { Headers = new[] { "id" } };
        CsvData.Append(path, new[] { new[] { 1 } }, o);
        Assert.Equal("id\r\n1\r\n", File.ReadAllText(path));
        File.WriteAllText(path, "id\n1");
        CsvData.Append(path, Array.Empty<int[]>(), o);
        Assert.Equal("id\n1", File.ReadAllText(path));
    }

    /// <summary>
    /// 映射配置无效或记录序列为 null 时不得创建或截断目标
    /// </summary>
    [Fact]
    public void InvalidOptions()
    {
        Assert.Throws<ArgumentException>(() =>
            CsvData.Write(
                path,
                new[] { new Sample() },
                new() { Columns = new[] { new ColumnMap(1, "Name") } }
            )
        );
        Assert.Throws<ArgumentException>(() =>
            CsvData.Write(path, new[] { new Sample() }, new() { Delimiter = '"' })
        );
        Assert.False(File.Exists(path));
        IEnumerable<Sample> missing = null!;
        Assert.Throws<ArgumentNullException>(() => CsvData.Append(path, missing));
        Assert.False(File.Exists(path));
        File.WriteAllText(path, "原件");
        var options = new CsvOptions { Save = new() { Mode = Core.IO.FileSaveMode.Overwrite } };
        Assert.Throws<ArgumentNullException>(() => CsvData.Write(path, missing, options));
        Assert.Equal("原件", File.ReadAllText(path));
    }

    /// <summary>
    /// 不向消费者暴露引擎类型
    /// </summary>
    [Fact]
    public void PublicSurface()
    {
        foreach (var type in typeof(ICsvService).Assembly.GetExportedTypes())
        foreach (var member in type.GetMembers())
            Assert.DoesNotContain("CsvHelper", member.ToString());
    }

    /// <summary>
    /// 验证编码、尾行补齐、单表头和单标记
    /// </summary>
    /// <param name="code">代码页</param>
    /// <param name="bom">是否有标记</param>
    /// <param name="tail">原始行尾</param>
    /// <returns>测试任务</returns>
    [Theory]
    [InlineData(65001, false, "")]
    [InlineData(65001, true, "\n")]
    [InlineData(1200, true, "")]
    [InlineData(1201, true, "\r\n")]
    [InlineData(1200, false, "\r\n")]
    [InlineData(936, false, "\n")]
    public async Task Append(int code, bool bom, string tail)
    {
#if NET8_0_OR_GREATER
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
        var enc = Encoding.GetEncoding(code);
        var prefix = bom ? enc.GetPreamble() : Array.Empty<byte>();
        string start = "名,值\r\n甲,1" + tail;
        File.WriteAllBytes(path, prefix.Concat(enc.GetBytes(start)).ToArray());
        var o = new CsvOptions
        {
            Headers = new[] { "名", "值" },
            Encoding = new() { Encoding = bom ? null : enc, EmitBom = !bom && code == 65001 },
        };
        await CsvData.AppendAsync(path, new[] { new[] { "乙", "2" } }, o);
        string end = tail == "" ? "\r\n" : tail;
        Assert.Equal(
            prefix.Concat(enc.GetBytes(start + (tail == "" ? end : "") + "乙,2" + end)),
            File.ReadAllBytes(path)
        );
        Assert.Equal(2, CsvData.Read<string[]>(path, o).Count());
    }

    /// <summary>
    /// 追加拒绝不一致标题、非法字节和冲突标记
    /// </summary>
    /// <param name="data">原文</param>
    /// <param name="code">错误分类</param>
    [Theory]
    [InlineData("b\n1", DataErrorCode.ColumnMismatch)]
    [InlineData("a\n\"broken", DataErrorCode.InvalidFormat)]
    [InlineData("a\n1,2", DataErrorCode.ColumnMismatch)]
    public void Reject(string data, DataErrorCode code)
    {
        File.WriteAllText(path, data);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(
            code,
            Assert
                .Throws<DataKitException>(() =>
                    CsvData.Append(path, new[] { new[] { "2" } }, new() { Headers = new[] { "a" } })
                )
                .ErrorCode
        );
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    /// <summary>
    /// 严格拒绝非法输入和冲突 BOM
    /// </summary>
    [Fact]
    public void InvalidBytes()
    {
        foreach (var bytes in new[] { new byte[] { 0xff, 1, 2 }, Encoding.Unicode.GetPreamble() })
        {
            File.WriteAllBytes(path, bytes);
            var o = new CsvOptions
            {
                Headers = new[] { "a" },
                Encoding = new() { Encoding = Encoding.UTF8 },
            };
            Assert.Equal(
                DataErrorCode.InvalidEncoding,
                Assert
                    .Throws<DataKitException>(() =>
                        CsvData.Append(path, new[] { new[] { "1" } }, o)
                    )
                    .ErrorCode
            );
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
    }

    /// <summary>
    /// 同路径追加不能丢记录或重复标题和标记
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task Concurrent()
    {
        var o = new CsvOptions
        {
            Headers = new[] { "n" },
            Encoding = new() { EmitBom = true },
        };
        await Task.WhenAll(
            Enumerable.Range(0, 20).Select(i => CsvData.AppendAsync(path, new[] { new[] { i } }, o))
        );
        Assert.Equal(
            Enumerable.Range(0, 20),
            CsvData.Read<int[]>(path).Select(a => a[0]).OrderBy(v => v)
        );
        Assert.Equal(1, Encoding.UTF8.GetString(File.ReadAllBytes(path)).Count(c => c == '\uFEFF'));
    }

    /// <summary>
    /// 失败和中途取消均保留已有字节
    /// </summary>
    /// <param name="append">是否追加</param>
    /// <returns>测试任务</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel(bool append)
    {
        using var cts = new CancellationTokenSource();
        File.WriteAllText(path, "H\n1");
        var o = new CsvOptions { Headers = new[] { "H" } };
        async IAsyncEnumerable<string[]> Source()
        {
            yield return new[] { new string('x', 100000) };
            await Task.Yield();
            cts.Cancel();
            yield return new[] { "3" };
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            append
                ? CsvData.AppendAsync(path, Source(), o, cts.Token)
                : CsvData.WriteAsync(path, Source(), o, cts.Token)
        );
        Assert.Equal("H\n1", File.ReadAllText(path));
    }

    /// <summary>
    /// 文件占用与提前释放
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task Handles()
    {
        File.WriteAllText(path, "a\n1\n2");
        await foreach (var row in CsvData.ReadAsync<string[]>(path))
        {
            Assert.Equal("1", row[0]);
            break;
        }
        using var handle = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.ThrowsAny<IOException>(() => CsvData.Read<string[]>(path).First());
        Assert.ThrowsAny<IOException>(() =>
            CsvData.Append(path, new[] { new[] { "3" } }, new() { Headers = new[] { "a" } })
        );
    }
    #endregion

    #region 诊断与规模
    /// <summary>
    /// 验证格式、列与类型诊断
    /// </summary>
    /// <param name="text">样本</param>
    /// <param name="code">错误分类</param>
    /// <param name="row">逻辑行</param>
    [Theory]
    [InlineData("b\n1", DataErrorCode.MissingColumn, 1)]
    [InlineData("a,a\n1,2", DataErrorCode.DuplicateColumn, 1)]
    [InlineData("a\n1,2", DataErrorCode.ColumnMismatch, 2)]
    [InlineData("a\n\"x", DataErrorCode.InvalidFormat, 2)]
    [InlineData("extra,a\n1,secret", DataErrorCode.ConversionFailed, 2)]
    public void Diagnostic(string text, DataErrorCode code, int row)
    {
        File.WriteAllText(path, text);
        var o = new CsvOptions { Columns = new[] { new ColumnMap(0, "Number", "a") } };
        var ex = Assert.Throws<DataKitException>(() => CsvData.Read<Sample>(path, o).ToList());
        Assert.Equal(code, ex.ErrorCode);
        Assert.Equal(path, ex.FilePath);
        Assert.Equal(row, ex.Location!.RowNumber);
        Assert.DoesNotContain("secret", ex.Message);
        if (code == DataErrorCode.ConversionFailed)
        {
            Assert.Equal(2, ex.Location.ColumnNumber);
            Assert.Equal("Number", ex.Location.MemberPath);
            Assert.IsType<FormatException>(ex.InnerException);
        }
    }

    /// <summary>
    /// 空文件、无数据表头和取消
    /// </summary>
    [Fact]
    public void Empty()
    {
        Assert.Empty(CsvData.Read<string[]>(new StringReader("")));
        CsvData.Write(path, Array.Empty<int[]>(), new() { Headers = new[] { "A" } });
        Assert.Equal("A\r\n", File.ReadAllText(path));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            CsvData.Read<string[]>(path, token: new CancellationToken(true)).ToList()
        );
    }

    /// <summary>
    /// 不缓存整表，验证百万条记录顺序和数量
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task Million()
    {
        const int size = 1000000;
        var o = new CsvOptions { HasHeader = false };
        await CsvData.WriteAsync(path, Enumerable.Range(0, size).Select(i => new[] { i }), o);
        int n = 0;
        await foreach (var row in CsvData.ReadAsync<int[]>(path, o))
        {
            if (row[0] != n++)
                throw new InvalidDataException();
        }
        Assert.Equal(size, n);
    }
    #endregion

    #region 嵌套类型
    /// <summary>
    /// 模拟每次只能读取一个字节的顺序输入
    /// </summary>
    private sealed class ForwardStream : MemoryStream
    {
        #region Prop
        /// <inheritdoc />
        public override bool CanSeek => false;
        #endregion

        #region Ctor
        /// <summary>
        /// 包装独立编码样本
        /// </summary>
        /// <param name="bytes">样本字节</param>
        internal ForwardStream(byte[] bytes)
            : base(bytes) { }
        #endregion

        #region Override MemoryStream
        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count) =>
            base.Read(buffer, offset, Math.Min(1, count));
        #endregion
    }

    /// <summary>
    /// 通用标量样本
    /// </summary>
    public sealed class Sample
    {
        #region Prop
        /// <summary>
        /// 可空名称
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// 双精度数值
        /// </summary>
        public double Number { get; set; }

        /// <summary>
        /// 时间戳
        /// </summary>
        public DateTime When { get; set; }

        /// <summary>
        /// 枚举字段
        /// </summary>
        public DayOfWeek Day { get; set; }

        /// <summary>
        /// 可空整数
        /// </summary>
        public int? Count { get; set; }
        #endregion
    }

    /// <summary>
    /// 十六进制转换样本
    /// </summary>
    private sealed class Hex : ICsvConverter
    {
        #region Override ICsvConverter
        /// <inheritdoc />
        public object Parse(string text, Type targetType, CultureInfo culture) =>
            int.Parse(text, NumberStyles.HexNumber, culture);

        /// <inheritdoc />
        public string Format(object value, CultureInfo culture) =>
            ((int)value).ToString("X", culture);
        #endregion
    }
    #endregion
}
