using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.IO;
using DataKit.Core.Text;

namespace DataKit.Xml;

/// <summary>
/// 使用 Core 管理文件提交和外部流生命周期
/// </summary>
public sealed class XmlService : IXmlService
{
    #region Override IXmlService
    /// <inheritdoc />
    public T? Deserialize<T>(
        string xml,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => XmlCodec.Deserialize<T>(xml, options ?? new(), null, token);

    /// <inheritdoc />
    public string Serialize<T>(
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => XmlCodec.Serialize<T>(value, options ?? new(), null, token);

    /// <inheritdoc />
    public T? Read<T>(string path, XmlOptions? options = null, CancellationToken token = default) =>
        ReadAsync<T>(path, options, token).GetAwaiter().GetResult();

    /// <inheritdoc />
    public void Write<T>(
        string path,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => WriteAsync<T>(path, value, options, token).GetAwaiter().GetResult();

    /// <inheritdoc />
    public async Task<T?> ReadAsync<T>(
        string path,
        XmlOptions? options = null,
        CancellationToken token = default
    )
    {
        T? result = default;
        await DataFile
            .ReadAsync(
                path,
                async (source, ct) =>
                {
                    result = await ReadValue<T>(source, options ?? new(), path, ct)
                        .ConfigureAwait(false);
                },
                token
            )
            .ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public Task WriteAsync<T>(
        string path,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    )
    {
        options ??= new();
        XmlCodec.Validate(options);
        return DataFile.SaveAsync(
            path,
            (target, ct) => WriteValue(target, value, options, path, ct),
            options.Save,
            token
        );
    }

    /// <inheritdoc />
    public T? Read<T>(
        Stream stream,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => ReadAsync<T>(stream, options, token).GetAwaiter().GetResult();

    /// <inheritdoc />
    public void Write<T>(
        Stream stream,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) => WriteAsync<T>(stream, value, options, token).GetAwaiter().GetResult();

    /// <inheritdoc />
    public async Task<T?> ReadAsync<T>(
        Stream stream,
        XmlOptions? options = null,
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
                    result = await ReadValue<T>(source, options ?? new(), null, ct)
                        .ConfigureAwait(false);
                },
                token
            )
            .ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public Task WriteAsync<T>(
        Stream stream,
        T value,
        XmlOptions? options = null,
        CancellationToken token = default
    ) =>
        StreamGuard.UseAsync(
            stream,
            FileAccess.Write,
            (target, ct) => WriteValue(target, value, options ?? new(), null, ct),
            token
        );
    #endregion


    #region 字节转换
    /// <summary>
    /// 限制不可定位流的缓冲量，保留前缀供编码校验
    /// </summary>
    /// <typeparam name="T">目标模型或文档</typeparam>
    /// <param name="source">输入流</param>
    /// <param name="options">读取策略</param>
    /// <param name="path">可选来源路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>还原的值</returns>
    private static async Task<T?> ReadValue<T>(
        Stream source,
        XmlOptions options,
        string? path,
        CancellationToken token
    )
    {
        XmlCodec.Validate(options);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        long limit = 4L * options.MaxCharacters + 4;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = await source
                .ReadAsync(chunk, 0, (int)Math.Min(chunk.Length, limit - buffer.Length + 1), token)
                .ConfigureAwait(false);
            if (count == 0)
                break;
            if (buffer.Length + count > limit)
                throw new DataKitException(
                    DataErrorCode.ResourceLimitExceeded,
                    "XML 输入字节过多。",
                    filePath: path
                );
            buffer.Write(chunk, 0, count);
        }
        token.ThrowIfCancellationRequested();
        var bytes = buffer.ToArray();
        var policy = options.Encoding;
        if (policy?.Encoding == null && bytes.Length >= 4)
        {
            if (bytes[0] == '<' && bytes[1] == 0 && bytes[2] != 0 && bytes[3] == 0)
                policy = new TextEncodingOptions { Encoding = Encoding.Unicode };
            else if (bytes[0] == 0 && bytes[1] == '<' && bytes[2] == 0 && bytes[3] != 0)
                policy = new TextEncodingOptions { Encoding = Encoding.BigEndianUnicode };
        }
        var (encoding, skip) = EncodingResolver.ResolveRead(bytes, policy, path);
        try
        {
            var xml = encoding.GetString(bytes, skip, bytes.Length - skip);
            return XmlCodec.Deserialize<T>(xml, options, path, token, encoding);
        }
        catch (DecoderFallbackException ex)
        {
            throw new DataKitException(
                DataErrorCode.InvalidEncoding,
                "XML 包含无效字节。",
                ex,
                path
            );
        }
    }

    /// <summary>
    /// 严格编码全部正文后再写入标记和数据
    /// </summary>
    /// <typeparam name="T">源模型或文档</typeparam>
    /// <param name="target">输出流</param>
    /// <param name="value">源值</param>
    /// <param name="options">写入策略</param>
    /// <param name="path">可选目标路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>表示写入与刷新完成的任务</returns>
    private static async Task WriteValue<T>(
        Stream target,
        T value,
        XmlOptions options,
        string? path,
        CancellationToken token
    )
    {
        var encoding = EncodingResolver.ResolveWrite(options.Encoding);
        var xml = XmlCodec.Serialize(value, options, path, token, encoding);
        byte[] bytes;
        try
        {
            bytes = encoding.GetBytes(xml);
        }
        catch (EncoderFallbackException ex)
        {
            throw new DataKitException(
                DataErrorCode.InvalidEncoding,
                "目标编码无法表示 XML 内容。",
                ex,
                path
            );
        }
        var bom = encoding.GetPreamble();
        if (bom.Length > 0)
            await target.WriteAsync(bom, 0, bom.Length, token).ConfigureAwait(false);
        await target.WriteAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false);
        await target.FlushAsync(token).ConfigureAwait(false);
    }
    #endregion
}
