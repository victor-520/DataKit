using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DataKit.Xml;

/// <summary>
/// 统一转换对象与 LINQ to XML 文档，文件系统异常和取消沿用框架行为
/// </summary>
public interface IXmlService
{
    #region 转换与读写
    /// <summary>
    /// 从完整 XML 字符串还原对象或文档，拒绝 DTD
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="xml">非空引用的 XML 文本</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <returns>还原的值，可为 null</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、编码、限额或对象映射错误</exception>
    T? Deserialize<T>(string xml, XmlOptions? options = null, CancellationToken token = default);

    /// <summary>
    /// 按指定编码生成声明，返回不带 BOM 的 XML 文本
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="value">源对象，可空模型可写入 null</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <returns>XML 文本</returns>
    /// <exception cref="DataKit.Core.DataKitException">编码、限额或序列化错误</exception>
    string Serialize<T>(T value, XmlOptions? options = null, CancellationToken token = default);

    /// <summary>
    /// 读取文件并释放句柄
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="path">文件路径，父目录须存在</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <returns>还原的值，可为 null</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、编码、限额或对象映射错误</exception>
    T? Read<T>(string path, XmlOptions? options = null, CancellationToken token = default);

    /// <summary>
    /// 写入文件，默认安全替换
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="path">文件路径，父目录须存在</param>
    /// <param name="value">源对象，可空模型可写入 null</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <exception cref="DataKit.Core.DataKitException">编码、限额或序列化错误</exception>
    void Write<T>(
        string path,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步读取文件并释放句柄
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="path">文件路径，父目录须存在</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <returns>还原的对象或文档，可为 null</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、编码、限额或对象映射错误</exception>
    Task<T?> ReadAsync<T>(
        string path,
        XmlOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步写入文件，默认安全替换
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="path">文件路径，父目录须存在</param>
    /// <param name="value">源对象，可空模型可写入 null</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <returns>表示操作完成的任务</returns>
    /// <exception cref="DataKit.Core.DataKitException">编码、限额或序列化错误</exception>
    Task WriteAsync<T>(
        string path,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 读取流的当前位置，保留流打开
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="stream">调用方持有的流</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <returns>还原的值，可为 null</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、编码、限额或对象映射错误</exception>
    T? Read<T>(Stream stream, XmlOptions? options = null, CancellationToken token = default);

    /// <summary>
    /// 从当前位置写入，保持流打开，不截断旧尾部
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="stream">调用方持有的流</param>
    /// <param name="value">源对象，可空模型可写入 null</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <exception cref="DataKit.Core.DataKitException">编码、限额或序列化错误</exception>
    void Write<T>(
        Stream stream,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步读取流的当前位置，保留流打开
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="stream">调用方持有的流</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <returns>还原的对象或文档，可为 null</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、编码、限额或对象映射错误</exception>
    Task<T?> ReadAsync<T>(
        Stream stream,
        XmlOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步从当前位置写入，保持流打开，不截断旧尾部
    /// </summary>
    /// <typeparam name="T">可信的 XmlSerializer 模型、XmlDocument、XmlNode、XmlElement、XDocument 或 XElement，XmlNode 读取根元素</typeparam>
    /// <param name="stream">调用方持有的流</param>
    /// <param name="value">源对象，可空模型可写入 null</param>
    /// <param name="options">为空时采用默认策略</param>
    /// <param name="token">在转换边界、扫描及 I/O 时检查的取消令牌</param>
    /// <returns>表示操作完成的任务</returns>
    /// <exception cref="DataKit.Core.DataKitException">编码、限额或序列化错误</exception>
    Task WriteAsync<T>(
        Stream stream,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    );
    #endregion
}
