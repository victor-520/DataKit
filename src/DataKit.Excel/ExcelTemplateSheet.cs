using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static DataKit.Excel.ExcelTemplate;

namespace DataKit.Excel;

/// <summary>
/// 模板中的普通工作表，坐标从 1 开始，区域使用 A1:B2 形式
/// </summary>
public sealed partial class ExcelTemplateSheet
{
    #region Field
    /// <summary>
    /// 所属工作簿的日期和样式上下文
    /// </summary>
    private readonly ExcelTemplate owner;

    /// <summary>
    /// 工作表 XML 根节点
    /// </summary>
    private readonly XElement root;

    /// <summary>
    /// 按行号索引已有行
    /// </summary>
    private readonly Dictionary<int, XElement> rows;

    /// <summary>
    /// 原有及新增单元格，包含无缓存的公式和空白样式格
    /// </summary>
    private readonly Dictionary<(int Row, int Column), XElement> cells = new();

    /// <summary>
    /// 数组和共享公式可能覆盖没有独立公式节点的位置
    /// </summary>
    private readonly List<(int Top, int Left, int Bottom, int Right)> formulas = new();
    #endregion
    #region Prop
    /// <summary>
    /// 计入样式空格、无缓存公式及新增行的矩形预算
    /// </summary>
    internal long Area =>
        (long)rows.Keys.DefaultIfEmpty().Max()
        * cells.Keys.Select(k => k.Column).DefaultIfEmpty(1).Max();

    /// <summary>
    /// 沿用快照的标量、对象及 DataTable 读写。公式和合并从格禁止写入
    /// </summary>
    public ExcelWorksheet Values { get; }

    /// <summary>
    /// 当前合并区域的 A1 引用列表
    /// </summary>
    public IReadOnlyList<string> MergedRanges =>
        Merges.Select(e => (string)e.Attribute("ref")!).ToArray();

    /// <summary>
    /// 只读取当前工作表的合并定义
    /// </summary>
    private IEnumerable<XElement> Merges =>
        root.Element(X + "mergeCells")?.Elements(X + "mergeCell") ?? Enumerable.Empty<XElement>();
    #endregion
    #region Ctor
    /// <summary>
    /// 建立坐标索引并接入工作表写入校验
    /// </summary>
    /// <param name="owner">模板副本</param>
    /// <param name="sheet">数据快照</param>
    /// <param name="root">工作表根节点</param>
    internal ExcelTemplateSheet(ExcelTemplate owner, ExcelWorksheet sheet, XElement root)
    {
        this.owner = owner;
        this.root = root;
        Values = sheet;
        if (root.Element(X + "sheetProtection") != null)
            throw new InvalidDataException("不支持编辑受保护工作表。");
        rows = root.Element(X + "sheetData")!
            .Elements(X + "row")
            .ToDictionary(e => (int)e.Attribute("r")!);
        foreach (var row in rows)
        foreach (var cell in row.Value.Elements(X + "c"))
        {
            var point = Parse((string)cell.Attribute("r")!);
            if (point.Row != row.Key)
                throw new InvalidDataException("单元格与行坐标不一致。");
            cells.Add(point, cell);
            if (cell.Element(X + "f")?.Attribute("ref") is XAttribute reference)
                formulas.Add(Range(reference.Value));
        }
        sheet.WriteTemplateCell = Write;
        sheet.CheckTemplateTarget = CheckTarget;
    }
    #endregion
    #region 合并与公式
    /// <summary>
    /// 查找指定位置所属的合并区域
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>A1 区域，未合并时为空</returns>
    public string? GetMergedRange(int row, int column)
    {
        ExcelWorksheet.Validate(row, column);
        foreach (var merge in Merges)
        {
            var reference = (string)merge.Attribute("ref")!;
            if (Contains(Range(reference), row, column))
                return reference;
        }
        return null;
    }

    /// <summary>
    /// 获取合并左上角或普通单元格的值，公式只取缓存
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>有效值，空白或无缓存时为 null</returns>
    public object? GetEffectiveValue(int row, int column)
    {
        var reference = GetMergedRange(row, column);
        if (reference == null)
            return Values.GetValue(row, column);
        var range = Range(reference);
        return Values.GetValue(range.Top, range.Left);
    }

    /// <summary>
    /// 读取本格存储的公式正文，不展开共享公式
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>无公式时为 null，共享从格可能为空串</returns>
    public string? GetFormula(int row, int column)
    {
        ExcelWorksheet.Validate(row, column);
        return cells.TryGetValue((row, column), out var cell) ? cell.Element(X + "f")?.Value : null;
    }

    /// <summary>
    /// 合并空白区域或仅左上角有值的区域，拒绝覆盖数据或交叠
    /// </summary>
    /// <param name="reference">至少两格的矩形区域</param>
    public void Merge(string reference)
    {
        var r = Range(reference);
        if (r.Top == r.Bottom && r.Left == r.Right)
            throw new ArgumentException("至少需要两个单元格。", nameof(reference));
        if (
            MergedRanges.Any(s => Overlaps(r, Range(s)))
            || formulas.Any(f => Overlaps(r, f))
            || cells.Any(p =>
                Contains(r, p.Key.Row, p.Key.Column)
                && p.Key != (r.Top, r.Left)
                && p.Value.Elements()
                    .Any(e => e.Name == X + "v" || e.Name == X + "is" || e.Name == X + "f")
            )
        )
            throw new InvalidOperationException("合并区域重叠或会隐藏数据。");
        var list = Section("mergeCells");
        list.Add(new XElement(X + "mergeCell", new XAttribute("ref", reference)));
        list.SetAttributeValue("count", list.Elements(X + "mergeCell").Count());
        Expand(r.Bottom, r.Right);
        Expand(r.Top, r.Left);
    }

    /// <summary>
    /// 取消指定位置的整个合并区域，左上角数据不变
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>是否移除了合并</returns>
    public bool Unmerge(int row, int column)
    {
        var reference = GetMergedRange(row, column);
        if (reference == null)
            return false;
        var item = Merges.First(e => (string?)e.Attribute("ref") == reference);
        var list = item.Parent!;
        item.Remove();
        if (!Merges.Any())
            list.Remove();
        else
            list.SetAttributeValue("count", Merges.Count());
        return true;
    }
    #endregion
    #region 模板填充
    /// <summary>
    /// 保护公式与合并结构，显式区分文本和原生标量
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <param name="value">已按快照精度规则处理的值</param>
    private void Write(int row, int column, object? value)
    {
        CheckTarget(row, column);
        if (value == null && !cells.ContainsKey((row, column)))
            return;
        var cell = Cell(row, column);
        if (value is DateTime date)
        {
            value = date.ToOADate() - (owner.Date1904 ? 1462 : 0);
            if (owner.Styles.IsGeneral(cell))
                SetStyle(
                    row,
                    column,
                    new ExcelCellStyle { NumberFormat = "yyyy-mm-dd hh:mm:ss.000" }
                );
        }
        cell.Elements(X + "v").Remove();
        cell.Elements(X + "is").Remove();
        cell.SetAttributeValue("t", null);
        if (value == null)
            return;
        if (value is string text)
        {
            cell.SetAttributeValue("t", "inlineStr");
            text = Regex.Replace(text, "_([xX][0-9a-fA-F]{4}_)", "_x005F_$1");
            cell.AddFirst(
                new XElement(
                    X + "is",
                    new XElement(
                        X + "t",
                        new XAttribute(XNamespace.Xml + "space", "preserve"),
                        text
                    )
                )
            );
        }
        else
        {
            if (value is bool flag)
            {
                cell.SetAttributeValue("t", "b");
                value = flag ? 1 : 0;
            }
            cell.AddFirst(new XElement(X + "v", value));
        }
    }

    /// <summary>
    /// 在整批写入前检查公式及合并从格
    /// </summary>
    /// <param name="row">从一开始的行号</param>
    /// <param name="column">从一开始的列号</param>
    private void CheckTarget(int row, int column)
    {
        var merged = GetMergedRange(row, column);
        if (
            GetFormula(row, column) != null
            || formulas.Any(f => Contains(f, row, column))
            || (merged != null && merged.Split(':')[0] != Address(row, column))
        )
            throw new InvalidOperationException($"不能修改公式或合并从格 {Address(row, column)}。");
    }

    /// <summary>
    /// 按列序插入新单元格，保留已有节点及样式
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>指定位置的单元格</returns>
    private XElement Cell(int row, int column)
    {
        ExcelWorksheet.Validate(row, column);
        if (cells.TryGetValue((row, column), out var existing))
            return existing;
        var line = Row(row);
        var cell = new XElement(X + "c", new XAttribute("r", Address(row, column)));
        var next =
            line.Elements(X + "c")
                .FirstOrDefault(c => Parse((string)c.Attribute("r")!).Column > column)
            ?? line.Element(X + "extLst");
        if (next == null)
            line.Add(cell);
        else
            next.AddBeforeSelf(cell);
        line.SetAttributeValue("spans", null);
        cells.Add((row, column), cell);
        Expand(row, column);
        return cell;
    }

    /// <summary>
    /// 按行序补齐缺失行
    /// </summary>
    /// <param name="row">行号</param>
    /// <returns>工作表行</returns>
    private XElement Row(int row)
    {
        ExcelWorksheet.Validate(row, 1);
        if (rows.TryGetValue(row, out var existing))
            return existing;
        var data = root.Element(X + "sheetData")!;
        var line = new XElement(X + "row", new XAttribute("r", row));
        var next =
            data.LastNode is XElement last
            && last.Name == X + "row"
            && (int)last.Attribute("r")! < row
                ? null
                : data.Elements(X + "row").FirstOrDefault(e => (int)e.Attribute("r")! > row);
        if (next == null)
            data.Add(line);
        else
            next.AddBeforeSelf(line);
        rows.Add(row, line);
        return line;
    }

    /// <summary>
    /// 扩展既有声明范围，不缩小其他格式占用的区域
    /// </summary>
    /// <param name="row">新行号</param>
    /// <param name="column">新列号</param>
    private void Expand(int row, int column)
    {
        if (root.Element(X + "dimension")?.Attribute("ref") is not XAttribute attr)
            return;
        var r = Range(attr.Value);
        if (!Contains(r, row, column))
            attr.Value =
                Address(Math.Min(row, r.Top), Math.Min(column, r.Left))
                + ":"
                + Address(Math.Max(row, r.Bottom), Math.Max(column, r.Right));
    }
    #endregion
    #region 区域坐标
    /// <summary>
    /// 生成相对 A1 地址
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>单元格引用</returns>
    internal static string Address(int row, int column)
    {
        var result = row.ToString(CultureInfo.InvariantCulture);
        while (column > 0)
        {
            column--;
            result = (char)('A' + column % 26) + result;
            column /= 26;
        }
        return result;
    }

    /// <summary>
    /// 解码并校验单格地址
    /// </summary>
    /// <param name="address">大写 A1 地址</param>
    /// <returns>行列坐标</returns>
    internal static (int Row, int Column) Parse(string address)
    {
        if (address == null)
            throw new ArgumentNullException(nameof(address));
        int i = 0,
            col = 0;
        while (i < address.Length && address[i] is >= 'A' and <= 'Z' && i < 3)
            col = col * 26 + address[i++] - 'A' + 1;
        if (
            i == 0
            || i == address.Length
            || address.Length > 10
            || address.Any(c => c == '\0')
            || address[i] == '0'
            || !int.TryParse(
                address.Substring(i),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var row
            )
        )
            throw new ArgumentException("单元格地址无效。", nameof(address));
        ExcelWorksheet.Validate(row, col);
        return (row, col);
    }

    /// <summary>
    /// 解析闭区间并拒绝逆序引用
    /// </summary>
    /// <param name="reference">单格或矩形区域</param>
    /// <returns>上左下右边界</returns>
    internal static (int Top, int Left, int Bottom, int Right) Range(string reference)
    {
        if (reference == null)
            throw new ArgumentNullException(nameof(reference));
        var parts = reference.Split(':');
        var a = Parse(parts[0]);
        var b = Parse(parts[parts.Length - 1]);
        if (parts.Length > 2 || b.Row < a.Row || b.Column < a.Column)
            throw new ArgumentException("区域无效。", nameof(reference));
        return (a.Row, a.Column, b.Row, b.Column);
    }

    /// <summary>
    /// 判断坐标是否落在闭区间内
    /// </summary>
    /// <param name="r">区域</param>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>是否包含</returns>
    private static bool Contains(
        (int Top, int Left, int Bottom, int Right) r,
        int row,
        int column
    ) => row >= r.Top && row <= r.Bottom && column >= r.Left && column <= r.Right;

    /// <summary>
    /// 判断两个矩形是否有公共单元格
    /// </summary>
    /// <param name="a">第一个区域</param>
    /// <param name="b">第二个区域</param>
    /// <returns>是否相交</returns>
    private static bool Overlaps(
        (int Top, int Left, int Bottom, int Right) a,
        (int Top, int Left, int Bottom, int Right) b
    ) => a.Top <= b.Bottom && b.Top <= a.Bottom && a.Left <= b.Right && b.Left <= a.Right;
    #endregion
}
