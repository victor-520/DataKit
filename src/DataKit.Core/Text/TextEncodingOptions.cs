using System.Text;

namespace DataKit.Core.Text;

/// <summary>
/// 文本读写编码策略，不修改进程的代码页注册状态
/// </summary>
public sealed class TextEncodingOptions
{
    #region Prop
    /// <summary>
    /// 显式编码，读取时须与 BOM 一致。为空时按 BOM 识别，无标记时使用严格 UTF-8
    /// </summary>
    public Encoding? Encoding { get; set; }

    /// <summary>
    /// 写入时是否输出 BOM，默认不输出，仅支持 UTF-8 与 UTF-16
    /// </summary>
    public bool EmitBom { get; set; }
    #endregion
}
