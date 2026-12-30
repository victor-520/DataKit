using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using static DataKit.Excel.ExcelTemplate;

namespace DataKit.Excel;

public sealed partial class ExcelTemplateSheet
{
    #region 列表来源
    /// <summary>
    /// 添加短列表，含分隔符或总长超过 255 时请改用区域
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="items">不含引号、逗号、分号和换行的非空选项</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    public void AddList(
        string target,
        IEnumerable<string> items,
        ExcelValidationOptions? options = null
    )
    {
        if (items == null)
            throw new ArgumentNullException(nameof(items));
        var values = new List<string>();
        int length = 0;
        foreach (var item in items)
        {
            if (
                string.IsNullOrWhiteSpace(item)
                || item.IndexOfAny(new[] { ',', ';', '"', '\r', '\n' }) >= 0
                || item.Length > 255
            )
                throw new ArgumentException("列表项无效，请使用区域。", nameof(items));
            length += item.Length + (values.Count == 0 ? 0 : 1);
            if (length > 255)
                throw new ArgumentException("列表过长，请使用区域。", nameof(items));
            values.Add(item);
        }
        if (length == 0)
            throw new ArgumentException("列表不能为空。", nameof(items));
        Rule(target, "list", "\"" + string.Join(",", values) + "\"", null, options);
    }

    /// <summary>
    /// 使用本表单行或单列的绝对引用
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="source">同表的列表来源</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    public void AddRangeList(string target, string source, ExcelValidationOptions? options = null)
    {
        var r = Range(source);
        if (r.Top != r.Bottom && r.Left != r.Right)
            throw new ArgumentException("来源必须是一维区域。", nameof(source));
        Rule(target, "list", Absolute(source), null, options);
    }

    /// <summary>
    /// 使用本次 DefineRange 注册的一维区域，可跨表
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="name">区域名称</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    public void AddNamedList(string target, string name, ExcelValidationOptions? options = null) =>
        Rule(target, "list", owner.ListName(name), null, options);

    /// <summary>
    /// 按同行父列文本在两个已注册区域间选择，未匹配时使用备用区域
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="parentColumn">同一行的父列号，从一开始</param>
    /// <param name="match">匹配的非空文本</param>
    /// <param name="whenMatched">匹配时的来源名称</param>
    /// <param name="otherwise">未匹配时的来源名称</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    public void AddDependentList(
        string target,
        int parentColumn,
        string match,
        string whenMatched,
        string otherwise,
        ExcelValidationOptions? options = null
    )
    {
        var r = Range(target);
        ExcelWorksheet.Validate(r.Top, parentColumn);
        if (parentColumn >= r.Left && parentColumn <= r.Right)
            throw new ArgumentException("父列与目标重叠。", nameof(parentColumn));
        if (string.IsNullOrEmpty(match) || match.Length > 255 || match.Any(char.IsControl))
            throw new ArgumentException("匹配文本无效。", nameof(match));
        string formula =
            "$" + Address(r.Top, parentColumn) + "=\"" + match.Replace("\"", "\"\"") + "\"";
        Rule(
            target,
            "list",
            "IF("
                + formula
                + ","
                + owner.ListName(whenMatched)
                + ","
                + owner.ListName(otherwise)
                + ")",
            null,
            options
        );
    }

    /// <summary>
    /// 将校验过的 A1 坐标转为固定行列引用
    /// </summary>
    /// <param name="reference">包含首尾的 A1 区域</param>
    /// <returns>固定行列的区域引用</returns>
    internal static string Absolute(string reference)
    {
        Range(reference);
        return string.Join(
            ":",
            reference
                .Split(':')
                .Select(a => "$" + a.Insert(a.TakeWhile(char.IsLetter).Count(), "$"))
        );
    }
    #endregion

    #region 区间限制
    /// <summary>
    /// 限制整数，包含上下界
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="min">包含在内的下限</param>
    /// <param name="max">包含在内的上限</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    public void AddInteger(
        string target,
        int min,
        int max,
        ExcelValidationOptions? options = null
    ) => Between(target, "whole", min, max, options);

    /// <summary>
    /// 限制小数，包含上下界
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="min">包含在内的下限</param>
    /// <param name="max">包含在内的上限</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    public void AddDecimal(
        string target,
        decimal min,
        decimal max,
        ExcelValidationOptions? options = null
    ) => Between(target, "decimal", min, max, options);

    /// <summary>
    /// 按工作簿日期系统限制日期，忽略时间部分
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="min">包含在内的下限</param>
    /// <param name="max">包含在内的上限</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    public void AddDate(
        string target,
        DateTime min,
        DateTime max,
        ExcelValidationOptions? options = null
    )
    {
        int offset = owner.Date1904 ? 1462 : 0;
        if (
            min.Date < (owner.Date1904 ? new DateTime(1904, 1, 1) : new DateTime(1900, 3, 1))
            || max.Date < min.Date
        )
            throw new ArgumentOutOfRangeException(nameof(min));
        Between(
            target,
            "date",
            (int)min.Date.ToOADate() - offset,
            (int)max.Date.ToOADate() - offset,
            options
        );
    }

    /// <summary>
    /// 限制文本长度，包含上下界
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="min">包含在内的下限</param>
    /// <param name="max">包含在内的上限</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    public void AddTextLength(
        string target,
        int min,
        int max,
        ExcelValidationOptions? options = null
    )
    {
        if (min < 0 || max > 32767)
            throw new ArgumentOutOfRangeException();
        Between(target, "textLength", min, max, options);
    }

    /// <summary>
    /// 使用不依赖系统区域设置的数值文字
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="type">标准验证类型</param>
    /// <param name="min">包含在内的下限</param>
    /// <param name="max">包含在内的上限</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    private void Between(
        string target,
        string type,
        decimal min,
        decimal max,
        ExcelValidationOptions? options
    )
    {
        if (min > max)
            throw new ArgumentException("下界不能超过上界。");
        Rule(
            target,
            type,
            min.ToString(CultureInfo.InvariantCulture),
            max.ToString(CultureInfo.InvariantCulture),
            options
        );
    }
    #endregion

    #region 规则合并
    /// <summary>
    /// 保留旧规则，在无法判断扩展规则或发现区域相交时拒绝追加
    /// </summary>
    /// <param name="target">应用验证的单格或矩形区域</param>
    /// <param name="type">标准验证类型</param>
    /// <param name="first">内部生成的第一条表达式</param>
    /// <param name="second">区间上限，列表时为空</param>
    /// <param name="options">空值和提示设置，默认不忽略空值</param>
    private void Rule(
        string target,
        string type,
        string first,
        string? second,
        ExcelValidationOptions? options
    )
    {
        var r = Range(target);
        if (
            (
                type == "list"
                && !first.StartsWith("\"", StringComparison.Ordinal)
                && first.Length > 255
            )
            || options?.Prompt?.Length > 255
            || options?.Error?.Length > 225
        )
            throw new ArgumentException("验证表达式或提示过长。");
        XmlConvert.VerifyXmlChars(first);
        XmlConvert.VerifyXmlChars(options?.Prompt ?? "");
        XmlConvert.VerifyXmlChars(options?.Error ?? "");
        if (
            root.Elements()
                .Where(e => e.Name != X + "sheetData")
                .SelectMany(e => e.DescendantsAndSelf())
                .Any(e =>
                    e.Name.LocalName == "dataValidations"
                    && (e.Name != X + "dataValidations" || e.Parent != root)
                ) || root.Elements(X + "dataValidations").Skip(1).Any()
        )
            throw new InvalidOperationException("存在扩展验证规则。");
        var list = root.Element(X + "dataValidations");
        int count = 0;
        if (list != null)
            foreach (var rule in list.Elements(X + "dataValidation"))
            {
                count++;
                var refs =
                    (string?)rule.Attribute("sqref")
                    ?? throw new InvalidOperationException("旧规则缺少目标。");
                foreach (
                    var part in refs.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                )
                    if (Overlaps(r, Range(part.Replace("$", ""))))
                        throw new InvalidOperationException("验证目标重叠。");
            }
        if (count >= 65534)
            throw new InvalidOperationException("规则数量超限。");
        var node = new XElement(
            X + "dataValidation",
            new XAttribute("type", type),
            new XAttribute("sqref", target),
            new XAttribute("allowBlank", options?.AllowBlank ?? false),
            new XAttribute("showErrorMessage", true),
            new XElement(X + "formula1", first)
        );
        if (second != null)
            node.Add(new XElement(X + "formula2", second));
        if (options?.Prompt != null)
        {
            node.SetAttributeValue("prompt", options.Prompt);
            node.SetAttributeValue("showInputMessage", true);
        }
        node.SetAttributeValue("error", options?.Error);
        list ??= Section("dataValidations");
        list.Add(node);
        list.SetAttributeValue("count", count + 1);
    }
    #endregion
}
