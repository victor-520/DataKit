namespace DataKit.Excel;

/// <summary>
/// 模板单元格的局部样式，未指定的属性沿用原格式
/// </summary>
public sealed class ExcelCellStyle
{
    #region Prop
    /// <summary>
    /// 字体名称
    /// </summary>
    public string? FontName { get; set; }

    /// <summary>
    /// 字号，单位为磅
    /// </summary>
    public double? FontSize { get; set; }

    /// <summary>
    /// 是否加粗
    /// </summary>
    public bool? Bold { get; set; }

    /// <summary>
    /// 六位 RGB 字体颜色，不含井号
    /// </summary>
    public string? FontColor { get; set; }

    /// <summary>
    /// 六位 RGB 纯色背景
    /// </summary>
    public string? FillColor { get; set; }

    /// <summary>
    /// 四边细实线的六位 RGB 颜色
    /// </summary>
    public string? BorderColor { get; set; }

    /// <summary>
    /// 水平对齐方式，支持 left、center、right
    /// </summary>
    public string? HorizontalAlignment { get; set; }

    /// <summary>
    /// 垂直对齐方式，支持 top、center、bottom
    /// </summary>
    public string? VerticalAlignment { get; set; }

    /// <summary>
    /// 是否自动换行，null 保留原设置
    /// </summary>
    public bool? WrapText { get; set; }

    /// <summary>
    /// Excel 日期或数值显示格式，不转换文本
    /// </summary>
    public string? NumberFormat { get; set; }
    #endregion
}
