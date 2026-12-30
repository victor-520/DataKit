using System;
using System.IO;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using DataKit.Core;
using Xunit;

namespace DataKit.Xml.Tests;

/// <summary>
/// 验证独立模块样本和节点入口的安全边界
/// </summary>
public sealed class NodeTests
{
    #region 模块转换
    /// <summary>
    /// 同名异命名空间节点、声明、属性与空白不受目标替换影响
    /// </summary>
    [Fact]
    public void ReplaceModule()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8" standalone="yes"?>
            <Root xmlns="urn:a" xmlns:b="urn:b" b:id="保留">
              <!--说明--><b:Module><![CDATA[中文<&]]></b:Module>
              <Module Name="原件"/><Empty/>
            </Root>
            """;
        var options = new XmlOptions { DefaultNamespace = "urn:a", Indent = false };
        var doc = XmlData.Deserialize<XmlDocument>(xml)!;
        XName name = XName.Get("Module", "urn:a");
        XmlNode node = XmlNodes.FindChild(doc.DocumentElement!, name)!;
        var module = Assert.IsType<XmlTests.Module>(
            XmlNodes.FromNode(node, typeof(XmlTests.Module), options)
        );
        Assert.Equal("原件", module.Name);
        module.Name = "替换";
        var next = XmlNodes.ToElement(module, options);
        var copy = XmlNodes.ReplaceChild(doc, next, options);
        Assert.Equal("原件", XmlNodes.FromNode<XmlTests.Module>(node, options)!.Name);
        Assert.Equal("替换", XmlNodes.FindChild(copy.DocumentElement!, name)!.GetAttribute("Name"));
        Assert.Equal("保留", copy.DocumentElement!.GetAttribute("id", "urn:b"));
        using var bytes = new MemoryStream();
        XmlData.Write(bytes, copy, options);
        bytes.Position = 0;
        var result = XmlData.Read<XDocument>(bytes)!;
        Assert.Equal("yes", result.Declaration!.Standalone);
        Assert.Contains("<!--说明-->", result.ToString(SaveOptions.DisableFormatting));
        Assert.Contains("<![CDATA[中文<&]]>", result.ToString(SaveOptions.DisableFormatting));
        Assert.NotNull(result.Root!.Element(XName.Get("Empty", "urn:a")));
        Assert.IsType<XText>(result.Root.FirstNode);
        Assert.Equal(
            "替换",
            XmlNodes.FromNode<XmlTests.Module>(result.Root.Element(name)!, options)!.Name
        );
        Assert.Equal("Root", XmlNodes.FromNode<XmlElement>(result)!.Name);
        Assert.IsType<XmlElement>(XmlData.Deserialize<XmlNode>(XmlData.Serialize(node)));
        using var reader = new XmlNodeReader(next);
        var old = new XmlSerializer(typeof(XmlTests.Module), "urn:a");
        Assert.Equal("替换", Assert.IsType<XmlTests.Module>(old.Deserialize(reader)).Name);
    }
    #endregion


    #region 节点安全
    /// <summary>
    /// 来自外部解析器的内存文档和子节点也禁止 DTD
    /// </summary>
    [Fact]
    public void DenyDocumentType()
    {
        var doc = new XmlDocument { XmlResolver = null };
        doc.AppendChild(doc.CreateDocumentType("Root", null, null, null));
        doc.AppendChild(doc.CreateElement("Root"));
        var other = new XDocument(
            new XDocumentType("Root", null, null, null),
            new XElement("Root")
        );
        foreach (var node in new object[] { doc, doc.DocumentElement!, other, other.Root! })
        {
            Assert.Equal(
                DataErrorCode.InvalidFormat,
                DataResult.Run(() => XmlNodes.FromNode<XmlElement>(node)).ErrorCode
            );
            Assert.Throws<DataKitException>(() => XmlData.Serialize(node));
        }
    }

    /// <summary>
    /// 缺失、歧义、合并后超限和取消均不修改原件
    /// </summary>
    [Fact]
    public void GuardReplacement()
    {
        var doc = XmlData.Deserialize<XmlDocument>("<R><A/><A/><B/></R>")!;
        var original = doc.OuterXml;
        Assert.Null(XmlNodes.FindChild(doc.DocumentElement!, "C"));
        Assert.Throws<InvalidOperationException>(() =>
            XmlNodes.ReplaceChild(doc, doc.CreateElement("A"))
        );
        Assert.Throws<InvalidOperationException>(() =>
            XmlNodes.ReplaceChild(doc, doc.CreateElement("C"))
        );
        var element = XmlData.Deserialize<XmlElement>("<B><C/></B>")!;
        var result = DataResult.Run(() =>
            XmlNodes.ReplaceChild(doc, element, new() { MaxDepth = 2 })
        );
        Assert.Equal(DataErrorCode.ResourceLimitExceeded, result.ErrorCode);
        Assert.Equal(
            DataErrorCode.ResourceLimitExceeded,
            DataResult
                .Run(() => XmlNodes.FromNode<XElement>(doc, new() { MaxCharacters = 5 }))
                .ErrorCode
        );
        Assert.Throws<OperationCanceledException>(() =>
            XmlNodes.ReplaceChild(doc, element, token: new CancellationToken(true))
        );
        Assert.Equal(original, doc.OuterXml);
    }
    #endregion
}
