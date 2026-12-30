using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using DataKit.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Xunit;

namespace DataKit.Json.Tests;

/// <summary>
/// 用独立协议样本核对历史名称和多态对象图
/// </summary>
public sealed class LegacyTests
{
    #region Field
    /// <summary>
    /// 旧版完整程序集标识
    /// </summary>
    private const string OldName =
        "Old.Part, Old, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";
    #endregion


    #region 历史互读
    /// <summary>
    /// 旧集合包装按登记顺序写回，独立读取器按固定字段检查两种输出
    /// </summary>
    [Fact]
    public void ReadAndWriteVersions()
    {
        const string sample =
            """{"$type":"Legacy.List`1[[Old.Part, Old]], Old","$values":[{"$type":"Old.Part, Old, Version=2.0.0.0","code":8},null]}""";
        var options = new JsonOptions();
        options.AllowLegacyType<List<IPart?>>("Legacy.List`1[[Old.Part, Old]], Old");
        options.AllowLegacyType<Part>(OldName);
        options.AllowLegacyType<Part>("Old.Part, Old, Version=2.0.0.0");
        options.AllowLegacyType<Part>("part");
        var parts = JsonData.Deserialize<List<IPart?>>(sample, options)!;
        Assert.Equal(8, Assert.IsType<Part>(parts[0]).Code);
        var plain = JsonData.Serialize(parts, options);
        Assert.Equal("""[{"code":8},null]""", plain);
        Assert.Equal(8, JsonConvert.DeserializeObject<List<Part?>>(plain)![0]!.Code);
        Assert.Equal(
            8,
            JsonData.Deserialize<Part>(JsonConvert.SerializeObject(new Part { Code = 8 }))!.Code
        );
        options.WriteLegacyTypes = true;
        var output = JsonData.Serialize(parts, options);
        var legacy = new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.Auto,
            SerializationBinder = new OldReader(),
        };
        var restored = JsonConvert.DeserializeObject<List<IPart?>>(output, legacy)!;
        Assert.Equal(8, Assert.IsType<Part>(restored[0]).Code);
        Assert.Null(restored[1]);
        var old = JObject.Parse(output);
        Assert.Equal("Legacy.List`1[[Old.Part, Old]], Old", (string?)old["$type"]);
        Assert.Equal(OldName, (string?)old["$values"]![0]!["$type"]);
        Assert.Equal(8, (int)old["$values"]![0]!["code"]!);
        Assert.Null(JsonData.Deserialize<List<IPart?>>(output, options)![1]);
        Assert.IsType<Part>(JsonData.Deserialize<IPart>("""{"$type":"part"}""", options));
        Assert.Throws<ArgumentException>(() => options.AllowLegacyType<Part>("part"));
        Assert.Throws<ArgumentException>(() => options.AllowLegacyType<Group>("part"));
        Assert.Throws<ArgumentException>(() => options.AllowLegacyType<Base>("base"));
        Assert.Throws<ArgumentException>(() => options.AllowLegacyType<Part>("Old.Part,Old"));
        Assert.Throws<ArgumentException>(() => options.AllowLegacyType<Part>("Old.List[[Part]"));
        Assert.Equal(
            DataErrorCode.TypeNotAllowed,
            DataResult.Run(() => JsonData.Deserialize<object>(output)).ErrorCode
        );
        Assert.Equal(
            DataErrorCode.TypeNotAllowed,
            DataResult
                .Run(() =>
                    JsonData.Deserialize<object>(output.Replace("1.0.0.0", "3.0.0.0"), options)
                )
                .ErrorCode
        );
    }

    /// <summary>
    /// 同时还原派生类、接口字典、并发字典和空列表
    /// </summary>
    [Fact]
    public void NestedContracts()
    {
        var part = new Part { Code = 7 };
        var group = new Group
        {
            Item = part,
            Abstract = part,
            Parent = part,
        };
        group.Index["一"] = part;
        group.Live["二"] = part;
        group.Rows.Add(new List<IPart?> { part, null });
        group.Rows.Add([]);
        var options = new JsonOptions { WriteLegacyTypes = true };
        options.AllowLegacyType<Group>("group");
        options.AllowLegacyType<Part>("part");
        options.AllowLegacyType<Dictionary<string, IPart>>("index");
        options.AllowLegacyType<ConcurrentDictionary<string, IPart>>("live");
        options.AllowLegacyType<List<List<IPart?>>>("rows");
        Assert.Equal(
            DataErrorCode.SerializationFailed,
            DataResult.Run(() => JsonData.Serialize(group, options)).ErrorCode
        );
        options.AllowLegacyType<List<IPart?>>("row");
        var json = JsonData.Serialize(group, options);
        var copy = DataResult.Run(() => JsonData.Deserialize<Group>(json, options)).Value!;
        foreach (
            var item in new object?[]
            {
                copy.Item,
                copy.Abstract,
                copy.Parent,
                copy.Index["一"],
                copy.Live["二"],
                copy.Rows[0][0],
            }
        )
            Assert.Equal(7, Assert.IsType<Part>(item).Code);
        Assert.Null(copy.Rows[0][1]);
        Assert.Empty(copy.Rows[1]);
        Assert.Equal(
            DataErrorCode.DeserializationFailed,
            DataResult.Run(() => JsonData.Deserialize<IPart>(json, options)).ErrorCode
        );
    }
    #endregion


    #region 拒绝与保存保护
    /// <summary>
    /// 拒绝不匹配、残缺或多余的集合包装
    /// </summary>
    /// <param name="json">不符合登记契约的输入</param>
    [Theory]
    [InlineData("""{"$type":"part","$values":[]}""")]
    [InlineData("""{"$type":"list","$values":{}}""")]
    [InlineData("""{"$type":"list","$values":[],"more":1}""")]
    [InlineData("""{"$type":"list"}""")]
    public void InvalidWrapper(string json)
    {
        var options = new JsonOptions();
        options.AllowLegacyType<Part>("part");
        options.AllowLegacyType<List<int>>("list");
        Assert.Equal(
            DataErrorCode.TypeNotAllowed,
            DataResult.Run(() => JsonData.Deserialize<object>(json, options)).ErrorCode
        );
    }

    /// <summary>
    /// 超限提前停止读取，未登记类型及伪造元数据不能提交
    /// </summary>
    [Fact]
    public void GuardFile()
    {
        var options = new JsonOptions { MaxCharacters = 2, WriteLegacyTypes = true };
        using var stream = new MemoryStream(new byte[64]);
        Assert.Equal(
            DataErrorCode.ResourceLimitExceeded,
            DataResult.Run(() => JsonData.Read<int>(stream, options)).ErrorCode
        );
        Assert.Equal(13, stream.Position);
        Assert.Equal(
            DataErrorCode.ResourceLimitExceeded,
            DataResult.Run(() => JsonData.Deserialize<int>("123", options)).ErrorCode
        );
        Assert.Equal(12, JsonData.Deserialize<int>("12", options));
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "12");
            Assert.Equal(
                DataErrorCode.SerializationFailed,
                DataResult.Run(() => JsonData.Write(path, new Part(), options)).ErrorCode
            );
            options.AllowLegacyType<Part>("part");
            Assert.Throws<DataKitException>(() =>
                JsonData.Write(path, JObject.Parse("""{"$type":"part"}"""), options)
            );
            Assert.Throws<OperationCanceledException>(() =>
                DataResult.Run(() =>
                    JsonData.Write(path, new Part(), options, new CancellationToken(true))
                )
            );
            Assert.Equal("12", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
    #endregion


    #region 嵌套类型
    /// <summary>
    /// 独立模拟旧读取端，只接受固定的两种历史名称
    /// </summary>
    private sealed class OldReader : ISerializationBinder
    {
        #region Override ISerializationBinder
        /// <inheritdoc />
        public Type BindToType(string? assemblyName, string typeName) =>
            (typeName + ", " + assemblyName) switch
            {
                "Legacy.List`1[[Old.Part, Old]], Old" => typeof(List<IPart?>),
                OldName => typeof(Part),
                _ => throw new JsonSerializationException("无法识别旧类型。"),
            };

        /// <inheritdoc />
        public void BindToName(
            Type serializedType,
            out string? assemblyName,
            out string? typeName
        ) => throw new NotSupportedException();
        #endregion
    }

    /// <summary>
    /// 旧接口占位
    /// </summary>
    private interface IPart { }

    /// <summary>
    /// 可实例化基类
    /// </summary>
    private class Parent { }

    /// <summary>
    /// 中间抽象层
    /// </summary>
    private abstract class Base : Parent { }

    /// <summary>
    /// 仅持久化旧编号的派生类
    /// </summary>
    private sealed class Part : Base, IPart
    {
        #region Prop
        /// <summary>
        /// 可空历史编号
        /// </summary>
        [JsonProperty("code")]
        public int? Code { get; set; }

        /// <summary>
        /// 临时计算值
        /// </summary>
        [JsonIgnore]
        public int Cache => 42;
        #endregion
    }

    /// <summary>
    /// 包含多种声明类型的脱敏配置
    /// </summary>
    private sealed class Group
    {
        #region Prop
        /// <summary>
        /// 接口成员
        /// </summary>
        public IPart? Item { get; set; }

        /// <summary>
        /// 抽象成员
        /// </summary>
        public Base? Abstract { get; set; }

        /// <summary>
        /// 基类引用
        /// </summary>
        public Parent? Parent { get; set; }

        /// <summary>
        /// 按名称索引的接口
        /// </summary>
        public Dictionary<string, IPart> Index { get; set; } = new();

        /// <summary>
        /// 并发索引
        /// </summary>
        public ConcurrentDictionary<string, IPart> Live { get; set; } = new();

        /// <summary>
        /// 可含空元素的嵌套列表
        /// </summary>
        public List<List<IPart?>> Rows { get; set; } = [];
        #endregion
    }
    #endregion
}
