using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.IO;
using DataKit.Core.Text;

namespace DataKit.Json;

/// <summary>
/// 通过 Core 管理流访问、编码和文件提交
/// </summary>
public sealed class JsonService : IJsonService
{
    #region Override IJsonSerializer
    /// <inheritdoc />
    public T? Deserialize<T>(
        string json,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => JsonCodec.Decode<T>(json, options, null, token);

    /// <inheritdoc />
    public string Serialize<T>(
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => JsonCodec.Encode(value, options, null, token);
    #endregion


    #region Override IJsonService
    /// <inheritdoc />
    public T? Read<T>(
        string path,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => ReadAsync<T>(path, options, token).GetAwaiter().GetResult();

    /// <inheritdoc />
    public async Task<T?> ReadAsync<T>(
        string path,
        JsonOptions? options = null,
        CancellationToken token = default
    )
    {
        T? result = default;
        await DataFile
            .ReadAsync(
                path,
                async (source, ct) =>
                {
                    result = await ReadValue<T>(source, options, path, ct).ConfigureAwait(false);
                },
                token
            )
            .ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public void Write<T>(
        string path,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => WriteAsync<T>(path, value, options, token).GetAwaiter().GetResult();

    /// <inheritdoc />
    public Task WriteAsync<T>(
        string path,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    )
    {
        // 直接覆盖会在序列化前截断文件，先拒绝无效限额。
        if (options?.MaxDepth <= 0)
            throw new ArgumentOutOfRangeException(nameof(options.MaxDepth));
        return DataFile.SaveAsync(
            path,
            (target, ct) => WriteValue(target, value, options, path, ct),
            options?.Save,
            token
        );
    }

    /// <inheritdoc />
    public T? Read<T>(
        Stream stream,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => ReadAsync<T>(stream, options, token).GetAwaiter().GetResult();

    /// <inheritdoc />
    public async Task<T?> ReadAsync<T>(
        Stream stream,
        JsonOptions? options = null,
        CancellationToken token = default
    )
    {
        T? result = default;
        await StreamGuard
            .UseAsync(
                stream,
                FileAccess.Read,
                async (source, ct) =>
                {
                    result = await ReadValue<T>(source, options, null, ct).ConfigureAwait(false);
                },
                token
            )
            .ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public void Write<T>(
        Stream stream,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) => WriteAsync<T>(stream, value, options, token).GetAwaiter().GetResult();

    /// <inheritdoc />
    public Task WriteAsync<T>(
        Stream stream,
        T value,
        JsonOptions? options = null,
        CancellationToken token = default
    ) =>
        StreamGuard.UseAsync(
            stream,
            FileAccess.Write,
            (target, ct) => WriteValue(target, value, options, null, ct),
            token
        );
    #endregion


    #region 字节转换
    /// <summary>
    /// 缓冲剩余内容后按文件标记解码，支持不可定位流
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="source">输入流</param>
    /// <param name="options">读取策略</param>
    /// <param name="path">可选来源路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>转换后的值</returns>
    private static async Task<T?> ReadValue<T>(
        Stream source,
        JsonOptions? options,
        string? path,
        CancellationToken token
    )
    {
        using var buffer = new MemoryStream();
        if (options?.MaxCharacters is int max)
        {
            if (max <= 0)
                throw new ArgumentOutOfRangeException(nameof(options.MaxCharacters));
            long limit = 4L * max + 4;
            var chunk = new byte[16384];
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var count = await source
                    .ReadAsync(
                        chunk,
                        0,
                        (int)Math.Min(chunk.Length, limit - buffer.Length + 1),
                        token
                    )
                    .ConfigureAwait(false);
                if (count == 0)
                    break;
                if (buffer.Length + count > limit)
                    throw new DataKitException(
                        DataErrorCode.ResourceLimitExceeded,
                        "JSON 输入字节过多。",
                        filePath: path
                    );
                buffer.Write(chunk, 0, count);
            }
        }
        else
            await source.CopyToAsync(buffer, 81920, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return JsonCodec.Decode<T>(
            EncodingResolver.Decode(buffer.ToArray(), options?.Encoding, path),
            options,
            path,
            token
        );
    }

    /// <summary>
    /// 编码成功后再写标记和正文
    /// </summary>
    /// <typeparam name="T">源类型</typeparam>
    /// <param name="target">输出流</param>
    /// <param name="value">源值</param>
    /// <param name="options">保存策略</param>
    /// <param name="path">可选目标路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>表示写入与刷新完成的任务</returns>
    private static async Task WriteValue<T>(
        Stream target,
        T value,
        JsonOptions? options,
        string? path,
        CancellationToken token
    )
    {
        var json = JsonCodec.Encode(value, options, path, token);
        var encoding = EncodingResolver.ResolveWrite(options?.Encoding);
        byte[] bytes;
        try
        {
            bytes = encoding.GetBytes(json);
        }
        catch (EncoderFallbackException ex)
        {
            throw new DataKitException(DataErrorCode.InvalidEncoding, "无法编码 JSON。", ex, path);
        }
        var bom = encoding.GetPreamble();
        if (bom.Length > 0)
            await target.WriteAsync(bom, 0, bom.Length, token).ConfigureAwait(false);
        await target.WriteAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false);
        await target.FlushAsync(token).ConfigureAwait(false);
    }
    #endregion
}
