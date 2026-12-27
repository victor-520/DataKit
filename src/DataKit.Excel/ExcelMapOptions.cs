using System;
using System.Collections.Generic;
using DataKit.Core.Tabular;

namespace DataKit.Excel;

/// <summary>
/// 工作表映射范围为从一开始的闭区间，操作期间请勿修改配置
/// </summary>
public sealed class ExcelMapOptions
{
    #region Prop
    /// <summary>
    /// 首行，有表头时指标题所在行
    /// </summary>
    public int StartRow { get; set; } = 1;

    /// <summary>
    /// 首列，对应映射索引零
    /// </summary>
    public int StartColumn { get; set; } = 1;

    /// <summary>
    /// 末行，读取默认到已有数据末尾，写入超界抛错
    /// </summary>
    public int? EndRow { get; set; }

    /// <summary>
    /// 末列，读取默认到已有数据末尾，写入超界抛错
    /// </summary>
    public int? EndColumn { get; set; }

    /// <summary>
    /// 默认按首行标题匹配，关闭后按位置读写
    /// </summary>
    public bool HasHeader { get; set; } = true;

    /// <summary>
    /// 默认跳过映射列全部为空的行
    /// </summary>
    public bool SkipEmptyRows { get; set; } = true;

    /// <summary>
    /// 允许缺失标题，保留目标默认值。重复标题始终拒绝
    /// </summary>
    public bool AllowMissingColumns { get; set; }

    /// <summary>
    /// 显式列从零连续编号，未列成员忽略
    /// </summary>
    public IReadOnlyList<ColumnMap>? Columns { get; set; }

    /// <summary>
    /// 自动映射排除的属性或数据列名称
    /// </summary>
    public ICollection<string> Ignore { get; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// 按成员名预处理原始单元格，结果再转为目标类型
    /// </summary>
    public IDictionary<string, Func<object?, object?>> Readers { get; } =
        new Dictionary<string, Func<object?, object?>>(StringComparer.Ordinal);

    /// <summary>
    /// 按成员名转换导出值，返回空值会清除目标单元格
    /// </summary>
    public IDictionary<string, Func<object?, object?>> Writers { get; } =
        new Dictionary<string, Func<object?, object?>>(StringComparer.Ordinal);
    #endregion

    #region 范围校验
    /// <summary>
    /// 防止坐标反转或越过工作表边界
    /// </summary>
    internal void Validate()
    {
        if (StartRow is < 1 or > 1048576 || EndRow < StartRow || EndRow > 1048576)
            throw new ArgumentOutOfRangeException(nameof(StartRow));
        if (StartColumn is < 1 or > 16384 || EndColumn < StartColumn || EndColumn > 16384)
            throw new ArgumentOutOfRangeException(nameof(StartColumn));
    }
    #endregion
}
