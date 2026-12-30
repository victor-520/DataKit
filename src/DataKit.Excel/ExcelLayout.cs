using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Reflection;
using DataKit.Core;
using DataKit.Core.Tabular;

namespace DataKit.Excel;

/// <summary>
/// 为一次读写绑定实际列号、属性和目标数据列
/// </summary>
internal sealed class ExcelLayout
{
    #region Field
    /// <summary>
    /// 范围与转换规则
    /// </summary>
    private readonly ExcelMapOptions options;

    /// <summary>
    /// 异常所在工作表
    /// </summary>
    private readonly string sheet;

    /// <summary>
    /// 可用的文件路径
    /// </summary>
    private readonly string? path;

    /// <summary>
    /// 对象属性或表格列的占位符
    /// </summary>
    private readonly PropertyInfo?[] properties;

    /// <summary>
    /// 实际绝对列号，零表示允许缺失
    /// </summary>
    private readonly int[] positions;
    #endregion

    #region Prop
    /// <summary>
    /// 按输出顺序排列的列
    /// </summary>
    internal ColumnMap[] Maps { get; }
    #endregion

    #region Ctor
    /// <summary>
    /// 从表头、已有表结构或公开属性建立绑定
    /// </summary>
    /// <param name="type">记录类型</param>
    /// <param name="options">映射选项</param>
    /// <param name="sheet">表名</param>
    /// <param name="path">源路径或目标路径</param>
    /// <param name="table">表格模式下的源表或目标表</param>
    /// <param name="header">读取时提供首行访问器</param>
    /// <param name="last">读取末列</param>
    internal ExcelLayout(
        Type type,
        ExcelMapOptions options,
        string sheet,
        string? path,
        DataTable? table = null,
        Func<int, object?>? header = null,
        int last = 0
    )
    {
        options.Validate();
        this.options = options;
        this.sheet = sheet;
        this.path = path;
        bool reading = header != null;
        bool inferColumns =
            reading && !options.HasHeader && table?.Columns.Count == 0 && options.Columns == null;
        var titles = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new List<string>();
        if (reading && options.HasHeader)
        {
            for (int col = options.StartColumn; col <= last; col++)
            {
                var name = Convert.ToString(header!(col), CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                if (titles.ContainsKey(name!))
                    throw Error(DataErrorCode.DuplicateColumn, options.StartRow, col, name!, null);
                titles.Add(name!, col);
                names.Add(name!);
            }
        }
        var members =
            table == null ? ColumnBinding.Members(type, reading) : Array.Empty<PropertyInfo>();
        if (table == null)
            names = members.Select(p => p.Name).ToList();
        else if (table.Columns.Count > 0)
            names = table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        else if (inferColumns)
            for (int i = 1; i <= last - options.StartColumn + 1; i++)
            {
                var name = "Column" + i;
                names.Add(name);
                titles.Add(name, options.StartColumn + i - 1);
            }
        Maps = ColumnBinding.Resolve(options.Columns, names, options.Ignore);
        if (Maps.Length == 0 && !(reading && table != null && options.Columns == null))
            throw new ArgumentException("至少需要一列。");
        if (Maps.Select(m => m.Header).Distinct().Count() != Maps.Length)
            throw new ArgumentException("配置标题必须唯一。");
        if (!reading && options.HasHeader)
            foreach (var map in Maps)
                ExcelWorksheet.ValidateValue(map.Header);
        if (!reading && Maps.Length > (options.EndColumn ?? 16384) - options.StartColumn + 1)
            throw new ArgumentException("写入列超出目标范围。");
        if (table != null && reading && table.Columns.Count == 0)
            foreach (var map in Maps)
                table.Columns.Add(map.MemberName, typeof(object));
        properties = new PropertyInfo?[Maps.Length];
        positions = new int[Maps.Length];
        foreach (var map in Maps)
        {
            if (table == null)
                properties[map.Index] =
                    members.SingleOrDefault(p => p.Name == map.MemberName)
                    ?? throw new ArgumentException("找不到公开属性：" + map.MemberName);
            else if (!table.Columns.Contains(map.MemberName))
                throw new ArgumentException("找不到数据列：" + map.MemberName);
            var col = options.StartColumn + map.Index;
            if (reading && (options.HasHeader || inferColumns))
            {
                if (!titles.TryGetValue(map.Header, out col) && !options.AllowMissingColumns)
                    throw Error(
                        DataErrorCode.MissingColumn,
                        options.StartRow,
                        null,
                        map.Header,
                        map.MemberName
                    );
            }
            else if (reading && col > last)
            {
                if (!options.AllowMissingColumns)
                    throw Error(
                        DataErrorCode.MissingColumn,
                        options.StartRow,
                        col,
                        map.Header,
                        map.MemberName
                    );
                col = 0;
            }
            positions[map.Index] = col;
        }
    }
    #endregion

    #region 行映射
    /// <summary>
    /// 按实际坐标转换一行，跳过空行时返回空引用
    /// </summary>
    /// <param name="row">工作表行号</param>
    /// <param name="get">当前行按列取值</param>
    /// <param name="create">新建记录</param>
    /// <returns>转换后的对象或数据行</returns>
    internal object? Read(int row, Func<int, object?> get, Func<object> create) =>
        Read<object>(row, get, create, null);

    /// <summary>
    /// 在批量校验时保留同一行中其他字段的转换机会
    /// </summary>
    /// <typeparam name="T">记录类型</typeparam>
    /// <param name="row">工作表行号</param>
    /// <param name="get">按物理列取值</param>
    /// <param name="create">创建新记录</param>
    /// <param name="run">可选校验状态</param>
    /// <returns>映射对象或跳过空行时的空引用</returns>
    internal object? Read<T>(
        int row,
        Func<int, object?> get,
        Func<object> create,
        ImportRun<T>? run
    )
    {
        if (options.SkipEmptyRows)
        {
            bool empty = true;
            foreach (int column in positions)
            {
                if (column > 0 && get(column) is not (null or DBNull or ""))
                {
                    empty = false;
                    break;
                }
            }
            if (empty)
                return null;
        }
        run?.Begin(row);
        var item = create();
        foreach (var map in Maps)
        {
            int col = positions[map.Index];
            if (col == 0)
                continue;
            var raw = run == null ? null : get(col);
            run?.Cell(map, col, raw);
            try
            {
                var value = run == null ? get(col) : raw;
                if (options.Readers.TryGetValue(map.MemberName, out var convert))
                    value = convert(value);
                var property = properties[map.Index];
                var target =
                    property?.PropertyType
                    ?? ((DataRow)item).Table.Columns[map.MemberName]!.DataType;
                value = ValueConverter.ConvertTo(value, target, map, row, path);
                if (property != null)
                    property.SetValue(item, value);
                else
                    ((DataRow)item)[map.MemberName] = value ?? DBNull.Value;
            }
            catch (Exception ex)
                when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                if (run != null)
                {
                    run.Conversion(map, properties[map.Index]!.PropertyType, ex);
                    if (run.Stopped)
                        break;
                    continue;
                }
                throw Error(
                    DataErrorCode.ConversionFailed,
                    row,
                    col,
                    map.Header,
                    map.MemberName,
                    ex
                );
            }
        }
        return item;
    }

    /// <summary>
    /// 预先转换整行，避免单元格失败留下半行数据
    /// </summary>
    /// <param name="row">目标行号</param>
    /// <param name="item">源对象或数据行</param>
    /// <returns>按配置顺序排列的单元格</returns>
    internal object?[] Write(int row, object item)
    {
        var values = new object?[Maps.Length];
        foreach (var map in Maps)
        {
            try
            {
                var property = properties[map.Index];
                var value =
                    property != null ? property.GetValue(item) : ((DataRow)item)[map.MemberName];
                if (value is DBNull)
                    value = null;
                if (options.Writers.TryGetValue(map.MemberName, out var convert))
                    value = convert(value);
                if (map.AsText || map.Format != null || value is DateTimeOffset or TimeSpan)
                    value = ValueConverter.ConvertTo(value, typeof(string), map, row, path);
                if (value is not (null or DBNull or ""))
                {
                    ExcelWorksheet.ValidateValue(value);
                    values[map.Index] = value;
                }
            }
            catch (Exception ex)
                when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                throw Error(
                    DataErrorCode.ConversionFailed,
                    row,
                    positions[map.Index],
                    map.Header,
                    map.MemberName,
                    ex
                );
            }
        }
        return values;
    }

    /// <summary>
    /// 保留工作表坐标和成员名，避免把原值拼入消息
    /// </summary>
    /// <param name="code">错误分类</param>
    /// <param name="row">行号</param>
    /// <param name="col">已知列号</param>
    /// <param name="title">标题</param>
    /// <param name="member">目标字段</param>
    /// <param name="cause">原始异常</param>
    /// <returns>可定位的映射错误</returns>
    private DataKitException Error(
        DataErrorCode code,
        int row,
        int? col,
        string title,
        string? member,
        Exception? cause = null
    ) =>
        new(
            code,
            $"工作表“{sheet}”第 {row} 行，列“{title}”映射失败（{code}）。",
            cause,
            path,
            new DataErrorLocation(row, col, title, sheet, member)
        );
    #endregion
}
