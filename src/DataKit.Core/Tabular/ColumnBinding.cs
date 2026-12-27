using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace DataKit.Core.Tabular;

/// <summary>
/// 在表格格式之间共享属性发现与列顺序约束
/// </summary>
internal static class ColumnBinding
{
    #region 列映射
    /// <summary>
    /// 导入需要公开写入器，导出需要公开读取器
    /// </summary>
    /// <param name="type">记录类型</param>
    /// <param name="reading">是否导入</param>
    /// <returns>可用于本次映射的非索引属性</returns>
    internal static PropertyInfo[] Members(Type type, bool reading) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p =>
                p.GetIndexParameters().Length == 0
                && (reading ? p.GetSetMethod() : p.GetGetMethod()) != null
            )
            .ToArray();

    /// <summary>
    /// 显式列按索引排序，自动列按来源顺序过滤
    /// </summary>
    /// <param name="columns">显式列或空</param>
    /// <param name="names">自动列名</param>
    /// <param name="ignore">自动映射排除项</param>
    /// <returns>索引连续且成员唯一的列</returns>
    internal static ColumnMap[] Resolve(
        IReadOnlyList<ColumnMap>? columns,
        IEnumerable<string> names,
        ICollection<string> ignore
    )
    {
        var maps =
            columns?.OrderBy(m => m.Index).ToArray()
            ?? names
                .Where(n => !ignore.Contains(n))
                .Select((n, i) => new ColumnMap(i, n))
                .ToArray();
        if (
            maps.Where((m, i) => m.Index != i).Any()
            || maps.Select(m => m.MemberName).Distinct().Count() != maps.Length
        )
            throw new ArgumentException("列索引须从零连续且成员名唯一。");
        return maps;
    }
    #endregion
}
