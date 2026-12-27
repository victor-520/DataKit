using System;
using System.Text;

namespace DataKit.Core.Text;

/// <summary>
/// 在字节边界确定严格编码，避免静默替换无效字符
/// </summary>
internal static class EncodingResolver
{
    #region 编码解析
    /// <summary>
    /// 检查文件前缀，非定位流由读取方保留并重放未消耗字节
    /// </summary>
    /// <param name="prefix">前四个字节，短文件传入全部实际字节</param>
    /// <param name="options">为空时自动识别 BOM</param>
    /// <param name="filePath">可选来源路径</param>
    /// <returns>严格解码器及应跳过的 BOM 字节数</returns>
    /// <exception cref="DataKitException">标记不受支持或与显式编码冲突</exception>
    internal static (Encoding Encoding, int Skip) ResolveRead(
        byte[] prefix,
        TextEncodingOptions? options = null,
        string? filePath = null
    )
    {
        if (prefix == null)
            throw new ArgumentNullException(nameof(prefix));
        var code = 0;
        var skip = 0;
        if (
            prefix.Length >= 4
            && (
                prefix[0] == 0xff && prefix[1] == 0xfe && prefix[2] == 0 && prefix[3] == 0
                || prefix[0] == 0 && prefix[1] == 0 && prefix[2] == 0xfe && prefix[3] == 0xff
            )
        )
            throw new DataKitException(
                DataErrorCode.InvalidEncoding,
                "不支持 UTF-32 标记。",
                filePath: filePath
            );
        if (prefix.Length >= 3 && prefix[0] == 0xef && prefix[1] == 0xbb && prefix[2] == 0xbf)
            (code, skip) = (65001, 3);
        else if (prefix.Length >= 2 && prefix[0] == 0xff && prefix[1] == 0xfe)
            (code, skip) = (1200, 2);
        else if (prefix.Length >= 2 && prefix[0] == 0xfe && prefix[1] == 0xff)
            (code, skip) = (1201, 2);
        var specified = options?.Encoding;
        if (code != 0 && specified != null && code != specified.CodePage)
            throw new DataKitException(
                DataErrorCode.InvalidEncoding,
                "指定编码与文件标记冲突。",
                filePath: filePath
            );
        return (
            Strict(specified ?? (code == 0 ? Encoding.UTF8 : Encoding.GetEncoding(code)), false),
            skip
        );
    }

    /// <summary>
    /// 解码完整字节数组并保留无效字节的异常信息
    /// </summary>
    /// <param name="bytes">含可选标记的字节数据</param>
    /// <param name="options">可选编码策略</param>
    /// <param name="filePath">可选来源路径</param>
    /// <returns>去除起始标记的文本</returns>
    internal static string Decode(
        byte[] bytes,
        TextEncodingOptions? options = null,
        string? filePath = null
    )
    {
        if (bytes == null)
            throw new ArgumentNullException(nameof(bytes));
        var (encoding, skip) = ResolveRead(bytes, options, filePath);
        try
        {
            return encoding.GetString(bytes, skip, bytes.Length - skip);
        }
        catch (DecoderFallbackException ex)
        {
            throw new DataKitException(
                DataErrorCode.InvalidEncoding,
                "输入包含无效字节。",
                ex,
                filePath
            );
        }
    }

    /// <summary>
    /// 创建符合输出标记策略的严格编码器
    /// </summary>
    /// <param name="options">为空时使用无 BOM 的 UTF-8</param>
    /// <returns>可供文本写入器使用的编码</returns>
    internal static Encoding ResolveWrite(TextEncodingOptions? options = null) =>
        Strict(options?.Encoding ?? Encoding.UTF8, options?.EmitBom ?? false);

    /// <summary>
    /// 按字节序构造 Unicode 编码或复制宿主提供的历史编码
    /// </summary>
    /// <param name="encoding">来源编码</param>
    /// <param name="bom">是否输出标记</param>
    /// <returns>遇到非法输入即抛出异常的编码</returns>
    private static Encoding Strict(Encoding encoding, bool bom)
    {
        switch (encoding.CodePage)
        {
            case 65001:
                return new UTF8Encoding(bom, true);
            case 1200:
                return new UnicodeEncoding(false, bom, true);
            case 1201:
                return new UnicodeEncoding(true, bom, true);
        }
        if (bom || encoding.GetPreamble().Length != 0 || encoding.CodePage is 12000 or 12001)
            throw new DataKitException(DataErrorCode.InvalidEncoding, "不支持此编码与标记组合。");
        var copy = (Encoding)encoding.Clone();
        copy.DecoderFallback = DecoderFallback.ExceptionFallback;
        copy.EncoderFallback = EncoderFallback.ExceptionFallback;
        return copy;
    }
    #endregion
}
