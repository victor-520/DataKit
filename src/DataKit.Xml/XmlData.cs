using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DataKit.Xml;

/// <summary>
/// 通过无状态共享服务读写 XML
/// </summary>
public static class XmlData
{
    #region Field
    /// <summary>
    /// 选项按调用传入，避免共享可变配置
    /// </summary>
    private static readonly XmlService Service = new();
    #endregion


    #region 转换与读写
    /// <inheritdoc cref="IXmlService.Deserialize{T}(string,XmlOptions,CancellationToken)" />
    public static T? Deserialize<T>(
        string xml,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.Deserialize<T>(xml, options, token);

    /// <inheritdoc cref="IXmlService.Serialize{T}(T,XmlOptions,CancellationToken)" />
    public static string Serialize<T>(
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.Serialize<T>(value, options, token);

    /// <inheritdoc cref="IXmlService.Read{T}(string,XmlOptions,CancellationToken)" />
    public static T? Read<T>(
        string path,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.Read<T>(path, options, token);

    /// <inheritdoc cref="IXmlService.Write{T}(string,T,XmlOptions,CancellationToken)" />
    public static void Write<T>(
        string path,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.Write<T>(path, value, options, token);

    /// <inheritdoc cref="IXmlService.ReadAsync{T}(string,XmlOptions,CancellationToken)" />
    public static Task<T?> ReadAsync<T>(
        string path,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.ReadAsync<T>(path, options, token);

    /// <inheritdoc cref="IXmlService.WriteAsync{T}(string,T,XmlOptions,CancellationToken)" />
    public static Task WriteAsync<T>(
        string path,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.WriteAsync<T>(path, value, options, token);

    /// <inheritdoc cref="IXmlService.Read{T}(Stream,XmlOptions,CancellationToken)" />
    public static T? Read<T>(
        Stream stream,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.Read<T>(stream, options, token);

    /// <inheritdoc cref="IXmlService.Write{T}(Stream,T,XmlOptions,CancellationToken)" />
    public static void Write<T>(
        Stream stream,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.Write<T>(stream, value, options, token);

    /// <inheritdoc cref="IXmlService.ReadAsync{T}(Stream,XmlOptions,CancellationToken)" />
    public static Task<T?> ReadAsync<T>(
        Stream stream,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.ReadAsync<T>(stream, options, token);

    /// <inheritdoc cref="IXmlService.WriteAsync{T}(Stream,T,XmlOptions,CancellationToken)" />
    public static Task WriteAsync<T>(
        Stream stream,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => Service.WriteAsync<T>(stream, value, options, token);
    #endregion
}
