namespace DataKit.Excel;

/// <summary>
/// 新增验证规则的空值和消息设置，未指定消息时沿用 Excel 默认行为
/// </summary>
public sealed class ExcelValidationOptions
{
    #region Prop
    /// <summary>
    /// 是否忽略空值
    /// </summary>
    public bool AllowBlank { get; set; }

    /// <summary>
    /// 选中单元格时的输入提示，最多 255 个字符
    /// </summary>
    public string? Prompt { get; set; }

    /// <summary>
    /// 无效输入的停止提示，最多 225 个字符
    /// </summary>
    public string? Error { get; set; }
    #endregion
}
