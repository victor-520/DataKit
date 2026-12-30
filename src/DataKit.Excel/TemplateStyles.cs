using System;
using System.Linq;
using System.Xml.Linq;
using static DataKit.Excel.ExcelTemplate;

namespace DataKit.Excel;

/// <summary>
/// 在工作簿共享样式表末尾追加差异，保留原索引
/// </summary>
internal sealed class TemplateStyles
{
    #region Field
    /// <summary>
    /// 模板原有的样式资源
    /// </summary>
    private readonly XElement root;
    #endregion
    #region Ctor
    /// <summary>
    /// 绑定工作簿样式表
    /// </summary>
    /// <param name="root">样式表根节点</param>
    internal TemplateStyles(XElement root) => this.root = root;
    #endregion
    #region 格式组合
    /// <summary>
    /// 判断日期写入时是否需要补充显示格式
    /// </summary>
    /// <param name="cell">目标单元格</param>
    /// <returns>是否为常规格式</returns>
    internal bool IsGeneral(XElement cell) => ((int?)Base(cell).Attribute("numFmtId") ?? 0) == 0;

    /// <summary>
    /// 读取单元格直接引用的格式
    /// </summary>
    /// <param name="cell">目标单元格</param>
    /// <returns>原样式节点</returns>
    private XElement Base(XElement cell) =>
        root.Element(X + "cellXfs")!.Elements(X + "xf").ElementAt((int?)cell.Attribute("s") ?? 0);

    /// <summary>
    /// 仅为目标格绑定派生样式
    /// </summary>
    /// <param name="cell">目标单元格</param>
    /// <param name="style">局部覆盖设置</param>
    internal void Apply(XElement cell, ExcelCellStyle style)
    {
        var xf = new XElement(Base(cell));
        if (
            style.FontName != null
            || style.FontSize != null
            || style.Bold != null
            || style.FontColor != null
        )
        {
            var fonts = root.Element(X + "fonts")!;
            var font = new XElement(
                fonts.Elements(X + "font").ElementAt((int?)xf.Attribute("fontId") ?? 0)
            );
            if (style.FontName != null)
            {
                if (string.IsNullOrWhiteSpace(style.FontName) || style.FontName.Length > 31)
                    throw new ArgumentException("字体名称无效。");
                font.Elements(X + "scheme").Remove();
                FontValue(font, "name", style.FontName);
            }
            if (style.FontSize is double size)
            {
                if (!(size >= 1 && size <= 409))
                    throw new ArgumentOutOfRangeException(nameof(style.FontSize));
                FontValue(font, "sz", size);
            }
            if (style.Bold is bool bold)
                FontValue(font, "b", bold ? 1 : 0);
            if (style.FontColor != null)
            {
                font.Elements(X + "color").Remove();
                font.Add(Color("color", style.FontColor));
            }
            xf.SetAttributeValue("fontId", Index(fonts, font));
            xf.SetAttributeValue("applyFont", 1);
        }
        if (style.FillColor != null)
        {
            var fill = new XElement(
                X + "fill",
                new XElement(
                    X + "patternFill",
                    new XAttribute("patternType", "solid"),
                    Color("fgColor", style.FillColor)
                )
            );
            xf.SetAttributeValue("fillId", Index(root.Element(X + "fills")!, fill));
            xf.SetAttributeValue("applyFill", 1);
        }
        if (style.BorderColor != null)
        {
            var border = new XElement(
                root.Element(X + "borders")!
                    .Elements(X + "border")
                    .ElementAt((int?)xf.Attribute("borderId") ?? 0)
            );
            var sides = new[] { "left", "right", "top", "bottom" };
            foreach (var side in sides)
                border.Elements(X + side).Remove();
            var lines = sides.Select(s => new XElement(
                X + s,
                new XAttribute("style", "thin"),
                Color("color", style.BorderColor)
            ));
            var end = border.Element(X + "end") ?? border.Element(X + "start");
            if (end == null)
                border.AddFirst(lines);
            else
                end.AddAfterSelf(lines);
            xf.SetAttributeValue("borderId", Index(root.Element(X + "borders")!, border));
            xf.SetAttributeValue("applyBorder", 1);
        }
        if (
            style.HorizontalAlignment != null
            || style.VerticalAlignment != null
            || style.WrapText != null
        )
        {
            if (style.VerticalAlignment is not (null or "top" or "center" or "bottom"))
                throw new ArgumentException("垂直对齐方式无效。");
            if (style.HorizontalAlignment is not (null or "left" or "center" or "right"))
                throw new ArgumentException("水平对齐方式无效。");
            var alignment = xf.Element(X + "alignment");
            if (alignment == null)
            {
                alignment = new XElement(X + "alignment");
                xf.AddFirst(alignment);
            }
            if (style.HorizontalAlignment is string align)
                alignment.SetAttributeValue("horizontal", align);
            if (style.VerticalAlignment is string vertical)
                alignment.SetAttributeValue("vertical", vertical);
            if (style.WrapText is bool wrap)
                alignment.SetAttributeValue("wrapText", wrap);
            xf.SetAttributeValue("applyAlignment", 1);
        }
        if (style.NumberFormat is string format)
        {
            xf.SetAttributeValue("numFmtId", NumberFormat(format));
            xf.SetAttributeValue("applyNumberFormat", 1);
        }
        cell.SetAttributeValue("s", Index(root.Element(X + "cellXfs")!, xf));
    }
    #endregion
    #region 样式资源
    /// <summary>
    /// 替换单项字体属性
    /// </summary>
    /// <param name="font">字体副本</param>
    /// <param name="name">属性节点名</param>
    /// <param name="value">字体属性值</param>
    private static void FontValue(XElement font, string name, object value)
    {
        font.Elements(X + name).Remove();
        font.Add(new XElement(X + name, new XAttribute("val", value)));
    }

    /// <summary>
    /// 生成不透明色
    /// </summary>
    /// <param name="name">颜色节点名</param>
    /// <param name="rgb">六位颜色</param>
    /// <returns>颜色节点</returns>
    private static XElement Color(string name, string rgb)
    {
        if (rgb.Length != 6 || !rgb.All(Uri.IsHexDigit))
            throw new ArgumentException("颜色应为六位 RGB。", nameof(rgb));
        return new XElement(X + name, new XAttribute("rgb", "FF" + rgb.ToUpperInvariant()));
    }

    /// <summary>
    /// 复用完全相同的资源并保持原表索引
    /// </summary>
    /// <param name="list">资源集合</param>
    /// <param name="item">待加入的资源</param>
    /// <returns>从零开始的资源索引</returns>
    private static int Index(XElement list, XElement item)
    {
        int i = 0;
        foreach (var existing in list.Elements(item.Name))
        {
            if (XNode.DeepEquals(existing, item))
                return i;
            i++;
        }
        ExcelCodec.CheckLimit(i + 1, 64000);
        list.Add(item);
        list.SetAttributeValue("count", i + 1);
        return i;
    }

    /// <summary>
    /// 复用格式码或分配未占用的自定义编号
    /// </summary>
    /// <param name="format">Excel 格式码</param>
    /// <returns>数字格式编号</returns>
    private int NumberFormat(string format)
    {
        if (string.IsNullOrWhiteSpace(format) || format.Length > 255)
            throw new ArgumentException("数字格式无效。", nameof(format));
        var list = root.Element(X + "numFmts");
        if (list == null)
        {
            list = new XElement(X + "numFmts");
            root.AddFirst(list);
        }
        var items = list.Elements(X + "numFmt");
        var match = items.FirstOrDefault(e => (string?)e.Attribute("formatCode") == format);
        if (match != null)
            return (int)match.Attribute("numFmtId")!;
        var id = items.Select(e => (int)e.Attribute("numFmtId")!).DefaultIfEmpty(163).Max();
        id = Math.Max(163, id) + 1;
        ExcelCodec.CheckLimit(id, 65535);
        Index(
            list,
            new XElement(
                X + "numFmt",
                new XAttribute("numFmtId", id),
                new XAttribute("formatCode", format)
            )
        );
        return id;
    }
    #endregion
}
