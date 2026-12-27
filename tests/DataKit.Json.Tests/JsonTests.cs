using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.IO;
using Newtonsoft.Json;
using Xunit;

namespace DataKit.Json.Tests;

/// <summary>
/// 通过独立模型验证格式、类型边界和文件生命周期
/// </summary>
public sealed class JsonTests
{
    #region 文本契约
    /// <summary>
    /// 嵌套字典保留键、空元素和高精度小数
    /// </summary>
    [Fact]
    public void NestedValuesRoundTrip()
    {
        IJsonSerializer codec = new JsonService();
        var options = new JsonOptions
        {
            CamelCase = true,
            Indented = true,
            IgnoreNulls = true,
            EnumAsString = true,
        };
        var value = new Sample
        {
            Label = null,
            State = DayOfWeek.Friday,
            Data = new() { ["RawID"] = [null, decimal.MaxValue, 0.1234567890123456789012345678m] },
        };
        var json = codec.Serialize(value, options);
        Assert.Contains("\n", json);
        Assert.Contains("\"state\": \"Friday\"", json);
        Assert.DoesNotContain("label", json);
        Assert.Contains("RawID", json);
        var result = codec.Deserialize<Sample>(json, options)!;
        Assert.Equal(value.Data["RawID"], result.Data["RawID"]);
        Assert.Equal(value.State, result.State);
        Assert.Equal("initial", result.Label);
    }

    /// <summary>
    /// 区分缺失、未知、显式空属性和空根值
    /// </summary>
    [Fact]
    public void MissingAndUnknown()
    {
        Assert.Equal("initial", JsonData.Deserialize<Sample>("{\"other\":1}")!.Label);
        Assert.Null(JsonData.Deserialize<Sample>("{\"Label\":null}")!.Label);
        Assert.Equal(
            "initial",
            JsonData.Deserialize<Sample>("{\"Label\":null}", new() { IgnoreNulls = true })!.Label
        );
        Assert.Equal(
            DataErrorCode.DeserializationFailed,
            Assert
                .Throws<DataKitException>(() =>
                    JsonData.Deserialize<Sample>(
                        "{\"other\":1}",
                        new() { RejectUnknownProperties = true }
                    )
                )
                .ErrorCode
        );
        Assert.Null(JsonData.Deserialize<int?>("null"));
        Assert.Throws<DataKitException>(() => JsonData.Deserialize<int>("null"));
        Assert.Equal("null", JsonData.Serialize<string?>(null));
        Assert.Throws<ArgumentNullException>(() => JsonData.Deserialize<string>(null!));
    }

    /// <summary>
    /// 日期自定义格式、偏移量、浮点精度及文本转换
    /// </summary>
    [Fact]
    public void FormatsRoundTrip()
    {
        var date = new DateTimeOffset(2022, 7, 6, 5, 4, 3, TimeSpan.FromHours(8));
        var options = new JsonOptions
        {
            DateFormat = "yyyyMMdd HH:mm:ss zzz",
            FloatAsDecimal = true,
        };
        Assert.Equal("\"20220706 05:04:03 +08:00\"", JsonData.Serialize(date, options));
        Assert.True(
            date.EqualsExact(
                JsonData.Deserialize<DateTimeOffset>(JsonData.Serialize(date, options), options)
            )
        );
        Assert.IsType<decimal>(JsonData.Deserialize<object>("1.25", options));
        Assert.Equal(
            1.2345678901234567,
            JsonData.Deserialize<double>(JsonData.Serialize(1.2345678901234567))
        );
        options.AddStringConverter<int>(x => "N" + x, s => int.Parse(s.Substring(1)));
        Assert.Equal("[\"N7\",null]", JsonData.Serialize(new int?[] { 7, null }, options));
        Assert.Equal(7, JsonData.Deserialize<int?>("\"N7\"", options));
        Assert.Throws<DataKitException>(() => JsonData.Deserialize<int>("\"Nx\"", options));
        Assert.Equal("7", JsonData.Serialize(7));
    }

    /// <summary>
    /// 语法错误与不完整的根值不能被当作 null
    /// </summary>
    /// <param name="text">无效文本</param>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("/*only*/")]
    [InlineData("{")]
    [InlineData("[1")]
    [InlineData("{}{}")]
    [InlineData("undefined")]
    [InlineData("{\"a\":}")]
    [InlineData("bad")]
    public void InvalidInput(string text) =>
        Assert.Equal(
            DataErrorCode.InvalidFormat,
            Assert.Throws<DataKitException>(() => JsonData.Deserialize<object>(text)).ErrorCode
        );

    /// <summary>
    /// 限制嵌套深度并保留解析位置
    /// </summary>
    [Fact]
    public void DepthAndLocation()
    {
        var error = Assert.Throws<DataKitException>(() =>
            JsonData.Deserialize<object>("[\n[1]]", new() { MaxDepth = 1 })
        );
        Assert.Equal(2L, error.Location!.LineNumber);
        Assert.NotNull(error.InnerException);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            JsonData.Deserialize<int>("1", new() { MaxDepth = 0 })
        );
    }

    /// <summary>
    /// 导出签名和泛型参数不携带引擎类型
    /// </summary>
    [Fact]
    public void PublicSurface()
    {
        foreach (var type in typeof(JsonData).Assembly.GetExportedTypes())
        {
            foreach (
                var method in type.GetMethods(
                    BindingFlags.DeclaredOnly
                        | BindingFlags.Public
                        | BindingFlags.Static
                        | BindingFlags.Instance
                )
            )
            {
                Assert.DoesNotContain("Newtonsoft", method.ToString()!);
            }
        }
    }
    #endregion


    #region 嵌套历史记录
    /// <summary>
    /// 历史接口字段在字典内仍须逐项授权，写出时移除元数据并保留空集合及空元素
    /// </summary>
    [Fact]
    public void BoundaryLegacy()
    {
        const string text = """{"组":[{"$type":"Old.Item, Old","old_id":7},null],"空":[]}""";
        var options = new JsonOptions();
        Assert.Equal(
            DataErrorCode.TypeNotAllowed,
            Assert
                .Throws<DataKitException>(() =>
                    JsonData.Deserialize<Dictionary<string, List<IItem?>>>(text, options)
                )
                .ErrorCode
        );
        options.AllowLegacyType<Item>("Old.Item, Old");
        var groups = JsonData.Deserialize<Dictionary<string, List<IItem?>>>(text, options)!;
        Assert.Equal(7, Assert.IsType<Item>(groups["组"][0]).Id);
        Assert.Null(groups["组"][1]);
        Assert.Empty(groups["空"]);
        var clean = JsonData.Serialize(groups, options);
        Assert.DoesNotContain("$type", clean);
        var copy = JsonData.Deserialize<Dictionary<string, List<Item?>>>(clean)!;
        Assert.Equal(7, copy["组"][0]!.Id);
        Assert.Null(copy["组"][1]);
        Assert.Empty(copy["空"]);
    }

    /// <summary>
    /// 空字典和空字符串分别保留对象与文本形态
    /// </summary>
    [Fact]
    public void BoundaryObjects()
    {
        Assert.Equal("{}", JsonData.Serialize(new Dictionary<string, int>()));
        Assert.Empty(JsonData.Deserialize<Dictionary<string, int>>("{}")!);
        Assert.Equal("", JsonData.Deserialize<string>(JsonData.Serialize("")));
    }

    /// <summary>
    /// 完整文档中的类型错误应指向失败元素，不能沿用上一个已读取的数组索引
    /// </summary>
    /// <param name="json">包含非整数元素的数组</param>
    /// <param name="member">失败元素路径</param>
    /// <param name="line">失败元素所在行</param>
    [Theory]
    [InlineData("""{"items":[1,{}]}""", "items[1]", 1)]
    [InlineData("{\"items\":[\n{}]}", "items[0]", 2)]
    [InlineData("{\"items\":[1,2,\n  []]}", "items[2]", 2)]
    public void BoundaryConversion(string json, string member, int line)
    {
        var error = Assert.Throws<DataKitException>(() =>
            JsonData.Deserialize<Dictionary<string, int[]>>(json)
        );
        Assert.Equal(DataErrorCode.DeserializationFailed, error.ErrorCode);
        Assert.Equal(member, error.Location!.MemberPath);
        Assert.Equal(line, error.Location.LineNumber);
        Assert.IsType<JsonReaderException>(error.InnerException);
    }
    #endregion

    #region 历史兼容
    /// <summary>
    /// 无元数据的旧文件无需授权，兼容 UTF-8 标记和历史别名
    /// </summary>
    [Fact]
    public void PlainLegacyStream()
    {
        using var input = new ForwardStream(
            Encoding.UTF8.GetBytes("\uFEFF{\r\n  \"old_id\": 12\r\n}")
        );
        Assert.Equal(12, JsonData.Read<Item>(input)!.Id);
        Assert.True(input.CanRead);
    }

    /// <summary>
    /// 脱敏的泛型集合和多态项目须分别登记，写回使用普通数组
    /// </summary>
    [Fact]
    public void MappedCollection()
    {
        const string list = "Legacy.List`1[[Old.Item, Old]], Old";
        const string json =
            """{"$type":"Legacy.List`1[[Old.Item, Old]], Old","$values":[{"$type":"Old.Item, Old","old_id":5}]}""";
        var options = new JsonOptions();
        options.AllowLegacyType<List<IItem>>(list);
        Assert.Equal(
            DataErrorCode.TypeNotAllowed,
            Assert
                .Throws<DataKitException>(() => JsonData.Deserialize<List<IItem>>(json, options))
                .ErrorCode
        );
        options.AllowLegacyType<Item>("Old.Item, Old");
        var items = JsonData.Deserialize<List<IItem>>(json, options)!;
        Assert.Equal(5, Assert.IsType<Item>(Assert.Single(items)).Id);
        Assert.Equal("[{\"old_id\":5}]", JsonData.Serialize(items, options));
        Assert.Throws<DataKitException>(() => JsonData.Deserialize<Sample>(json, options));
        Assert.Equal(
            DataErrorCode.TypeNotAllowed,
            Assert.Throws<DataKitException>(() => JsonData.Deserialize<List<IItem>>(json)).ErrorCode
        );
    }

    /// <summary>
    /// 拒绝未知、错位、重复、转义和嵌套的元数据
    /// </summary>
    /// <param name="json">带未授权元数据的输入</param>
    [Theory]
    [InlineData("""{"$type":"old.item, Old"}""")]
    [InlineData("""{"$type":"Old.Item, Other"}""")]
    [InlineData("""{"$type":"Old.Item, Old","$type":"Old.Item, Old"}""")]
    [InlineData("""{"extra":{"\u0024type":"Other"}}""")]
    [InlineData("""{"a":1,"$type":"Old.Item, Old"}""")]
    [InlineData("""{"$values":[]}""")]
    [InlineData("""{"$ref":"1"}""")]
    [InlineData("""{"$type":null}""")]
    public void DeniesMetadata(string json)
    {
        var options = new JsonOptions();
        options.AllowLegacyType<Item>("Old.Item, Old");
        Assert.Equal(
            DataErrorCode.TypeNotAllowed,
            Assert
                .Throws<DataKitException>(() => JsonData.Deserialize<Sample>(json, options))
                .ErrorCode
        );
    }

    /// <summary>
    /// 即使宿主全局允许类型恢复，默认服务也独立拒绝
    /// </summary>
    [Fact]
    public void IndependentSettings()
    {
        var previous = JsonConvert.DefaultSettings;
        try
        {
            JsonConvert.DefaultSettings = () =>
                new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.All };
            Assert.Equal(
                DataErrorCode.TypeNotAllowed,
                Assert
                    .Throws<DataKitException>(() =>
                        JsonData.Deserialize<object>("""{"$type":"Old.Item, Old"}""")
                    )
                    .ErrorCode
            );
            Assert.DoesNotContain("$type", JsonData.Serialize(new Sample()));
        }
        finally
        {
            JsonConvert.DefaultSettings = previous;
        }
    }
    #endregion


    #region 流和文件
    /// <summary>
    /// 预取消不访问输出流，数值读取不依赖宿主区域
    /// </summary>
    [Fact]
    public async Task CancellationAndOutput()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            JsonData.WriteAsync(stream, 1, token: new(true))
        );
        Assert.Equal(0, stream.Length);
        Assert.Throws<OperationCanceledException>(() => JsonData.Serialize(1, token: new(true)));
        Assert.Throws<OperationCanceledException>(() =>
            JsonData.Deserialize<int>("1", token: new(true))
        );
        JsonData.Write(stream, 1.25m);
        Assert.Equal("1.25", Encoding.UTF8.GetString(stream.ToArray()));
        stream.Position = 0;
        Assert.Equal(1.25m, await JsonData.ReadAsync<decimal>(stream));
    }

    /// <summary>
    /// 从当前位置读写，验证字节序标记、编码冲突和所有权
    /// </summary>
    [Fact]
    public async Task Streams()
    {
        IJsonService service = new JsonService();
        using var stream = new MemoryStream();
        stream.WriteByte(1);
        await service.WriteAsync(
            stream,
            "文本",
            new()
            {
                Encoding = new() { Encoding = Encoding.Unicode, EmitBom = true },
            }
        );
        stream.Position = 1;
        Assert.Equal("文本", service.Read<string>(stream));
        stream.Position = 1;
        Assert.Equal(
            DataErrorCode.InvalidEncoding,
            (
                await Assert.ThrowsAsync<DataKitException>(() =>
                    service.ReadAsync<string>(
                        stream,
                        new() { Encoding = new() { Encoding = Encoding.UTF8 } }
                    )
                )
            ).ErrorCode
        );
        Assert.True(stream.CanRead);
    }

    /// <summary>
    /// 异步读取错误与取消都保留外部流
    /// </summary>
    [Fact]
    public async Task StreamFailures()
    {
        using var stream = new MemoryStream(new byte[] { 255 }, false);
        Assert.Equal(
            DataErrorCode.InvalidEncoding,
            Assert.Throws<DataKitException>(() => JsonData.Read<int>(stream)).ErrorCode
        );
        Assert.Throws<NotSupportedException>(() => JsonData.Write(stream, 1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            JsonData.ReadAsync<int>(stream, token: new(true))
        );
        Assert.True(stream.CanRead);
    }

    /// <summary>
    /// 在独立目录验证替换、独占、取消、空文件和失败清理
    /// </summary>
    [Fact]
    public async Task SafeSave()
    {
        var dir = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))
        );
        var path = Path.Combine(dir.FullName, "sample.json");
        try
        {
            Assert.Throws<FileNotFoundException>(() => JsonData.Read<int>(path));
            File.WriteAllBytes(path, Array.Empty<byte>());
            var error = Assert.Throws<DataKitException>(() => JsonData.Read<string>(path));
            Assert.Equal(path, error.FilePath);
            Assert.Equal(DataErrorCode.InvalidFormat, error.ErrorCode);
            JsonData.Write(path, 1);
            await JsonData.WriteAsync(path, 2);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                JsonData.WriteAsync(
                    path,
                    3,
                    new()
                    {
                        MaxDepth = 0,
                        Save = new() { Mode = FileSaveMode.Overwrite },
                    }
                )
            );
            Assert.Equal(2, await JsonData.ReadAsync<int>(path));
            Assert.Equal(new byte[] { 50 }, File.ReadAllBytes(path));
            Assert.Throws<IOException>(() =>
                JsonData.Write(path, 3, new() { Save = new() { Mode = FileSaveMode.CreateNew } })
            );
            using (
                var locked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            )
            {
                Assert.Throws<IOException>(() => JsonData.Read<int>(path));
                if (Path.DirectorySeparatorChar == '\\')
                    Assert.Throws<IOException>(() => JsonData.Write(path, 4));
            }
            var options = new JsonOptions();
            options.AddStringConverter<int>(_ => throw new FormatException(), int.Parse);
            Assert.Equal(
                DataErrorCode.SerializationFailed,
                Assert.Throws<DataKitException>(() => JsonData.Write(path, 5, options)).ErrorCode
            );
            using var cts = new CancellationTokenSource();
            options = new();
            options.AddStringConverter<int>(
                x =>
                {
                    cts.Cancel();
                    return x.ToString();
                },
                int.Parse
            );
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                JsonData.WriteAsync(path, 6, options, cts.Token)
            );
            Assert.Equal(2, JsonData.Read<int>(path));
            Assert.Single(dir.GetFiles());
        }
        finally
        {
            File.Delete(path);
            dir.Delete();
        }
    }
    #endregion


    #region 嵌套类型
    /// <summary>
    /// 禁止回退到起点的历史文件输入
    /// </summary>
    /// <param name="bytes">包含字节序标记的样本</param>
    private sealed class ForwardStream(byte[] bytes) : MemoryStream(bytes, false)
    {
        #region Prop
        /// <inheritdoc />
        public override bool CanSeek => false;

        /// <inheritdoc />
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        #endregion


        #region Override MemoryStream
        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
        #endregion
    }

    /// <summary>
    /// 历史多态目标
    /// </summary>
    private interface IItem { }

    /// <summary>
    /// 带旧字段别名的脱敏项目
    /// </summary>
    private sealed class Item : IItem
    {
        #region Prop
        /// <summary>
        /// 历史标识
        /// </summary>
        [JsonProperty("old_id")]
        public int Id { get; set; }
        #endregion
    }

    /// <summary>
    /// 包含默认值和嵌套集合的测试模型
    /// </summary>
    private sealed class Sample
    {
        #region Prop
        /// <summary>
        /// 区分未赋值与显式空值
        /// </summary>
        public string? Label { get; set; } = "initial";

        /// <summary>
        /// 验证枚举名称
        /// </summary>
        public DayOfWeek State { get; set; }

        /// <summary>
        /// 按原始键保存的可空数字
        /// </summary>
        public Dictionary<string, List<decimal?>> Data { get; set; } = new();
        #endregion
    }
    #endregion
}
