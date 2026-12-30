using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using DataKit.Core;
using DataKit.Core.Tabular;

namespace DataKit.Excel;

/// <summary>
/// 按实际非空单元格存储工作表，行列均从 1 开始
/// </summary>
public sealed partial class ExcelWorksheet
{
    #region Field
    /// <summary>
    /// 仅保存实际有值的坐标
    /// </summary>
    private readonly Dictionary<(int Row, int Column), object> cells = new();

    /// <summary>
    /// 用于定位读取或转换失败的工作簿
    /// </summary>
    private readonly string? path;
    #endregion

    #region Prop
    /// <summary>
    /// 模板模式下预检目标位置，快照模式无需检查
    /// </summary>
    internal Action<int, int>? CheckTemplateTarget { get; set; }

    /// <summary>
    /// 模板工作表在更新快照之前同步校验并修改对应的 XML
    /// </summary>
    internal Action<int, int, object?>? WriteTemplateCell { get; set; }

    /// <summary>
    /// 工作簿内唯一的表名
    /// </summary>
    public string Name { get; internal set; }

    /// <summary>
    /// 包含全部非空值的最小闭区间，空表返回 null
    /// </summary>
    public (int FirstRow, int FirstColumn, int LastRow, int LastColumn)? UsedRange =>
        cells.Count == 0
            ? null
            : (
                cells.Keys.Min(k => k.Row),
                cells.Keys.Min(k => k.Column),
                cells.Keys.Max(k => k.Row),
                cells.Keys.Max(k => k.Column)
            );
    #endregion

    #region Ctor
    /// <summary>
    /// 创建已通过名称检查的工作表
    /// </summary>
    /// <param name="name">工作表名称</param>
    /// <param name="path">文件来源，可为空</param>
    internal ExcelWorksheet(string name, string? path)
    {
        Name = name;
        this.path = path;
    }
    #endregion

    #region 单元格读写
    /// <summary>
    /// 按大写 A1 地址读取单元格，空格返回 null
    /// </summary>
    /// <param name="address">大写相对 A1 地址</param>
    /// <returns>原始值或 null</returns>
    public object? GetValue(string address)
    {
        var p = ExcelTemplateSheet.Parse(address);
        return GetValue(p.Row, p.Column);
    }

    /// <summary>
    /// 按大写 A1 地址写入，null 或空串清空单元格
    /// </summary>
    /// <param name="address">大写相对 A1 地址</param>
    /// <param name="value">待写入的标量或空值</param>
    public void SetValue(string address, object? value)
    {
        var p = ExcelTemplateSheet.Parse(address);
        SetValue(p.Row, p.Column, value);
    }

    /// <summary>
    /// 读取包含首尾的矩形区域，返回从零开始的行列数组
    /// </summary>
    /// <param name="reference">包含首尾的 A1 区域</param>
    /// <returns>按行列排列的值快照</returns>
    public object?[,] ReadRange(string reference)
    {
        var r = ExcelTemplateSheet.Range(reference);
        int height = r.Bottom - r.Top + 1,
            width = r.Right - r.Left + 1;
        ExcelCodec.CheckLimit((long)height * width, ExcelCodec.MaxCells);
        var result = new object?[height, width];
        for (int i = 0; i < height; i++)
        for (int j = 0; j < width; j++)
            result[i, j] = GetValue(r.Top + i, r.Left + j);
        return result;
    }

    /// <summary>
    /// 从左上角 A1 地址写入二维数组，先检查边界、值类型及模板保护
    /// </summary>
    /// <param name="start">左上角 A1 地址</param>
    /// <param name="values">以零为起点的行列数组</param>
    public void WriteRange(string start, object?[,] values)
    {
        var p = ExcelTemplateSheet.Parse(start);
        if (values == null)
            throw new ArgumentNullException(nameof(values));
        ExcelCodec.CheckLimit(values.LongLength, ExcelCodec.MaxCells);
        if (values.Length == 0)
            return;
        Validate(p.Row + values.GetLength(0) - 1, p.Column + values.GetLength(1) - 1);
        for (int i = 0; i < values.GetLength(0); i++)
        for (int j = 0; j < values.GetLength(1); j++)
        {
            if (values[i, j] is object value)
                ValidateValue(value);
            CheckTemplateTarget?.Invoke(p.Row + i, p.Column + j);
        }
        for (int i = 0; i < values.GetLength(0); i++)
        for (int j = 0; j < values.GetLength(1); j++)
            SetValue(p.Row + i, p.Column + j, values[i, j]);
    }

    /// <summary>
    /// 复制稀疏快照中的值，避免扫描空白区域
    /// </summary>
    /// <param name="target">新建的空快照</param>
    internal void CopyValuesTo(ExcelWorksheet target)
    {
        foreach (var pair in cells)
            target.cells.Add(pair.Key, pair.Value);
    }

    /// <summary>
    /// 读取原始值，公式只读取引擎返回的缓存
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>单元格值，空白为 null</returns>
    public object? GetValue(int row, int column)
    {
        Validate(row, column);
        return cells.TryGetValue((row, column), out var value) ? value : null;
    }

    /// <summary>
    /// 使用固定区域性转换，空值仅允许读为可空或引用类型
    /// </summary>
    /// <typeparam name="T">目标标量类型</typeparam>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>转换后的值</returns>
    /// <exception cref="DataKit.Core.DataKitException">无法转换时包含工作表和坐标</exception>
    public T? GetValue<T>(int row, int column)
    {
        var value = GetValue(row, column);
        try
        {
            return (T?)
                ValueConverter.ConvertTo(
                    value,
                    typeof(T),
                    new ColumnMap(column - 1, Name),
                    row,
                    path
                );
        }
        catch (DataKitException ex)
        {
            throw new DataKitException(
                ex.ErrorCode,
                $"工作表“{Name}”第 {row} 行第 {column} 列无法转换为 {typeof(T).Name}。",
                ex,
                path,
                new DataErrorLocation(row, column, sheetName: Name)
            );
        }
    }

    /// <summary>
    /// 写入标量，null 和空字符串清除单元格，保留纯空格文本
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <param name="value">有限数值、文本、布尔、日期、已定义枚举或 Guid</param>
    public void SetValue(int row, int column, object? value)
    {
        Validate(row, column);
        if (value is null or "")
        {
            WriteTemplateCell?.Invoke(row, column, null);
            cells.Remove((row, column));
            return;
        }
        ValidateValue(value);
        WriteTemplateCell?.Invoke(row, column, ExportValue(value));
        cells[(row, column)] = value;
    }

    /// <summary>
    /// 对快照与逐行输出执行相同的标量检查
    /// </summary>
    /// <param name="value">非空单元格值</param>
    internal static void ValidateValue(object value)
    {
        switch (value)
        {
            case string text when text.Length <= 32767:
                XmlConvert.VerifyXmlChars(text);
                break;
            case bool
            or byte
            or sbyte
            or short
            or ushort
            or int
            or uint
            or long
            or ulong
            or decimal
            or DateTime
            or Guid:
                break;
            case double d when !double.IsInfinity(d) && !double.IsNaN(d):
                break;
            case float f when !float.IsInfinity(f) && !float.IsNaN(f):
                break;
            case Enum item when Enum.IsDefined(item.GetType(), item):
                break;
            default:
                throw new ArgumentException(
                    "不支持该单元格值或文本超过 32767 个字符。",
                    nameof(value)
                );
        }
    }

    /// <summary>
    /// 按 Excel 数值精度选择写入表示，精确值和长编号使用文本
    /// </summary>
    /// <param name="value">原始标量</param>
    /// <returns>导出引擎可识别的标量</returns>
    internal static object? ExportValue(object? value)
    {
        return value switch
        {
            Guid or Enum => value.ToString(),
            decimal or long or ulong => Convert.ToString(value, CultureInfo.InvariantCulture),
            DateTime date
                when date < new DateTime(1900, 3, 1)
                    || date.Kind != DateTimeKind.Unspecified
                    || date.Ticks % TimeSpan.TicksPerMillisecond != 0 => date.ToString(
                "O",
                CultureInfo.InvariantCulture
            ),
            float single
                when !float.TryParse(
                    single.ToString("G7", CultureInfo.InvariantCulture),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var roundedSingle
                )
                    || roundedSingle != single => single.ToString(
                "G9",
                CultureInfo.InvariantCulture
            ),
            double number
                when !double.TryParse(
                    number.ToString("G15", CultureInfo.InvariantCulture),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var rounded
                )
                    || rounded != number => number.ToString("G17", CultureInfo.InvariantCulture),
            _ => value,
        };
    }
    #endregion

    #region 空白判断
    /// <summary>
    /// 判断指定位置是否无值
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    /// <returns>无值时为真</returns>
    public bool IsCellEmpty(int row, int column) => GetValue(row, column) == null;

    /// <summary>
    /// 检查整行是否无值
    /// </summary>
    /// <param name="row">行号</param>
    /// <returns>无值时为真</returns>
    public bool IsRowEmpty(int row)
    {
        Validate(row, 1);
        return !cells.Keys.Any(k => k.Row == row);
    }

    /// <summary>
    /// 检查整列是否无值
    /// </summary>
    /// <param name="column">列号</param>
    /// <returns>无值时为真</returns>
    public bool IsColumnEmpty(int column)
    {
        Validate(1, column);
        return !cells.Keys.Any(k => k.Column == column);
    }

    /// <summary>
    /// 限制坐标在 xlsx 可表示范围内
    /// </summary>
    /// <param name="row">行号</param>
    /// <param name="column">列号</param>
    internal static void Validate(int row, int column)
    {
        if (row < 1 || row > 1048576)
            throw new ArgumentOutOfRangeException(nameof(row));
        if (column < 1 || column > 16384)
            throw new ArgumentOutOfRangeException(nameof(column));
    }
    #endregion
}
