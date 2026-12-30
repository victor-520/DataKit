using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;
using static DataKit.Excel.ExcelTemplate;

namespace DataKit.Excel;

public sealed partial class ExcelTemplateSheet
{
    #region Field
    /// <summary>
    /// 仅接受点分隔的字段路径，不解释表达式或方法调用
    /// </summary>
    private static readonly Regex Placeholder = new(
        @"\{\{([\p{L}_][\p{L}_0-9]*(?:\.[\p{L}_][\p{L}_0-9]*)*)\}\}",
        RegexOptions.CultureInvariant
    );
    #endregion

    #region 占位符填充
    /// <summary>
    /// 填充当前表的普通文本占位符，顶层集合按列向下展开，不插行
    /// </summary>
    /// <param name="model">公开属性对象或字典，集合字段也可使用 DataTable</param>
    /// <param name="token">扫描和准备写入期间的取消令牌</param>
    /// <exception cref="ArgumentException">字段不存在、占位符格式或数据类型不受支持</exception>
    /// <exception cref="InvalidOperationException">目标有冲突或需要移动复杂结构</exception>
    public void Fill(object model, CancellationToken token = default)
    {
        if (model == null)
            throw new ArgumentNullException(nameof(model));
        token.ThrowIfCancellationRequested();
        var collections = new Dictionary<string, List<object?>>();
        var pending = new Dictionary<(int Row, int Column), (object? Value, string? Style)>();
        foreach (var pair in cells)
        {
            token.ThrowIfCancellationRequested();
            var (row, column) = pair.Key;
            if (
                pair.Value.Element(X + "f") != null
                || Values.GetValue(row, column) is not string text
                || !text.Contains("{{")
            )
                continue;
            var matches = Placeholder.Matches(text);
            var rest = Placeholder.Replace(text, "");
            if (
                matches.Count == 0
                || rest.Contains("{{")
                || rest.Contains("}}")
                || owner.IsRichText(pair.Value)
            )
                throw new ArgumentException("不支持的占位符或富文本：" + Address(row, column));
            var match = matches[0];
            var path = match.Groups[1].Value.Split('.');
            var first = collections.TryGetValue(path[0], out var cached)
                ? cached
                : FieldValue(model, path[0]);
            if (first is DataTable || first is IEnumerable and not string and not IDictionary)
            {
                if (
                    path.Length < 2
                    || match.Length != text.Length
                    || root.Element(X + "tableParts") != null
                )
                    throw new InvalidOperationException(
                        "集合字段需独占普通单元格，且工作表不能包含结构化表。"
                    );
                if (!collections.TryGetValue(path[0], out var items))
                {
                    items = new List<object?>();
                    var source = first is DataTable table ? table.Rows : (IEnumerable)first;
                    foreach (var item in source)
                    {
                        token.ThrowIfCancellationRequested();
                        ExcelCodec.CheckLimit(
                            (long)(row + items.Count) * column,
                            ExcelCodec.MaxCells
                        );
                        items.Add(item);
                    }
                    collections.Add(path[0], items);
                }
                var style = (string?)pair.Value.Attribute("s");
                for (int i = 0; i < Math.Max(items.Count, 1); i++)
                {
                    token.ThrowIfCancellationRequested();
                    int target = row + i;
                    ExcelWorksheet.Validate(target, column);
                    if (
                        GetMergedRange(target, column) != null
                        || (
                            i > 0
                            && cells.TryGetValue((target, column), out var existing)
                            && (
                                existing.HasElements
                                || existing.Attribute("cm") != null
                                || existing.Attribute("vm") != null
                            )
                        )
                    )
                        throw new InvalidOperationException(
                            "集合目标非空或已合并：" + Address(target, column)
                        );
                    Plan(
                        target,
                        column,
                        items.Count == 0 ? null : Resolve(items[i], path, 1),
                        i == 0 ? null : style
                    );
                }
            }
            else if (match.Length == text.Length)
                Plan(row, column, Resolve(first, path, 1), null);
            else
                Plan(
                    row,
                    column,
                    Placeholder.Replace(
                        text,
                        m =>
                        {
                            var value = Resolve(model, m.Groups[1].Value.Split('.'), 0);
                            if (value != null)
                                ExcelWorksheet.ValidateValue(value);
                            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                        }
                    ),
                    null
                );
        }
        token.ThrowIfCancellationRequested();
        foreach (var change in pending)
        {
            var (row, column) = change.Key;
            if (
                change.Value.Style != null
                && (!cells.TryGetValue(change.Key, out var cell) || cell.Attribute("s") == null)
            )
                Cell(row, column).SetAttributeValue("s", change.Value.Style);
            Values.SetValue(row, column, change.Value.Value);
        }

        void Plan(int row, int column, object? value, string? style)
        {
            ExcelCodec.CheckLimit(pending.Count + 1, ExcelCodec.MaxCells);
            CheckTarget(row, column);
            if (value != null)
                ExcelWorksheet.ValidateValue(value);
            if (pending.ContainsKey((row, column)))
                throw new InvalidOperationException("填充区域重叠。");
            pending.Add((row, column), (value, style));
        }
    }
    #endregion

    #region 字段解析
    /// <summary>
    /// 逐级读取路径，空对象沿路径传递为空值
    /// </summary>
    /// <param name="value">当前层对象</param>
    /// <param name="path">点分隔的属性段数组</param>
    /// <param name="index">下一段的零基索引</param>
    /// <returns>路径对应的值</returns>
    private static object? Resolve(object? value, string[] path, int index)
    {
        for (; index < path.Length; index++)
            value = FieldValue(value, path[index]);
        return value;
    }

    /// <summary>
    /// 读取数据行、字典或公开实例属性，排除索引器
    /// </summary>
    /// <param name="value">字段所在对象</param>
    /// <param name="key">属性名、字典键或列名</param>
    /// <returns>字段值，数据库空值转换为 null</returns>
    private static object? FieldValue(object? value, string key)
    {
        if (value == null)
            return null;
        if (value is DataRow row)
        {
            if (row.Table.Columns.Contains(key))
                return row.IsNull(key) ? null : row[key];
        }
        else if (value is IDictionary dictionary)
        {
            if (dictionary.Contains(key))
                return dictionary[key];
        }
        else
        {
            var prop = value
                .GetType()
                .GetProperty(key, BindingFlags.Instance | BindingFlags.Public);
            if (prop?.GetGetMethod() != null && prop.GetIndexParameters().Length == 0)
                return prop.GetValue(value);
        }
        throw new ArgumentException("缺少模板字段：" + key);
    }
    #endregion
}
