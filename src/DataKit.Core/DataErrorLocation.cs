using System;

namespace DataKit.Core;

/// <summary>
/// 数据错误发生的位置，未知项留空
/// </summary>
public sealed class DataErrorLocation
{
    #region Prop
    /// <summary>
    /// 从 1 开始的逻辑记录号
    /// </summary>
    public long? RowNumber { get; }

    /// <summary>
    /// 从 1 开始的列号
    /// </summary>
    public int? ColumnNumber { get; }

    /// <summary>
    /// 来源列标题
    /// </summary>
    public string? ColumnName { get; }

    /// <summary>
    /// 来源工作表名称
    /// </summary>
    public string? SheetName { get; }

    /// <summary>
    /// 目标成员或节点路径
    /// </summary>
    public string? MemberPath { get; }

    /// <summary>
    /// 从 1 开始的物理行号，可与逻辑记录号不同
    /// </summary>
    public long? LineNumber { get; }
    #endregion


    #region Ctor
    /// <summary>
    /// 记录已知的来源位置和目标成员
    /// </summary>
    /// <param name="rowNumber">逻辑记录号</param>
    /// <param name="columnNumber">列号</param>
    /// <param name="columnName">列标题</param>
    /// <param name="sheetName">工作表名</param>
    /// <param name="memberPath">成员路径</param>
    /// <param name="lineNumber">物理行号</param>
    /// <exception cref="ArgumentOutOfRangeException">任一已知编号小于 1</exception>
    public DataErrorLocation(
        long? rowNumber = null,
        int? columnNumber = null,
        string? columnName = null,
        string? sheetName = null,
        string? memberPath = null,
        long? lineNumber = null
    )
    {
        if (rowNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(rowNumber));
        if (columnNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(columnNumber));
        if (lineNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(lineNumber));
        RowNumber = rowNumber;
        ColumnNumber = columnNumber;
        ColumnName = columnName;
        SheetName = sheetName;
        MemberPath = memberPath;
        LineNumber = lineNumber;
    }
    #endregion
}
