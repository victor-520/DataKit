using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.Text;

namespace DataKit.Csv;

/// <summary>
/// 在不可定位流上回放探测编码时读入的正文，底层流归调用者
/// </summary>
internal sealed class CsvBytes : Stream
{
    #region Field
    /// <summary>
    /// 可能包含部分多字节字符的探测缓冲区
    /// </summary>
    private readonly byte[] prefix;

    /// <summary>
    /// 调用者的输入流
    /// </summary>
    private readonly Stream source;

    /// <summary>
    /// 缓冲区内下一字节的位置
    /// </summary>
    private int offset;

#if NETFRAMEWORK
    /// <summary>
    /// 旧框架的 StreamReader 不在 EOF 刷新解码器，独立验证跨块及末尾字节
    /// </summary>
    private readonly Decoder validator;

    /// <summary>
    /// 每个输入流复用一个固定大小的验证缓冲区
    /// </summary>
    private readonly char[] scratch;
#endif
    #endregion

    #region Prop
    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }
    #endregion

    #region Ctor
    /// <summary>
    /// 从 BOM 之后开始回放
    /// </summary>
    /// <param name="source">原始输入</param>
    /// <param name="prefix">探测字节</param>
    /// <param name="skip">标记长度</param>
    /// <param name="encoding">已启用异常回退的正文编码</param>
    private CsvBytes(Stream source, byte[] prefix, int skip, Encoding encoding)
    {
        this.source = source;
        this.prefix = prefix;
        offset = skip;
#if NETFRAMEWORK
        validator = encoding.GetDecoder();
        scratch = new char[encoding.GetMaxCharCount(16384)];
#endif
    }
    #endregion

    #region Override Stream
    /// <inheritdoc />
#if NETFRAMEWORK
    public override int Read(byte[] buffer, int start, int count)
    {
        int n =
            offset < prefix.Length
                ? CopyPrefix(buffer, start, count)
                : source.Read(buffer, start, count);
        if (count > 0)
            validator.GetChars(buffer, start, n, scratch, 0, n == 0);
        return n;
    }

    /// <inheritdoc />
    public override async Task<int> ReadAsync(
        byte[] buffer,
        int start,
        int count,
        CancellationToken cancellationToken
    )
    {
        int n =
            offset < prefix.Length
                ? CopyPrefix(buffer, start, count)
                : await source
                    .ReadAsync(buffer, start, count, cancellationToken)
                    .ConfigureAwait(false);
        if (count > 0)
            validator.GetChars(buffer, start, n, scratch, 0, n == 0);
        return n;
    }
#else
    public override int Read(byte[] buffer, int start, int count) =>
        offset < prefix.Length
            ? CopyPrefix(buffer, start, count)
            : source.Read(buffer, start, count);

    /// <inheritdoc />
    public override Task<int> ReadAsync(
        byte[] buffer,
        int start,
        int count,
        CancellationToken cancellationToken
    ) =>
        offset < prefix.Length
            ? Task.FromResult(CopyPrefix(buffer, start, count))
            : source.ReadAsync(buffer, start, count, cancellationToken);
#endif

    /// <inheritdoc />
    public override void Flush() { }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();
    #endregion

    #region 编码探测
    /// <summary>
    /// 读取最多四字节并生成严格解码器
    /// </summary>
    /// <param name="source">可读流</param>
    /// <param name="options">编码配置</param>
    /// <param name="path">诊断路径</param>
    /// <param name="asyncIO">使用异步读取</param>
    /// <param name="token">取消令牌</param>
    /// <returns>保留底层流的读取器</returns>
    internal static async Task<StreamReader> Open(
        Stream source,
        TextEncodingOptions options,
        string? path,
        bool asyncIO,
        CancellationToken token
    )
    {
        if (!source.CanRead)
            throw new NotSupportedException("流不可读。");
        byte[] prefix = new byte[4];
        int size = 0;
        while (size < 4)
        {
            token.ThrowIfCancellationRequested();
            int n = asyncIO
                ? await source.ReadAsync(prefix, size, 4 - size, token).ConfigureAwait(false)
                : source.Read(prefix, size, 4 - size);
            if (n == 0)
                break;
            size += n;
        }
        Array.Resize(ref prefix, size);
        var (encoding, skip) = EncodingResolver.ResolveRead(prefix, options, path);
        return new StreamReader(
            new CsvBytes(source, prefix, skip, encoding),
            encoding,
            false,
            16384
        );
    }

    /// <summary>
    /// 先提供正文前缀，后续请求直接访问底层流
    /// </summary>
    /// <param name="buffer">接收区</param>
    /// <param name="start">接收偏移</param>
    /// <param name="count">最大字节数</param>
    /// <returns>回放字节数</returns>
    private int CopyPrefix(byte[] buffer, int start, int count)
    {
        int n = Math.Min(count, prefix.Length - offset);
        Array.Copy(prefix, offset, buffer, start, n);
        offset += n;
        return n;
    }
    #endregion
}
