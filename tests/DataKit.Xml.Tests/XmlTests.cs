using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using DataKit.Core;
using DataKit.Core.IO;
using DataKit.Core.Text;
using Xunit;

namespace DataKit.Xml.Tests;

/// <summary>
/// 验证内置映射、受限读取和文件提交契约
/// </summary>
public sealed class XmlTests
{
    #region 对象与节点
    /// <summary>
    /// 静态入口与注入服务共享声明类型、命名空间和空值语义
    /// </summary>
    [Fact]
    public void ModelRoundTrip()
    {
        IXmlService service = new XmlService();
        var ns = new XmlSerializerNamespaces();
        ns.Add("m", "urn:test");
        var options = new XmlOptions { DefaultNamespace = "urn:test", Namespaces = ns };
        var value = new List<Module>
        {
            new() { Name = "中&\"<>", Values = [1, null, 3] },
        };
        var text = service.Serialize(value, options);
        Assert.Contains("m:Module", text);
        Assert.Contains("&amp;", text);
        Assert.Contains("\n", text);
        var item = Assert.Single(XmlData.Deserialize<List<Module>>(text, options)!);
        Assert.Equal(value[0].Name, item.Name);
        Assert.Equal(value[0].Values, item.Values);
        Assert.Null(service.Deserialize<int?>(XmlData.Serialize<int?>(null)));
        Assert.Equal(3, service.Deserialize<int?>(XmlData.Serialize<int?>(3)));
    }

    /// <summary>
    /// 以脱敏模块节点验证历史 XmlSerializer 和缺失成员行为
    /// </summary>
    [Fact]
    public void LegacyNode()
    {
        const string xml =
            "<Modules><Module Name='测试'><Values><int>7</int></Values><Extra /></Module></Modules>";
        var node = XmlData.Deserialize<XDocument>(xml)!.Root!.Element("Module")!;
        var model = XmlData.Deserialize<Module>(node.ToString())!;
        Assert.Equal(7, Assert.Single(model.Values));
        using var reader = new StringReader(XmlData.Serialize(model));
        var old = Assert.IsType<Module>(new XmlSerializer(typeof(Module)).Deserialize(reader));
        Assert.Equal("测试", old.Name);
        Assert.Null(XmlData.Deserialize<Module>("<Module />")!.Name);
    }

    /// <summary>
    /// 按历史资源文件的根、子节点和路径属性形状更新
    /// </summary>
    [Fact]
    public void ResourceFile()
    {
        var doc = XmlData.Deserialize<XDocument>(
            "<LC_XML><ResourceFiles><ResourceFile Path='a' /></ResourceFiles></LC_XML>"
        )!;
        var file = doc.Descendants("ResourceFile").Single();
        file.SetAttributeValue("Path", "中文 & b");
        var saved = XmlData.Serialize(doc);
        Assert.Equal(
            "中文 & b",
            (string?)
                XmlData
                    .Deserialize<XElement>(saved)!
                    .Descendants("ResourceFile")
                    .Single()
                    .Attribute("Path")
        );
    }

    /// <summary>
    /// 验证限定名、增删、属性转义和 CDATA 终止序列
    /// </summary>
    [Fact]
    public void EditDocument()
    {
        XNamespace ns = "urn:demo";
        var root = XmlData.Deserialize<XElement>("<r xmlns='urn:demo'><v><![CDATA[a&b]]></v></r>")!;
        Assert.Null(root.Element("v"));
        Assert.Null(root.Attribute("missing"));
        Assert.IsType<XCData>(root.Element(ns + "v")!.FirstNode);
        root.SetAttributeValue(ns + "key", "a\"&<");
        root.SetElementValue(ns + "remove", 1);
        root.SetElementValue(ns + "remove", null);
        root.Add(new XCData("x]]>y"));
        var text = XmlData.Serialize(
            root,
            new XmlOptions { Indent = false, OmitXmlDeclaration = true }
        );
        Assert.DoesNotContain("<?xml", text);
        Assert.DoesNotContain("\n", text);
        var copy = XmlData.Deserialize<XElement>(text)!;
        Assert.Equal("a\"&<", (string?)copy.Attribute(ns + "key"));
        Assert.Null(copy.Element(ns + "remove"));
        Assert.Equal("a&bx]]>y", copy.Value);
        Assert.IsType<XCData>(copy.Element(ns + "v")!.FirstNode);
    }
    #endregion


    #region 命名空间边界
    /// <summary>
    /// 默认命名空间、同名限定属性和空命名空间子节点经过字节流往返后仍可区分
    /// </summary>
    /// <returns>字节流读写任务</returns>
    [Fact]
    public async Task BoundaryNamespaces()
    {
        XNamespace root = "urn:root";
        XNamespace other = "urn:other";
        const string value = "汉字<&>\"'\r\n\t";
        var element = new XElement(
            root + "r",
            new XAttribute("id", ""),
            new XAttribute(other + "id", value),
            new XElement(root + "v", value),
            new XElement("v", "")
        );
        using var stream = new MemoryStream();
        stream.WriteByte(42);
        await XmlData.WriteAsync(stream, element, new() { Indent = false });
        Assert.Equal(42, stream.ToArray()[0]);
        stream.Position = 1;
        var copy = await XmlData.ReadAsync<XElement>(stream);
        Assert.NotNull(copy);
        Assert.Equal(root + "r", copy.Name);
        Assert.Equal("", (string?)copy.Attribute("id"));
        Assert.Equal(value, (string?)copy.Attribute(other + "id"));
        Assert.Equal(value, copy.Element(root + "v")!.Value);
        Assert.Equal("", copy.Element("v")!.Value);
        Assert.True(stream.CanWrite);
    }
    #endregion

    #region 格式与限额
    /// <summary>
    /// 不允许空文档、多个根、实体声明和外部子集
    /// </summary>
    /// <param name="xml">违规输入</param>
    [Theory]
    [InlineData("")]
    [InlineData("<r/><s/>")]
    [InlineData("<r>")]
    [InlineData("<!DOCTYPE r [<!ENTITY x 'abc'>]><r>&x;</r>")]
    [InlineData("<!DOCTYPE r SYSTEM 'file:///unused'><r/>")]
    public void RejectInvalid(string xml)
    {
        var ex = Assert.Throws<DataKitException>(() => XmlData.Deserialize<XDocument>(xml));
        Assert.Equal(DataErrorCode.InvalidFormat, ex.ErrorCode);
        Assert.IsType<XmlException>(ex.InnerException);
    }

    /// <summary>
    /// 映射错误与标量转换失败分别分类
    /// </summary>
    [Fact]
    public void MappingErrors()
    {
        Assert.Equal(
            DataErrorCode.DeserializationFailed,
            Assert.Throws<DataKitException>(() => XmlData.Deserialize<int>("<other/>")).ErrorCode
        );
        var conversion = Assert.Throws<DataKitException>(() =>
            XmlData.Deserialize<int>("<int>bad</int>")
        );
        Assert.Equal(DataErrorCode.ConversionFailed, conversion.ErrorCode);
        Assert.Equal("/int", conversion.Location!.MemberPath);
        Assert.Throws<ArgumentNullException>(() => XmlData.Deserialize<int>(null!));
        Assert.Throws<DataKitException>(() =>
            XmlData.Serialize(
                new XDocument(new XDocumentType("r", null, null, null), new XElement("r"))
            )
        );
    }

    /// <summary>
    /// 即使模型忽略子树也要执行安全扫描
    /// </summary>
    [Fact]
    public void Limits()
    {
        var o = new XmlOptions { MaxDepth = 1, MaxCharacters = 4 };
        Assert.Equal("r", XmlData.Deserialize<XElement>("<r/>", o)!.Name.LocalName);
        Assert.Equal(
            DataErrorCode.ResourceLimitExceeded,
            Assert
                .Throws<DataKitException>(() => XmlData.Deserialize<XElement>("<r />", o))
                .ErrorCode
        );
        using var big = new MemoryStream(new byte[1000]);
        Assert.Equal(
            DataErrorCode.ResourceLimitExceeded,
            Assert.Throws<DataKitException>(() => XmlData.Read<XElement>(big, o)).ErrorCode
        );
        Assert.True(big.Position < big.Length);
        o.MaxCharacters = 1000;
        Assert.Equal(
            DataErrorCode.ResourceLimitExceeded,
            Assert
                .Throws<DataKitException>(() =>
                    XmlData.Deserialize<Module>("<Module><unknown/></Module>", o)
                )
                .ErrorCode
        );
        Assert.Throws<DataKitException>(() =>
            XmlData.Serialize(new XElement("a", new XElement("b")), o)
        );
        o.MaxDepth = 0;
        Assert.Throws<ArgumentOutOfRangeException>(() => XmlData.Deserialize<int>("<int/>", o));
    }
    #endregion


    #region 编码与流
    /// <summary>
    /// 按历史页面配置形状载入嵌套列表并由框架读取写出结果
    /// </summary>
    [Fact]
    public void LegacyPage()
    {
        const string xml =
            "<HmiConfigs><HmiConfigsName>样例</HmiConfigsName><HmiPageConfigList><HmiPageConfig><PageIdx>1</PageIdx><PrimNameList><string>模拟</string></PrimNameList></HmiPageConfig></HmiPageConfigList></HmiConfigs>";
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var doc = XmlData.Read<XDocument>(input)!;
        var page = doc.Descendants("HmiPageConfig").Single();
        Assert.Equal(1, (int)page.Element("PageIdx")!);
        Assert.Equal("模拟", page.Element("PrimNameList")!.Element("string")!.Value);
        using var output = new MemoryStream();
        XmlData.Write(output, doc, new XmlOptions { Indent = false });
        output.Position = 0;
        Assert.True(XNode.DeepEquals(doc, XDocument.Load(output)));
    }

    /// <summary>
    /// 以实际字节核对声明、标记和历史中文代码页
    /// </summary>
    /// <param name="code">目标代码页</param>
    /// <param name="bom">是否写出标记</param>
    [Theory]
    [InlineData(65001, false)]
    [InlineData(65001, true)]
    [InlineData(1200, true)]
    [InlineData(1201, true)]
    [InlineData(1200, false)]
    [InlineData(1201, false)]
    [InlineData(936, false)]
    public async Task Encodings(int code, bool bom)
    {
#if NET8_0_OR_GREATER
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
        var encoding = Encoding.GetEncoding(code);
        var o = new XmlOptions
        {
            Encoding = new TextEncodingOptions { Encoding = encoding, EmitBom = bom },
        };
        using var stream = new MemoryStream();
        stream.WriteByte(1);
        await XmlData.WriteAsync(stream, "中文<&", o);
        var bytes = stream.ToArray().Skip(1).ToArray();
        var text = XmlData.Serialize("中文<&", o);
        Assert.Contains("encoding=\"" + encoding.WebName + "\"", text);
        Assert.Equal(
            (bom ? encoding.GetPreamble() : Array.Empty<byte>()).Concat(encoding.GetBytes(text)),
            bytes
        );
        stream.Position = 1;
        Assert.Equal("中文<&", await XmlData.ReadAsync<string>(stream, code == 936 ? o : null));
        Assert.True(stream.CanRead);
    }

    /// <summary>
    /// 声明冲突、非法字节及无法表示的字符均不得静默替换
    /// </summary>
    [Fact]
    public void EncodingErrors()
    {
        using var wrong = new MemoryStream(
            Encoding.UTF8.GetBytes("<?xml version='1.0' encoding='utf-16'?><x/>")
        );
        Assert.Equal(
            DataErrorCode.InvalidEncoding,
            Assert.Throws<DataKitException>(() => XmlData.Read<XElement>(wrong)).ErrorCode
        );
        using var bad = new MemoryStream(new byte[] { 255 });
        Assert.Equal(
            DataErrorCode.InvalidEncoding,
            Assert.Throws<DataKitException>(() => XmlData.Read<XElement>(bad)).ErrorCode
        );
        using var target = new MemoryStream();
        Assert.Equal(
            DataErrorCode.InvalidEncoding,
            Assert
                .Throws<DataKitException>(() =>
                    XmlData.Write(
                        target,
                        "中",
                        new XmlOptions
                        {
                            Encoding = new TextEncodingOptions { Encoding = Encoding.ASCII },
                        }
                    )
                )
                .ErrorCode
        );
        Assert.Equal(0, target.Length);
    }

    /// <summary>
    /// 不可定位流仅通过异步接口读取，取消后仍由调用方释放
    /// </summary>
    [Fact]
    public async Task CancelDuringRead()
    {
        using var source = new CancellationTokenSource();
        using var stream = new Input(source);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            XmlData.ReadAsync<XDocument>(stream, token: source.Token)
        );
        Assert.True(stream.CanRead);
        using var active = new Input(null);
        Assert.Equal("r", (await XmlData.ReadAsync<XElement>(active))!.Name.LocalName);
    }
    #endregion


    #region 文件提交
    /// <summary>
    /// 失败和取消保留旧字节，提交后验证读取、定位和文件释放
    /// </summary>
    [Fact]
    public async Task SaveSafely()
    {
        var dir = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))
        );
        var path = Path.Combine(dir.FullName, "config.xml");
        try
        {
            XmlData.Write(path, 1);
            var original = File.ReadAllBytes(path);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                XmlData.WriteAsync(
                    path,
                    2,
                    new()
                    {
                        MaxCharacters = 0,
                        Save = new() { Mode = FileSaveMode.Overwrite },
                    }
                )
            );
            Assert.Equal(original, File.ReadAllBytes(path));
            var failure = await Assert.ThrowsAsync<DataKitException>(() =>
                XmlData.WriteAsync(path, "bad\0")
            );
            Assert.Equal(path, failure.FilePath);
            Assert.Equal(DataErrorCode.SerializationFailed, failure.ErrorCode);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                XmlData.WriteAsync(path, 2, token: new CancellationToken(true))
            );
            Assert.ThrowsAny<IOException>(() =>
                XmlData.Write(
                    path,
                    2,
                    new XmlOptions { Save = new FileSaveOptions { Mode = FileSaveMode.CreateNew } }
                )
            );
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.ThrowsAny<IOException>(() => XmlData.Write(path, 2));
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Single(dir.GetFiles());
            await XmlData.WriteAsync(path, 2);
            Assert.Equal(2, await XmlData.ReadAsync<int>(path));
            File.WriteAllText(path, "<r>\n</x>");
            var error = Assert.Throws<DataKitException>(() => XmlData.Read<XDocument>(path));
            Assert.Equal(path, error.FilePath);
            Assert.Equal(2L, error.Location!.LineNumber);
            Assert.True(error.Location.ColumnNumber > 0);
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
    /// 不依赖业务程序集的可空集合模型
    /// </summary>
    public sealed class Module
    {
        #region Prop
        /// <summary>
        /// 缺失时保留空引用
        /// </summary>
        [XmlAttribute]
        public string? Name { get; set; }

        /// <summary>
        /// 可包含空项的读数
        /// </summary>
        public List<int?> Values { get; set; } = [];
        #endregion
    }

    /// <summary>
    /// 在首个字节块返回时按需取消
    /// </summary>
    /// <param name="source">可选取消源</param>
    private sealed class Input(CancellationTokenSource? source)
        : MemoryStream(Encoding.UTF8.GetBytes("<r/>"))
    {
        #region Prop
        /// <inheritdoc />
        public override bool CanSeek => false;
        #endregion


        #region Override MemoryStream
        /// <inheritdoc />
        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken
        )
        {
            var length = base.Read(buffer, offset, Math.Min(2, count));
            source?.Cancel();
            return Task.FromResult(length);
        }

        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
        #endregion
    }
    #endregion
}
