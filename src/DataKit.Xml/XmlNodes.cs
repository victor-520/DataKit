using System;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using DataKit.Core;

namespace DataKit.Xml;

/// <summary>
/// 转换内存 XML 配置并在独立文档中替换指定子树
/// </summary>
public static class XmlNodes
{
    #region 节点转换
    /// <summary>
    /// 从 DOM 或 LINQ to XML 文档或元素读取模型
    /// </summary>
    /// <typeparam name="T">可信目标类型</typeparam>
    /// <param name="node">文档或元素</param>
    /// <param name="options">类型映射与限额</param>
    /// <param name="token">取消令牌</param>
    /// <returns>目标值或允许的空值</returns>
    public static T? FromNode<T>(
        object node,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => (T?)FromNode(node, typeof(T), options, token);

    /// <summary>
    /// 使用调用方提供的类型映射节点，禁止从配置解析类型名
    /// </summary>
    /// <param name="node">XmlDocument、XmlElement、XDocument 或 XElement</param>
    /// <param name="type">可信目标类型</param>
    /// <param name="options">类型映射与限额</param>
    /// <param name="token">取消令牌</param>
    /// <returns>目标值或允许的空值</returns>
    /// <exception cref="DataKitException">文档不安全、超限或映射失败</exception>
    public static object? FromNode(
        object node,
        Type type,
        XmlOptions? options = null,
        CancellationToken token = default
    )
    {
        if (node == null)
            throw new ArgumentNullException(nameof(node));
        if (type == null)
            throw new ArgumentNullException(nameof(type));
        token.ThrowIfCancellationRequested();
        options ??= new();
        XmlCodec.Validate(options);
        XmlCodec.CheckNode(node, options, token);
        var xml = node is XmlNode dom
            ? dom.OuterXml
            : ((XNode)node).ToString(SaveOptions.DisableFormatting);
        return XmlCodec.Deserialize(xml, type, options, null, token);
    }

    /// <summary>
    /// 按对象实际类型生成独立 DOM 根元素
    /// </summary>
    /// <param name="value">非空模型或 XML 文档、元素</param>
    /// <param name="options">命名空间与限额</param>
    /// <param name="token">取消令牌</param>
    /// <returns>安全解析后的根元素</returns>
    public static XmlElement ToElement(
        object value,
        XmlOptions? options = null,
        CancellationToken token = default
    )
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        options ??= new();
        var xml = XmlCodec.Serialize(value, options, null, token, runtimeType: value.GetType());
        return XmlCodec.Deserialize<XmlElement>(xml, options, null, token)!;
    }
    #endregion


    #region 配置节点
    /// <summary>
    /// 按展开名查找唯一的直接子元素
    /// </summary>
    /// <param name="parent">父元素</param>
    /// <param name="name">包含命名空间的元素名</param>
    /// <returns>原节点，缺失时返回 null</returns>
    /// <exception cref="InvalidOperationException">同名节点不唯一</exception>
    public static XmlElement? FindChild(XmlElement parent, XName name)
    {
        if (parent == null)
            throw new ArgumentNullException(nameof(parent));
        if (name == null)
            throw new ArgumentNullException(nameof(name));
        XmlElement? found = null;
        foreach (XmlNode child in parent.ChildNodes)
        {
            if (
                child is not XmlElement element
                || element.LocalName != name.LocalName
                || element.NamespaceURI != name.NamespaceName
            )
                continue;
            if (found != null)
                throw new InvalidOperationException("目标子元素不唯一。");
            found = element;
        }
        return found;
    }

    /// <summary>
    /// 在文档副本中替换根下唯一的同名直接子树，保留其余内容
    /// </summary>
    /// <param name="document">原配置文档</param>
    /// <param name="replacement">以展开名定位目标的替换元素</param>
    /// <param name="options">完整文档与子树限额</param>
    /// <param name="token">取消令牌</param>
    /// <returns>校验后的新文档</returns>
    /// <exception cref="InvalidOperationException">目标缺失或不唯一</exception>
    public static XmlDocument ReplaceChild(
        XmlDocument document,
        XmlElement replacement,
        XmlOptions? options = null,
        CancellationToken token = default
    )
    {
        var copy = FromNode<XmlDocument>(document, options, token)!;
        var element = FromNode<XmlElement>(replacement, options, token)!;
        var root = copy.DocumentElement!;
        var target =
            FindChild(root, XName.Get(element.LocalName, element.NamespaceURI))
            ?? throw new InvalidOperationException("找不到目标子元素。");
        root.ReplaceChild(copy.ImportNode(element, true), target);
        return FromNode<XmlDocument>(copy, options, token)!;
    }
    #endregion
}
