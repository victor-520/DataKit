using System;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using static DataKit.Excel.ExcelTemplate;

namespace DataKit.Excel;

/// <remarks>布局和显示设置随模板另存，不改变单元格的原始值</remarks>
public sealed partial class ExcelTemplateSheet
{
    #region Field
    /// <summary>
    /// 确保新增节点位于工作表架构要求的位置
    /// </summary>
    private static readonly string[] order =
        "sheetPr dimension sheetViews sheetFormatPr cols sheetData sheetCalcPr sheetProtection protectedRanges scenarios autoFilter sortState dataConsolidate customSheetViews mergeCells phoneticPr conditionalFormatting dataValidations hyperlinks printOptions pageMargins pageSetup headerFooter rowBreaks colBreaks customProperties cellWatches ignoredErrors smartTags drawing legacyDrawing legacyDrawingHF picture oleObjects controls webPublishItems tableParts extLst".Split(
            ' '
        );
    #endregion
    #region 行列与显示
    /// <summary>
    /// 设置行高，保留隐藏等其他属性
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="points">磅数，大于零且不超过 409</param>
    public void SetRowHeight(int row, double points)
    {
        if (!(points > 0 && points <= 409))
            throw new ArgumentOutOfRangeException(nameof(points));
        var line = Row(row);
        line.SetAttributeValue("ht", points);
        line.SetAttributeValue("customHeight", 1);
    }

    /// <summary>
    /// 只修改指定列，拆分原有列段并保留其余属性
    /// </summary>
    /// <param name="column">列号</param>
    /// <param name="width">字符宽度，大于零且不超过 255</param>
    public void SetColumnWidth(int column, double width)
    {
        ExcelWorksheet.Validate(1, column);
        if (!(width > 0 && width <= 255))
            throw new ArgumentOutOfRangeException(nameof(width));
        var cols = Section("cols");
        var old = cols.Elements(X + "col").FirstOrDefault(e => (int)e.Attribute("max")! >= column);
        var item = new XElement(X + "col");
        if (old != null && (int)old.Attribute("min")! <= column)
        {
            item = new XElement(old);
            if ((int)old.Attribute("min")! < column)
            {
                var left = new XElement(old);
                left.SetAttributeValue("max", column - 1);
                old.AddBeforeSelf(left);
            }
            if ((int)old.Attribute("max")! > column)
            {
                var right = new XElement(old);
                right.SetAttributeValue("min", column + 1);
                old.AddAfterSelf(right);
            }
            old.ReplaceWith(item);
        }
        else if (old == null)
            cols.Add(item);
        else
            old.AddBeforeSelf(item);
        item.SetAttributeValue("min", column);
        item.SetAttributeValue("max", column);
        item.SetAttributeValue("width", width);
        item.SetAttributeValue("bestFit", null);
        item.SetAttributeValue("customWidth", 1);
    }

    /// <summary>
    /// 按原值估算列宽，非 ASCII 字符计双宽，预留两字符
    /// </summary>
    /// <param name="column">列号</param>
    /// <param name="maximum">最大宽度，默认 60</param>
    /// <returns>写入的估算宽度</returns>
    public double AutoFitColumn(int column, double maximum = 60)
    {
        ExcelWorksheet.Validate(1, column);
        if (!(maximum > 0 && maximum <= 255))
            throw new ArgumentOutOfRangeException(nameof(maximum));
        var width = 2;
        foreach (var point in cells.Keys.Where(k => k.Column == column))
        {
            var value = Values.GetValue(point.Row, column);
            var text =
                value is DateTime
                    ? "yyyy-MM-dd HH:mm:ss.fff"
                    : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            foreach (var line in text.Split('\n'))
                width = Math.Max(width, line.Sum(c => c > 127 ? 2 : 1) + 2);
        }
        var result = Math.Min(width, maximum);
        SetColumnWidth(column, result);
        return result;
    }

    /// <summary>
    /// 按大写 A1 矩形设置局部样式，相同基础索引只组合一次
    /// </summary>
    /// <param name="reference">包含首尾的 A1 区域</param>
    /// <param name="style">保留未指定属性的局部样式</param>
    public void SetStyle(string reference, ExcelCellStyle style)
    {
        var r = Range(reference);
        ExcelCodec.CheckLimit(
            (long)(r.Bottom - r.Top + 1) * (r.Right - r.Left + 1),
            ExcelCodec.MaxCells
        );
        var indices = new System.Collections.Generic.Dictionary<int, int>();
        for (int i = r.Top; i <= r.Bottom; i++)
        for (int j = r.Left; j <= r.Right; j++)
        {
            int id = cells.TryGetValue((i, j), out var cell) ? (int?)cell.Attribute("s") ?? 0 : 0;
            if (indices.TryGetValue(id, out var mapped))
                Cell(i, j).SetAttributeValue("s", mapped);
            else
            {
                SetStyle(i, j, style);
                indices.Add(id, (int)Cell(i, j).Attribute("s")!);
            }
        }
    }

    /// <summary>
    /// 复制原格式并覆盖指定属性，不修改共享样式
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <param name="style">需要应用的样式</param>
    public void SetStyle(int row, int column, ExcelCellStyle style)
    {
        if (style == null)
            throw new ArgumentNullException(nameof(style));
        if (style.NumberFormat != null)
            XmlConvert.VerifyXmlChars(style.NumberFormat);
        if (style.FontName != null)
            XmlConvert.VerifyXmlChars(style.FontName);
        var cell = Cell(row, column);
        owner.Styles.Apply(cell, style);
    }
    #endregion
    #region 窗格与筛选
    /// <summary>
    /// 设置首个视图冻结的顶部行和左侧列，同时为零时解除冻结
    /// </summary>
    /// <param name="rows">顶部行数</param>
    /// <param name="columns">左侧列数</param>
    public void FreezePanes(int rows, int columns)
    {
        if (rows < 0 || rows >= 1048576 || columns < 0 || columns >= 16384)
            throw new ArgumentOutOfRangeException();
        var views = Section("sheetViews");
        var view = views.Element(X + "sheetView");
        if (view == null)
        {
            view = new XElement(X + "sheetView", new XAttribute("workbookViewId", 0));
            views.Add(view);
        }
        view.Elements(X + "pane").Remove();
        view.Elements(X + "selection").Remove();
        if (rows == 0 && columns == 0)
            return;
        var pane = new XElement(
            X + "pane",
            new XAttribute("topLeftCell", Address(rows + 1, columns + 1)),
            new XAttribute("state", "frozen"),
            new XAttribute(
                "activePane",
                rows == 0 ? "topRight"
                    : columns == 0 ? "bottomLeft"
                    : "bottomRight"
            )
        );
        if (rows > 0)
            pane.SetAttributeValue("ySplit", rows);
        if (columns > 0)
            pane.SetAttributeValue("xSplit", columns);
        view.AddFirst(pane);
    }

    /// <summary>
    /// 为指定表头和数据区域启用筛选按钮，不覆盖已有筛选条件
    /// </summary>
    /// <param name="reference">矩形区域</param>
    public void SetAutoFilter(string reference)
    {
        Range(reference);
        var filter = Section("autoFilter");
        if (filter.Attribute("ref") is XAttribute current && current.Value != reference)
            throw new InvalidOperationException("已有不同的筛选区域。");
        filter.SetAttributeValue("ref", reference);
    }
    #endregion
    #region 工作表结构
    /// <summary>
    /// 按规范顺序补齐工作表节
    /// </summary>
    /// <param name="name">节点名称</param>
    /// <returns>已有或新增节点</returns>
    private XElement Section(string name)
    {
        if (root.Element(X + name) is XElement found)
            return found;
        var section = new XElement(X + name);
        var rank = Array.IndexOf(order, name);
        var next = root.Elements()
            .FirstOrDefault(e => Array.IndexOf(order, e.Name.LocalName) > rank);
        if (next == null)
            root.Add(section);
        else
            next.AddBeforeSelf(section);
        return section;
    }
    #endregion
}
