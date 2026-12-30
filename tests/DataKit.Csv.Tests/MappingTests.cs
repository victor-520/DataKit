using System;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DataKit.Core;
using DataKit.Core.Tabular;
using DataKit.Core.Text;
using Xunit;

namespace DataKit.Csv.Tests;

/// <summary>
/// 使用独立合成文件检验编码、输入绑定和复杂对象导出
/// </summary>
public sealed class MappingTests : IDisposable
{
    #region Field
    /// <summary>
    /// 本用例独占的临时路径
    /// </summary>
    private readonly string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv");
    #endregion

    #region Override IDisposable
    /// <inheritdoc />
    public void Dispose() => File.Delete(path);
    #endregion

    #region 字节边界
    /// <summary>
    /// 三种输出入口只写一次标记，且不改变历史字节
    /// </summary>
    /// <param name="code">期望代码页</param>
    /// <param name="bom">是否带标记</param>
    [Theory]
    [InlineData(65001, false)]
    [InlineData(65001, true)]
    [InlineData(1200, true)]
    [InlineData(1201, true)]
    [InlineData(936, false)]
    [InlineData(54936, false)]
    [InlineData(20127, false)]
    public void Encodings(int code, bool bom)
    {
        var choice = code switch
        {
            65001 => bom ? TextEncodingOptions.Utf8Bom : TextEncodingOptions.Utf8,
            1200 => TextEncodingOptions.Utf16Le,
            1201 => TextEncodingOptions.Utf16Be,
            936 => TextEncodingOptions.Gb2312,
            54936 => TextEncodingOptions.Gb18030,
            _ => new TextEncodingOptions { Encoding = Encoding.ASCII },
        };
        var enc = choice.Encoding!;
        Assert.Equal(code, enc.CodePage);
        var options = new CsvOptions { Encoding = choice, Headers = new[] { "A" } };
        var value =
            code == 20127 ? "001"
            : code == 54936 ? "汉𠀀"
            : "汉字";
        var rows = new[] { new[] { value } };
        CsvData.Write(path, rows, options);
        if (code == 936)
            options.Encoding = TextEncodingOptions.Gbk;
        CsvData.Append(path, rows, options);
        using (
            var writer = CsvData.OpenWriter<string[]>(
                path,
                new() { Format = options, Capacity = 2 }
            )
        )
            writer.Write(rows[0]);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(
            (bom ? enc.GetPreamble() : Array.Empty<byte>()).Concat(
                enc.GetBytes("A\r\n" + string.Concat(Enumerable.Repeat(value + "\r\n", 3)))
            ),
            bytes
        );
        Assert.Equal(
            Enumerable.Repeat(value, 3),
            CsvData.Read<string[]>(path, options).Select(r => r[0])
        );
        if (bom)
            Assert.True(TextEncodingOptions.Detect(bytes, Array.Empty<Encoding>()).HasBom);
    }

    /// <summary>
    /// ASCII 可由多个候选解码，回退值也不能标为可靠
    /// </summary>
    [Fact]
    public void Ambiguous()
    {
        var candidates = new[] { Encoding.UTF8, TextEncodingOptions.Gbk.Encoding! };
        var bytes = Encoding.ASCII.GetBytes("a,1");
        var result = TextEncodingOptions.Detect(bytes, candidates);
        Assert.Null(result.Suggested);
        var utf16 = TextEncodingOptions.Detect(
            Encoding.BigEndianUnicode.GetBytes("A,B\n1,2"),
            new[] { Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF8 }
        );
        Assert.Null(utf16.Suggested);
        Assert.Equal(1201, utf16.Utf16Hint);
        Assert.Equal(new[] { 65001, 936 }, result.Matches);
        var fallback = TextEncodingOptions.Detect(bytes, candidates, Encoding.UTF8);
        Assert.False(fallback.HasBom);
        Assert.Equal(65001, fallback.Suggested!.CodePage);
        Assert.Equal(
            936,
            TextEncodingOptions
                .Detect(candidates[1].GetBytes("中文"), candidates)
                .Suggested!.CodePage
        );
        Assert.Throws<DataKitException>(() =>
            TextEncodingOptions.Detect(new byte[] { 255 }, Array.Empty<Encoding>(), Encoding.UTF8)
        );
    }

    /// <summary>
    /// 输入结束时解码器中残留的半个字符也必须失败
    /// </summary>
    /// <param name="code">截断位置所属代码页</param>
    [Theory]
    [InlineData(65001)]
    [InlineData(1200)]
    [InlineData(936)]
    public void Truncated(int code)
    {
        var enc = code == 936 ? TextEncodingOptions.Gbk.Encoding! : Encoding.GetEncoding(code);
        var bytes = enc.GetBytes("A\n中文");
        File.WriteAllBytes(path, bytes.Take(bytes.Length - 1).ToArray());
        var format = new CsvOptions
        {
            Encoding = new() { Encoding = enc },
            Headers = new[] { "A" },
        };
        Assert.Equal(
            DataErrorCode.InvalidEncoding,
            Assert
                .Throws<DataKitException>(() => CsvData.Read<string[]>(path, format).ToList())
                .ErrorCode
        );
        Assert.Throws<DataKitException>(() =>
            CsvData.Append(path, new[] { new[] { "a" } }, format)
        );
        Assert.Equal(bytes.Take(bytes.Length - 1), File.ReadAllBytes(path));
    }

    /// <summary>
    /// 失败追加应恢复原文件，显式编码实例保持原回退设置
    /// </summary>
    [Fact]
    public void Strict()
    {
        var encoding = (Encoding)Encoding.ASCII.Clone();
        var original = encoding.EncoderFallback;
        var format = new CsvOptions
        {
            Headers = new[] { "A" },
            Encoding = new() { Encoding = encoding },
        };
        CsvData.Write(path, new[] { new[] { "a" } }, format);
        Assert.Equal(
            DataErrorCode.InvalidEncoding,
            Assert
                .Throws<DataKitException>(() =>
                    CsvData.Append(path, new[] { new[] { "中文" } }, format)
                )
                .ErrorCode
        );
        Assert.Same(original, encoding.EncoderFallback);
        Assert.Equal("A\r\na\r\n", File.ReadAllText(path));
    }
    #endregion

    #region 解析列
    /// <summary>
    /// 主标题先于别名，物理索引先于标题，可选列保留默认值
    /// </summary>
    [Fact]
    public void Priority()
    {
        var o = new CsvOptions
        {
            TrimHeaders = true,
            IgnoreHeaderCase = true,
            Columns = new[]
            {
                new ColumnMap(1, "Speed").WithInput(sourceIndex: 2),
                new ColumnMap(0, "Name", "名称").WithInput(new[] { "Device", "ID" }),
                new ColumnMap(2, "Enabled").WithInput(
                    sourceIndex: 5,
                    required: false,
                    missingValue: "true"
                ),
                new ColumnMap(3, "Amount").WithInput(required: false),
            },
        };
        var row = CsvData
            .Read<Device>(new StringReader(" id ,Speed,X, DEVICE \n甲,1,2,乙"), o)
            .Single();
        Assert.Equal("乙", row.Name);
        Assert.Equal(2d, row.Speed);
        Assert.True(row.Enabled);
        Assert.Equal(9m, row.Amount);
        Assert.Equal(
            "主",
            CsvData.Read<Device>(new StringReader("ID,名称,X\n别,主,1"), o).Single().Name
        );
        Assert.Throws<DataKitException>(() =>
            CsvData.Read<Device>(new StringReader("A,B,C\n1,2,3"), o).ToList()
        );
        o.HasHeader = false;
        Assert.Equal(3d, CsvData.Read<Device>(new StringReader("甲,2,3"), o).Single().Speed);
    }

    /// <summary>
    /// 重名、别名共用位置及动态表去重
    /// </summary>
    [Fact]
    public void Conflicts()
    {
        var o = new CsvOptions { TrimHeaders = true, IgnoreHeaderCase = true };
        const string csv = " A ,a,B\n1,2,3";
        Assert.Equal(
            DataErrorCode.DuplicateColumn,
            Assert
                .Throws<DataKitException>(() =>
                    CsvData.ReadTable(new StringReader(csv), options: o)
                )
                .ErrorCode
        );
        o.UseFirstDuplicate = true;
        var table = CsvData.ReadTable(new StringReader(csv), options: o);
        Assert.Equal(new object[] { "1", "3" }, table.Rows[0].ItemArray);
        o.Columns = new[]
        {
            new ColumnMap(0, "Name", "A"),
            new ColumnMap(1, "Speed").WithInput(new[] { "a" }),
        };
        Assert.Equal(
            DataErrorCode.DuplicateColumn,
            Assert
                .Throws<DataKitException>(() =>
                    CsvData.Read<Device>(new StringReader(csv), o).ToList()
                )
                .ErrorCode
        );
    }

    /// <summary>
    /// 说明中的换行不增加逻辑行号
    /// </summary>
    [Fact]
    public void Offset()
    {
        var o = new CsvOptions { SkipRows = 1, DataStartRow = 4 };
        o.Ignore.Add("删除");
        var table = CsvData.ReadTable(
            new StringReader("\"说明\n行\"\n编号,删除\n单位\n0000000000000000001,x"),
            options: o
        );
        Assert.Equal("0000000000000000001", table.Rows[0][0]);
        Assert.Single(table.Columns.Cast<DataColumn>());
    }
    #endregion

    #region 动态列
    /// <summary>
    /// 带类型的表结构按别名和缺省值绑定，表格会话和普通追加复用导出顺序
    /// </summary>
    [Fact]
    public void Table()
    {
        var schema = new DataTable();
        schema.Columns.Add("Id");
        schema.Columns.Add("Value", typeof(decimal));
        var options = new CsvOptions
        {
            LeadingRows = new[] { new[] { "组" } },
            Columns = new[]
            {
                new ColumnMap(1, "Id", "编号").WithInput(new[] { "ID" }),
                new ColumnMap(0, "Value", "金额").WithInput(required: false, missingValue: "1.25"),
            },
        };
        var table = CsvData.ReadTable(new StringReader("group\nID\n00001"), schema, options);
        Assert.Equal(1.25m, table.Rows[0]["Value"]);
        using (var writer = CsvData.OpenTableWriter(path, table, new() { Format = options }))
            writer.Write(table.Rows[0]);
        CsvData.AppendTable(path, table, options);
        Assert.Equal("组\r\n金额,编号\r\n1.25,00001\r\n1.25,00001\r\n", File.ReadAllText(path));
        Assert.Equal(2, CsvData.ReadTable(path, schema, options).Rows.Count);
    }

    /// <summary>
    /// 无表头仅从首条数据推断物理宽度，后续宽度变化仍然报错
    /// </summary>
    [Fact]
    public void Sparse()
    {
        var options = new CsvOptions
        {
            HasHeader = false,
            Columns = new[] { new ColumnMap(0, "Name").WithInput(sourceIndex: 2) },
        };
        Assert.Equal("z", CsvData.Read<Device>(new StringReader("a,b,z"), options).Single().Name);
        Assert.Equal(
            DataErrorCode.ColumnMismatch,
            Assert
                .Throws<DataKitException>(() =>
                    CsvData.Read<Device>(new StringReader("a,b,z\nx,y"), options).ToList()
                )
                .ErrorCode
        );
    }

    /// <summary>
    /// 只有前置行的历史文件不能继续追加
    /// </summary>
    [Fact]
    public void Partial()
    {
        File.WriteAllText(path, "说明\n");
        var options = new CsvOptions
        {
            LeadingRows = new[] { new[] { "说明" } },
            Headers = new[] { "A" },
        };
        Assert.Throws<DataKitException>(() => CsvData.Read<string[]>(path, options).ToList());
        Assert.Throws<DataKitException>(() =>
            CsvData.Append(path, new[] { new[] { "1" } }, options)
        );
        Assert.Equal("说明\n", File.ReadAllText(path));
    }
    #endregion

    #region 属性路径
    /// <summary>
    /// 有限路径允许回到同一实例，集合转换只产生一个字段
    /// </summary>
    [Fact]
    public void Paths()
    {
        var device = new Device
        {
            Name = "甲,\n\"乙",
            Speed = 12.345,
            Tags = new[] { "一", "二" },
        };
        device.Axis = device;
        var o = new CsvOptions
        {
            Flatten = true,
            NullToken = "NULL",
            LeadingRows = new[] { new[] { "简报" }, new[] { "设备", "轴", "标签" } },
            Columns = new[]
            {
                new ColumnMap(1, "Axis.Axis.Speed", "速度", "F2"),
                new ColumnMap(0, "Axis.Name", "名称"),
                new ColumnMap(2, "Tags", "集合"),
            },
        };
        Assert.Throws<ArgumentException>(() => CsvData.Write(path, new[] { device }, o));
        o.Converters.Add("Tags", new Cell());
        CsvData.Write(path, new[] { device }, o);
        CsvData.Append(path, new[] { new Device() }, o);
        using (var writer = CsvData.OpenWriter<Device>(path, new() { Format = o }))
            writer.Write(device);
        var table = CsvData.ReadTable(
            path,
            options: new() { LeadingRows = o.LeadingRows, NullToken = "NULL" }
        );
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal(
            new object[]
            {
                device.Name!,
                device.Speed.ToString("F2", CultureInfo.InvariantCulture),
                "一|二",
            },
            table.Rows[0].ItemArray
        );
        Assert.Equal(DBNull.Value, table.Rows[1][0]);
        Assert.Equal(table.Rows[0].ItemArray, table.Rows[2].ItemArray);
        o.LeadingRows = new[] { new[] { "错误" } };
        Assert.Throws<DataKitException>(() => CsvData.Append(path, new[] { device }, o));
        o.Columns = new[] { new ColumnMap(0, "Axis.Axis.Axis.Axis.Axis.Axis.Axis.Axis.Speed") };
        Assert.Throws<ArgumentException>(() => CsvData.Write(path, new[] { device }, o));
    }

    /// <summary>
    /// 保留毫秒、十进制和双精度有效位，布尔值使用宿主协议
    /// </summary>
    [Fact]
    public void Precision()
    {
        var o = new CsvOptions
        {
            Columns = new[]
            {
                new ColumnMap(0, "Time", format: "yyyy-MM-dd HH:mm:ss.fff"),
                new ColumnMap(1, "Amount"),
                new ColumnMap(2, "Speed"),
                new ColumnMap(3, "Enabled"),
            },
        };
        o.Converters.Add("Enabled", new Cell());
        var row = new Device
        {
            Time = new DateTime(2026, 1, 2, 3, 4, 5, 678),
            Amount = 123456789.012345678912345678m,
            Speed = 1.2345678901234567,
            Enabled = true,
        };
        CsvData.Write(path, new[] { row }, o);
        var actual = CsvData.Read<Device>(path, o).Single();
        Assert.Equal(row.Time, actual.Time);
        Assert.Equal(row.Amount, actual.Amount);
        Assert.Equal(row.Speed, actual.Speed);
        Assert.True(actual.Enabled);
        Assert.Contains("是", File.ReadAllText(path));
    }
    #endregion

    #region 嵌套类型
    /// <summary>
    /// 带自引用和标量的合成设备
    /// </summary>
    private sealed class Device
    {
        #region Prop
        /// <summary>
        /// 显示名称
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// 允许引用自身的子设备
        /// </summary>
        public Device? Axis { get; set; }

        /// <summary>
        /// 取样速度
        /// </summary>
        public double Speed { get; set; }

        /// <summary>
        /// 初始金额
        /// </summary>
        public decimal Amount { get; set; } = 9;

        /// <summary>
        /// 数据有效标记
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// 采样时间
        /// </summary>
        public DateTime Time { get; set; }

        /// <summary>
        /// 由转换器合并的标签
        /// </summary>
        public string[]? Tags { get; set; }
        #endregion
    }

    /// <summary>
    /// 合成布尔和标签协议
    /// </summary>
    private sealed class Cell : ICsvConverter
    {
        #region Override ICsvConverter
        /// <inheritdoc />
        public object Parse(string text, Type targetType, CultureInfo culture) => text == "是";

        /// <inheritdoc />
        public string Format(object value, CultureInfo culture) =>
            value is string[] tags ? string.Join("|", tags)
            : (bool)value ? "是"
            : "否";
        #endregion
    }
    #endregion
}
