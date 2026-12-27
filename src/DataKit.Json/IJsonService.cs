using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;

namespace DataKit.Json;

/// <summary>
/// 只处理内存文本的 JSON 转换契约
/// </summary>
public interface IJsonSerializer
{
    #region 文本转换
    /// <summary>
    /// 从单个 JSON 值还原对象
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="json">完整 JSON，空白输入无效</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>目标值，JSON null 仅适用于可空目标</returns>
    /// <exception cref="DataKitException">无效输入、类型未授权或转换失败</exception>
    T? Deserialize<T>(string json, JsonOptions? options = null, CancellationToken token = default);

    /// <summary>
    /// 生成 JSON 字符串
    /// </summary>
    /// <typeparam name="T">源类型</typeparam>
    /// <param name="value">源对象，允许 null</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>完整 JSON 文本</returns>
    /// <exception cref="DataKitException">序列化或编码失败</exception>
    string Serialize<T>(T value, JsonOptions? options = null, CancellationToken token = default);
    #endregion
}

/// <summary>
/// 兼具字符串转换、文件和流读写能力的服务
/// </summary>
public interface IJsonService : IJsonSerializer
{
    #region 文件与流读写
    /// <summary>
    /// 读取文件
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="path">文件路径，不创建目录</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>目标值，JSON null 仅适用于可空目标</returns>
    /// <exception cref="DataKitException">无效输入、类型未授权或转换失败</exception>
    T? Read<T>(string path, JsonOptions? options = null, CancellationToken token = default);

    /// <summary>
    /// 异步读取文件
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="path">文件路径，不创建目录</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>目标值，JSON null 仅适用于可空目标</returns>
    /// <exception cref="DataKitException">无效输入、类型未授权或转换失败</exception>
    Task<T?> ReadAsync<T>(
        string path,
        JsonOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 写入文件
    /// </summary>
    /// <typeparam name="T">源类型</typeparam>
    /// <param name="path">文件路径，不创建目录</param>
    /// <param name="value">源对象，允许 null</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <exception cref="DataKitException">序列化或编码失败</exception>
    void Write<T>(
        string path,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步写入文件
    /// </summary>
    /// <typeparam name="T">源类型</typeparam>
    /// <param name="path">文件路径，不创建目录</param>
    /// <param name="value">源对象，允许 null</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>表示写入完成的任务</returns>
    /// <exception cref="DataKitException">序列化或编码失败</exception>
    Task WriteAsync<T>(
        string path,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 读取流，保持打开
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="stream">从当前位置访问，不回退或截断</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>目标值，JSON null 仅适用于可空目标</returns>
    /// <exception cref="DataKitException">无效输入、类型未授权或转换失败</exception>
    T? Read<T>(Stream stream, JsonOptions? options = null, CancellationToken token = default);

    /// <summary>
    /// 异步读取流，保持打开
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="stream">从当前位置访问，不回退或截断</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>目标值，JSON null 仅适用于可空目标</returns>
    /// <exception cref="DataKitException">无效输入、类型未授权或转换失败</exception>
    Task<T?> ReadAsync<T>(
        Stream stream,
        JsonOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 写入流，保持打开
    /// </summary>
    /// <typeparam name="T">源类型</typeparam>
    /// <param name="stream">从当前位置访问，不回退或截断</param>
    /// <param name="value">源对象，允许 null</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <exception cref="DataKitException">序列化或编码失败</exception>
    void Write<T>(
        Stream stream,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步写入流，保持打开
    /// </summary>
    /// <typeparam name="T">源类型</typeparam>
    /// <param name="stream">从当前位置访问，不回退或截断</param>
    /// <param name="value">源对象，允许 null</param>
    /// <param name="options">为空时使用默认策略</param>
    /// <param name="token">取消令牌</param>
    /// <returns>表示写入完成的任务</returns>
    /// <exception cref="DataKitException">序列化或编码失败</exception>
    Task WriteAsync<T>(
        Stream stream,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    );
    #endregion
}
