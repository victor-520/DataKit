using System.Xml.Serialization;
using DataKit.Core.IO;
using DataKit.Core.Text;

namespace DataKit.Xml;

/// <summary>
/// 单次 XML 转换和保存策略，操作期间请勿修改
/// </summary>
public sealed class XmlOptions
{
    #region Prop
    /// <summary>
    /// 字节编码与标记，默认严格 UTF-8 无 BOM，历史代码页须显式指定
    /// </summary>
    public TextEncodingOptions? Encoding { get; set; }

    /// <summary>
    /// 文件提交策略，默认安全替换
    /// </summary>
    public FileSaveOptions? Save { get; set; }

    /// <summary>
    /// 对象映射使用的默认命名空间，文档沿用原节点名称
    /// </summary>
    public string? DefaultNamespace { get; set; }

    /// <summary>
    /// 对象写出时的前缀映射，留空沿用序列化器默认值
    /// </summary>
    public XmlSerializerNamespaces? Namespaces { get; set; }

    /// <summary>
    /// 写出时缩进元素，已有文档空白会保留
    /// </summary>
    public bool Indent { get; set; } = true;

    /// <summary>
    /// 写出时省略 XML 声明
    /// </summary>
    public bool OmitXmlDeclaration { get; set; }

    /// <summary>
    /// 读写文本的 UTF-16 代码单元上限，包含声明，必须为正数
    /// </summary>
    public int MaxCharacters { get; set; } = 8 * 1024 * 1024;

    /// <summary>
    /// 元素层数上限，根为第一层，必须为正数
    /// </summary>
    public int MaxDepth { get; set; } = 64;
    #endregion
}
