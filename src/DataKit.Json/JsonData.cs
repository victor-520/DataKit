using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DataKit.Json;

/// <summary>
/// 使用默认无状态服务进行 JSON 转换和读写
/// </summary>
public static class JsonData
{
    #region Field
    /// <summary>
    /// 共享服务不保存单次操作的选项
    /// </summary>
    private static readonly JsonService Service = new();
    #endregion


    #region 转换与读写
    /// <inheritdoc cref="IJsonSerializer.Deserialize{T}(string,JsonOptions,CancellationToken)" />
    public static T? Deserialize<T>(
        string json,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.Deserialize<T>(json, options, token);

    /// <inheritdoc cref="IJsonSerializer.Serialize{T}(T,JsonOptions,CancellationToken)" />
    public static string Serialize<T>(
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.Serialize<T>(value, options, token);

    /// <inheritdoc cref="IJsonService.Read{T}(string,JsonOptions,CancellationToken)" />
    public static T? Read<T>(
        string path,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.Read<T>(path, options, token);

    /// <inheritdoc cref="IJsonService.ReadAsync{T}(string,JsonOptions,CancellationToken)" />
    public static Task<T?> ReadAsync<T>(
        string path,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.ReadAsync<T>(path, options, token);

    /// <inheritdoc cref="IJsonService.Write{T}(string,T,JsonOptions,CancellationToken)" />
    public static void Write<T>(
        string path,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.Write<T>(path, value, options, token);

    /// <inheritdoc cref="IJsonService.WriteAsync{T}(string,T,JsonOptions,CancellationToken)" />
    public static Task WriteAsync<T>(
        string path,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.WriteAsync<T>(path, value, options, token);

    /// <inheritdoc cref="IJsonService.Read{T}(Stream,JsonOptions,CancellationToken)" />
    public static T? Read<T>(
        Stream stream,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.Read<T>(stream, options, token);

    /// <inheritdoc cref="IJsonService.ReadAsync{T}(Stream,JsonOptions,CancellationToken)" />
    public static Task<T?> ReadAsync<T>(
        Stream stream,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.ReadAsync<T>(stream, options, token);

    /// <inheritdoc cref="IJsonService.Write{T}(Stream,T,JsonOptions,CancellationToken)" />
    public static void Write<T>(
        Stream stream,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.Write<T>(stream, value, options, token);

    /// <inheritdoc cref="IJsonService.WriteAsync{T}(Stream,T,JsonOptions,CancellationToken)" />
    public static Task WriteAsync<T>(
        Stream stream,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => Service.WriteAsync<T>(stream, value, options, token);
    #endregion
}
