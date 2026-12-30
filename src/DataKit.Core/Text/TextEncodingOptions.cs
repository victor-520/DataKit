using System;
using System.Collections.Generic;
using System.Text;

namespace DataKit.Core.Text;

/// <summary>
/// 文本读写编码策略，不修改进程的代码页注册状态
/// </summary>
public sealed class TextEncodingOptions
{
    #region Prop
    /// <summary>
    /// UTF-8 无标记
    /// </summary>
    public static TextEncodingOptions Utf8 => new() { Encoding = new UTF8Encoding(false, true) };

    /// <summary>
    /// UTF-8 带标记
    /// </summary>
    public static TextEncodingOptions Utf8Bom =>
        new() { Encoding = new UTF8Encoding(true, true), EmitBom = true };

    /// <summary>
    /// UTF-16 小端带标记
    /// </summary>
    public static TextEncodingOptions Utf16Le =>
        new() { Encoding = new UnicodeEncoding(false, true, true), EmitBom = true };

    /// <summary>
    /// UTF-16 大端带标记
    /// </summary>
    public static TextEncodingOptions Utf16Be =>
        new() { Encoding = new UnicodeEncoding(true, true, true), EmitBom = true };

    /// <summary>
    /// Windows GB2312 兼容名，实际为 936，包含 GBK 扩展
    /// </summary>
    public static TextEncodingOptions Gb2312 => new() { Encoding = Legacy(936) };

    /// <summary>
    /// 简体中文代码页 936
    /// </summary>
    public static TextEncodingOptions Gbk => new() { Encoding = Legacy(936) };

    /// <summary>
    /// 简体中文代码页 54936
    /// </summary>
    public static TextEncodingOptions Gb18030 => new() { Encoding = Legacy(54936) };

    /// <summary>
    /// 显式编码，读取时须与 BOM 一致。为空时按 BOM 识别，无标记时使用严格 UTF-8
    /// </summary>
    public Encoding? Encoding { get; set; }

    /// <summary>
    /// 写入时是否输出 BOM，默认不输出，仅支持 UTF-8 与 UTF-16
    /// </summary>
    public bool EmitBom { get; set; }
    #endregion

    #region 编码探测
    /// <summary>
    /// 优先验证标记，否则只报告能严格解码完整输入的候选，多个或零个匹配时可指定回退
    /// </summary>
    /// <param name="bytes">完整文件字节，截断多字节字符会影响判断</param>
    /// <param name="candidates">无标记时按顺序验证的候选，按代码页去重</param>
    /// <param name="fallback">无法唯一选择时使用的编码，仍须通过严格验证</param>
    /// <returns>建议编码、是否有标记、匹配代码页和 UTF-16 字节特征提示。无标记时建议始终不确定</returns>
    public static (
        Encoding? Suggested,
        bool HasBom,
        IReadOnlyList<int> Matches,
        int? Utf16Hint
    ) Detect(byte[] bytes, IEnumerable<Encoding> candidates, Encoding? fallback = null)
    {
        if (candidates == null)
            throw new ArgumentNullException(nameof(candidates));
        var (bom, skip) = EncodingResolver.ResolveRead(bytes);
        if (skip > 0)
        {
            Validate(bytes, bom, skip);
            return (bom, true, new[] { bom.CodePage }, null);
        }
        var matches = new List<int>();
        Encoding? single = null;
        foreach (var candidate in candidates)
        {
            if (candidate == null)
                throw new ArgumentException("候选编码不能为空。", nameof(candidates));
            var strict = EncodingResolver.ResolveWrite(new() { Encoding = candidate });
            try
            {
                strict.GetCharCount(bytes);
            }
            catch (DecoderFallbackException)
            {
                continue;
            }
            if (!matches.Contains(strict.CodePage))
            {
                matches.Add(strict.CodePage);
                single = strict;
            }
        }
        var hint = Utf16Pattern(bytes, matches);
        if (matches.Count == 1)
            return (single, false, matches, hint);
        if (fallback == null)
            return (null, false, matches, hint);
        var selected = EncodingResolver.ResolveWrite(new() { Encoding = fallback });
        Validate(bytes, selected, 0);
        return (selected, false, matches, hint);
    }

    /// <summary>
    /// 仅提示候选中存在的 UTF-16 端序，至少四个 ASCII 码元同向补零且含分隔或行尾
    /// </summary>
    /// <param name="bytes">完整输入字节</param>
    /// <param name="matches">已通过严格解码的代码页</param>
    /// <returns>可能的端序代码页或空值</returns>
    private static int? Utf16Pattern(byte[] bytes, List<int> matches)
    {
        if (bytes.Length < 8 || bytes.Length % 2 != 0)
            return null;
        int little = 0,
            big = 0;
        bool separator = false;
        for (int i = 0; i < bytes.Length; i += 2)
        {
            int a = bytes[i],
                b = bytes[i + 1];
            if (a == 0 && b is > 0 and < 128)
                big++;
            else if (b == 0 && a is > 0 and < 128)
                little++;
            else
                continue;
            if ((a + b) is 9 or 10 or 13 or 44 or 59)
                separator = true;
        }
        if (separator && little >= 4 && big == 0 && matches.Contains(1200))
            return 1200;
        if (separator && big >= 4 && little == 0 && matches.Contains(1201))
            return 1201;
        return null;
    }

    /// <summary>
    /// 标记或显式回退确定后禁止容错解码
    /// </summary>
    /// <param name="bytes">完整输入字节</param>
    /// <param name="encoding">严格编码</param>
    /// <param name="skip">跳过的标记长度</param>
    private static void Validate(byte[] bytes, Encoding encoding, int skip)
    {
        try
        {
            encoding.GetCharCount(bytes, skip, bytes.Length - skip);
        }
        catch (DecoderFallbackException ex)
        {
            throw new DataKitException(DataErrorCode.InvalidEncoding, "输入包含无效字节。", ex);
        }
    }

    /// <summary>
    /// 直接查询运行时提供程序，不注册到进程
    /// </summary>
    /// <param name="code">传统中文代码页</param>
    /// <returns>启用异常回退的编码实例</returns>
    private static Encoding Legacy(int code)
    {
#if NETFRAMEWORK
        return Encoding.GetEncoding(
            code,
            EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback
        );
#else
        return CodePagesEncodingProvider.Instance.GetEncoding(
                code,
                EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback
            ) ?? throw new NotSupportedException("当前平台不支持指定代码页。");
#endif
    }
    #endregion
}
