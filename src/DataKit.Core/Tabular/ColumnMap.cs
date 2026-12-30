using System;
using System.Collections.Generic;
using System.Linq;

namespace DataKit.Core.Tabular;

/// <summary>
/// 显式关联来源列和目标成员，文本编号可保留前导零
/// </summary>
public sealed class ColumnMap
{
    #region Prop
    /// <summary>
    /// 主标题缺失时按顺序尝试的输入名称
    /// </summary>
    public IReadOnlyList<string> Aliases { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// 指定时优先按零基物理位置读取
    /// </summary>
    public int? SourceIndex { get; private set; }

    /// <summary>
    /// 是否要求输入存在该列，不约束单元格内容
    /// </summary>
    public bool Required { get; private set; } = true;

    /// <summary>
    /// 可选列缺失时按目标类型转换的文本，空引用表示保留初始值
    /// </summary>
    public string? MissingValue { get; private set; }

    /// <summary>
    /// 从 0 开始的列索引
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// 对象成员名
    /// </summary>
    public string MemberName { get; }

    /// <summary>
    /// 文件列标题，默认使用成员名
    /// </summary>
    public string Header { get; }

    /// <summary>
    /// 读写时使用的格式字符串，缺省时采用类型的默认往返格式
    /// </summary>
    public string? Format { get; }

    /// <summary>
    /// 是否要求输出端按文本保留字段
    /// </summary>
    public bool AsText { get; }
    #endregion


    #region Ctor
    /// <summary>
    /// 定义一列的顺序和转换规则
    /// </summary>
    /// <param name="index">从 0 开始的索引</param>
    /// <param name="memberName">非空成员名</param>
    /// <param name="header">非空标题，为 null 时使用成员名</param>
    /// <param name="format">可选格式</param>
    /// <param name="asText">是否按文本输出</param>
    /// <exception cref="ArgumentOutOfRangeException">索引为负数或无法表示对应的一基列号</exception>
    /// <exception cref="ArgumentException">成员名或标题为空白</exception>
    public ColumnMap(
        int index,
        string memberName,
        string? header = null,
        string? format = null,
        bool asText = false
    )
    {
        if (index < 0 || index == int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (memberName == null)
            throw new ArgumentNullException(nameof(memberName));
        if (string.IsNullOrWhiteSpace(memberName))
            throw new ArgumentException("成员名不能为空。", nameof(memberName));
        if (header != null && string.IsNullOrWhiteSpace(header))
            throw new ArgumentException("列标题不能为空。", nameof(header));
        Index = index;
        MemberName = memberName;
        Header = header ?? memberName;
        Format = format;
        AsText = asText;
    }
    #endregion

    #region 输入映射
    /// <summary>
    /// 复制并替换读取规则，保留原输出索引和格式。当前由 CSV 消费
    /// </summary>
    /// <param name="aliases">按优先级排列的别名</param>
    /// <param name="sourceIndex">零基物理位置，优先于所有名称</param>
    /// <param name="required">缺列时是否报错</param>
    /// <param name="missingValue">可选列缺失时使用的文本</param>
    /// <returns>独立映射</returns>
    public ColumnMap WithInput(
        IEnumerable<string>? aliases = null,
        int? sourceIndex = null,
        bool required = true,
        string? missingValue = null
    )
    {
        if (sourceIndex < 0 || sourceIndex == int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(sourceIndex));
        if (required && missingValue != null)
            throw new ArgumentException("必填列不能指定缺列默认值。");
        var names = aliases?.ToArray() ?? Array.Empty<string>();
        if (names.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("别名不能为空。", nameof(aliases));
        return new ColumnMap(Index, MemberName, Header, Format, AsText)
        {
            Aliases = Array.AsReadOnly(names),
            SourceIndex = sourceIndex,
            Required = required,
            MissingValue = missingValue,
        };
    }
    #endregion
}
