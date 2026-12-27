using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using DataKit.Core;
using DataKit.Core.Text;

namespace DataKit.Xml;

/// <summary>
/// 在进入模型映射前验证完整文档，避免忽略未知节点中的深层内容
/// </summary>
internal static class XmlCodec
{
    #region 文档校验
    /// <summary>
    /// 阻止无效限额退化为无限制读取
    /// </summary>
    /// <param name="options">当前读写策略</param>
    internal static void Validate(XmlOptions options)
    {
        if (options.MaxCharacters <= 0)
            throw new ArgumentOutOfRangeException(nameof(options.MaxCharacters));
        if (options.MaxDepth <= 0)
            throw new ArgumentOutOfRangeException(nameof(options.MaxDepth));
    }

    /// <summary>
    /// 两次读取均禁用 DTD 和外部解析，保留原始行列
    /// </summary>
    /// <param name="xml">已限制长度的文本</param>
    /// <returns>由调用方释放的读取器</returns>
    private static XmlReader Open(string xml) =>
        XmlReader.Create(
            new StringReader(xml),
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                CloseInput = true,
            }
        );

    /// <summary>
    /// 全量扫描根节点及尾部，字节来源另核对编码声明
    /// </summary>
    /// <param name="xml">完整文本</param>
    /// <param name="options">资源限额</param>
    /// <param name="path">可选文件路径</param>
    /// <param name="token">逐节点检查取消</param>
    /// <param name="encoding">实际解码器，字符串输入无需核对</param>
    private static void Scan(
        string xml,
        XmlOptions options,
        string? path,
        CancellationToken token,
        Encoding? encoding
    )
    {
        if (xml.Length > options.MaxCharacters)
            throw new DataKitException(
                DataErrorCode.ResourceLimitExceeded,
                "XML 字符数超限。",
                filePath: path
            );
        using var reader = Open(xml);
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.Element && reader.Depth >= options.MaxDepth)
                throw new DataKitException(
                    DataErrorCode.ResourceLimitExceeded,
                    "XML 元素层数超限。",
                    filePath: path
                );
            if (
                reader.NodeType == XmlNodeType.XmlDeclaration
                && encoding != null
                && reader.GetAttribute("encoding") is string name
            )
            {
                if (
                    encoding.CodePage == 1201
                    && name.Equals("utf-16", StringComparison.OrdinalIgnoreCase)
                )
                    continue;
                try
                {
                    if (
                        !name.Equals(encoding.WebName, StringComparison.OrdinalIgnoreCase)
                        && Encoding.GetEncoding(name).CodePage != encoding.CodePage
                    )
                        throw new DataKitException(
                            DataErrorCode.InvalidEncoding,
                            "XML 声明与输入编码冲突。",
                            filePath: path
                        );
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                {
                    throw new DataKitException(
                        DataErrorCode.InvalidEncoding,
                        "无法识别 XML 声明编码。",
                        ex,
                        path
                    );
                }
            }
        }
    }
    #endregion


    #region 对象与文档转换
    /// <summary>
    /// 校验通过后从原文本读取，保留文档空白、CDATA 和行号
    /// </summary>
    /// <typeparam name="T">目标模型或文档</typeparam>
    /// <param name="xml">完整 XML 文本</param>
    /// <param name="options">读取策略</param>
    /// <param name="path">可选来源路径</param>
    /// <param name="token">取消令牌</param>
    /// <param name="encoding">字节来源的实际编码</param>
    /// <returns>还原的值，可为 null</returns>
    internal static T? Deserialize<T>(
        string xml,
        XmlOptions options,
        string? path,
        CancellationToken token,
        Encoding? encoding = null
    )
    {
        if (xml == null)
            throw new ArgumentNullException(nameof(xml));
        token.ThrowIfCancellationRequested();
        Validate(options);
        try
        {
            Scan(xml, options, path, token, encoding);
            using var reader = Open(xml);
            const LoadOptions load = LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo;
            object? result =
                typeof(T) == typeof(XDocument) ? XDocument.Load(reader, load)
                : typeof(T) == typeof(XElement) ? XElement.Load(reader, load)
                : ReadModel<T>(reader, options, path);
            token.ThrowIfCancellationRequested();
            return (T?)result;
        }
        catch (XmlException ex)
        {
            throw new DataKitException(
                DataErrorCode.InvalidFormat,
                "XML 文档无效。",
                ex,
                path,
                new DataErrorLocation(
                    lineNumber: ex.LineNumber > 0 ? ex.LineNumber : null,
                    columnNumber: ex.LinePosition > 0 ? ex.LinePosition : null
                )
            );
        }
    }

    /// <summary>
    /// 记录模型根名及映射失败时的读取位置，转换器可能已越过出错值
    /// </summary>
    /// <typeparam name="T">目标模型</typeparam>
    /// <param name="reader">已通过文档扫描的输入</param>
    /// <param name="options">命名空间配置</param>
    /// <param name="path">可选来源路径</param>
    /// <returns>映射结果，可为 null</returns>
    private static object? ReadModel<T>(XmlReader reader, XmlOptions options, string? path)
    {
        reader.MoveToContent();
        var root = "/" + reader.Name;
        try
        {
            return new XmlSerializer(typeof(T), options.DefaultNamespace).Deserialize(reader);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            var code = ex.GetBaseException()
                is FormatException
                    or OverflowException
                    or InvalidCastException
                ? DataErrorCode.ConversionFailed
                : DataErrorCode.DeserializationFailed;
            var info = (IXmlLineInfo)reader;
            throw new DataKitException(
                code,
                "无法将 XML 映射到目标类型。",
                ex,
                path,
                new DataErrorLocation(
                    memberPath: root,
                    lineNumber: info.LineNumber > 0 ? info.LineNumber : null,
                    columnNumber: info.LinePosition > 0 ? info.LinePosition : null
                )
            );
        }
    }

    /// <summary>
    /// 使用相同写入器生成对象和文档，保存前复查输出
    /// </summary>
    /// <typeparam name="T">源模型或文档</typeparam>
    /// <param name="value">待写入的值</param>
    /// <param name="options">映射与输出策略</param>
    /// <param name="path">可选目标路径</param>
    /// <param name="token">取消令牌</param>
    /// <param name="encoding">已确定的目标编码，省略时从选项解析</param>
    /// <returns>带可选声明的完整文本</returns>
    internal static string Serialize<T>(
        T value,
        XmlOptions options,
        string? path,
        CancellationToken token,
        Encoding? encoding = null
    )
    {
        token.ThrowIfCancellationRequested();
        Validate(options);
        using var output = new XmlText(encoding ?? EncodingResolver.ResolveWrite(options.Encoding));
        try
        {
            using (
                var writer = XmlWriter.Create(
                    output,
                    new XmlWriterSettings
                    {
                        Indent = options.Indent,
                        OmitXmlDeclaration = options.OmitXmlDeclaration,
                        NewLineHandling = NewLineHandling.Entitize,
                    }
                )
            )
            {
                if (value is XDocument document)
                    document.Save(writer);
                else if (value is XElement element)
                    element.Save(writer);
                else
                    new XmlSerializer(typeof(T), options.DefaultNamespace).Serialize(
                        writer,
                        value,
                        options.Namespaces
                    );
            }
            token.ThrowIfCancellationRequested();
            var xml = output.ToString();
            Scan(xml, options, path, token, output.Encoding);
            return xml;
        }
        catch (Exception ex)
            when (ex
                    is XmlException
                        or InvalidOperationException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            throw new DataKitException(
                DataErrorCode.SerializationFailed,
                "无法生成有效的 XML 文档。",
                ex,
                path
            );
        }
    }
    #endregion


    #region 嵌套类型
    /// <summary>
    /// 让文本写入器按目标字节编码生成 XML 声明
    /// </summary>
    /// <param name="encoding">声明采用的编码</param>
    private sealed class XmlText(Encoding encoding) : StringWriter
    {
        #region Prop
        /// <inheritdoc />
        public override Encoding Encoding => encoding;
        #endregion
    }
    #endregion
}
