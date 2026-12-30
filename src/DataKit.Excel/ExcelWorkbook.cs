using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using DataKit.Core;

namespace DataKit.Excel;

/// <summary>
/// 只保存工作表数据的内存快照，不持有文件或流。工作表序号从 1 开始
/// </summary>
public sealed class ExcelWorkbook
{
    #region Field
    /// <summary>
    /// 按创建或读取顺序排列的工作表
    /// </summary>
    internal readonly List<ExcelWorksheet> Sheets = new();
    #endregion

    #region Prop
    /// <summary>
    /// 打开工作簿时的源路径
    /// </summary>
    private string? SourcePath { get; }

    /// <summary>
    /// 当前工作表数量，保存时至少需要一张表
    /// </summary>
    public int SheetCount => Sheets.Count;
    #endregion

    #region Ctor
    /// <summary>
    /// 记录读取来源，供单元格转换失败时定位
    /// </summary>
    /// <param name="path">新建工作簿时为空</param>
    internal ExcelWorkbook(string? path = null)
    {
        SourcePath = path;
    }
    #endregion

    #region 工作表管理
    /// <summary>
    /// 在末尾创建空表
    /// </summary>
    /// <param name="name">1 至 31 个字符，不区分大小写且不能重名</param>
    /// <returns>新建的工作表</returns>
    /// <exception cref="DataKit.Core.DataKitException">表名非法或重复</exception>
    public ExcelWorksheet AddSheet(string name)
    {
        ValidateName(name, null);
        var sheet = new ExcelWorksheet(name, SourcePath);
        Sheets.Add(sheet);
        return sheet;
    }

    /// <summary>
    /// 按工作簿顺序选择工作表
    /// </summary>
    /// <param name="index">从 1 开始的序号</param>
    /// <returns>对应工作表</returns>
    /// <exception cref="DataKit.Core.DataKitException">找不到该序号</exception>
    public ExcelWorksheet GetSheet(int index) =>
        index >= 1 && index <= SheetCount
            ? Sheets[index - 1]
            : throw new DataKitException(
                DataErrorCode.SheetNotFound,
                $"不存在第 {index} 张工作表。",
                filePath: SourcePath
            );

    /// <summary>
    /// 忽略大小写选择工作表
    /// </summary>
    /// <param name="name">工作表名称</param>
    /// <returns>对应工作表</returns>
    /// <exception cref="DataKit.Core.DataKitException">找不到该名称</exception>
    public ExcelWorksheet GetSheet(string name) =>
        Sheets.Find(s => string.Equals(name, s.Name, StringComparison.OrdinalIgnoreCase))
        ?? throw new DataKitException(
            DataErrorCode.SheetNotFound,
            $"找不到工作表“{name}”。",
            filePath: SourcePath,
            location: new DataErrorLocation(sheetName: name)
        );

    /// <summary>
    /// 按从一开始的工作表序号复制值快照到末尾，不复制模板部件
    /// </summary>
    /// <param name="index">从一开始的源工作表序号</param>
    /// <param name="name">新工作表名称</param>
    /// <returns>新建的值副本</returns>
    public ExcelWorksheet CopySheet(int index, string name)
    {
        var source = GetSheet(index);
        var target = AddSheet(name);
        source.CopyValuesTo(target);
        return target;
    }

    /// <summary>
    /// 更改表名并保持原有顺序
    /// </summary>
    /// <param name="index">从 1 开始的序号</param>
    /// <param name="name">新名称</param>
    /// <exception cref="DataKit.Core.DataKitException">序号或名称无效</exception>
    public void RenameSheet(int index, string name)
    {
        var sheet = GetSheet(index);
        ValidateName(name, sheet);
        sheet.Name = name;
    }

    /// <summary>
    /// 移除工作表，后续序号前移
    /// </summary>
    /// <param name="index">从 1 开始的序号</param>
    /// <exception cref="DataKit.Core.DataKitException">序号无效</exception>
    public void RemoveSheet(int index) => Sheets.Remove(GetSheet(index));

    /// <summary>
    /// 检查 Excel 名称限制及工作簿内唯一性
    /// </summary>
    /// <param name="name">待使用的名称</param>
    /// <param name="current">重命名时排除的工作表</param>
    private void ValidateName(string name, ExcelWorksheet? current)
    {
        if (
            string.IsNullOrWhiteSpace(name)
            || name.Length > 31
            || name.IndexOfAny(new[] { ':', '\\', '/', '?', '*', '[', ']' }) >= 0
            || name[0] == '\''
            || name[name.Length - 1] == '\''
            || name.Any(char.IsControl)
            || Sheets.Any(s =>
                s != current && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)
            )
        )
            throw new DataKitException(
                DataErrorCode.InvalidSheet,
                "工作表名称非法或重名。",
                filePath: SourcePath
            );
        XmlConvert.VerifyXmlChars(name);
    }
    #endregion
}
