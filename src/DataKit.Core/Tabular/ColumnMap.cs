using System;

namespace DataKit.Core.Tabular;

/// <summary>
/// 显式关联来源列和目标成员，文本编号可保留前导零
/// </summary>
public sealed class ColumnMap
{
    #region Prop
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
}
