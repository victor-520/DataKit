using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using DataKit.Core;

namespace DataKit.Excel;

/// <remarks>区域读写使用从 1 开始的行列坐标，列映射索引从 0 开始</remarks>
public sealed partial class ExcelWorksheet
{
    #region 区域导入
    /// <summary>
    /// 读取指定范围内的对象列表，转换失败时报告实际坐标
    /// </summary>
    /// <typeparam name="T">具有公开无参构造的记录类型</typeparam>
    /// <param name="options">默认从 A1 按标题读取</param>
    /// <returns>按行号排列的记录</returns>
    public List<T> ReadList<T>(ExcelMapOptions? options = null)
        where T : new()
    {
        var result = new List<T>();
        ReadRange(typeof(T), options ?? new(), null, () => new T()!, item => result.Add((T)item));
        return result;
    }

    /// <summary>
    /// 按可选结构读取表格，默认使用对象列和数据库空值
    /// </summary>
    /// <param name="options">默认从 A1 按标题读取</param>
    /// <param name="schema">仅复制结构，不修改原表</param>
    /// <returns>新数据表，由调用方释放</returns>
    public DataTable ReadTable(ExcelMapOptions? options = null, DataTable? schema = null)
    {
        var table =
            schema?.Clone() ?? new DataTable(Name) { Locale = CultureInfo.InvariantCulture };
        try
        {
            ReadRange(
                typeof(DataRow),
                options ?? new(),
                table,
                () => table.NewRow(),
                item => table.Rows.Add((DataRow)item)
            );
            return table;
        }
        catch
        {
            table.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 只访问指定范围内的已有行，按实际位置绑定标题
    /// </summary>
    /// <param name="type">记录类型</param>
    /// <param name="options">范围选项</param>
    /// <param name="table">可选结果表</param>
    /// <param name="create">记录工厂</param>
    /// <param name="add">接收非空记录</param>
    private void ReadRange(
        Type type,
        ExcelMapOptions options,
        DataTable? table,
        Func<object> create,
        Action<object> add
    )
    {
        options.Validate();
        var range = UsedRange;
        int lastRow = Math.Min(options.EndRow ?? 1048576, range?.LastRow ?? 0);
        if (lastRow < options.StartRow)
            return;
        int last =
            options.EndColumn
            ?? (
                !options.HasHeader
                && (table == null || table.Columns.Count > 0 || options.Columns != null)
                    ? 16384
                    : range!.Value.LastColumn
            );
        var layout = new ExcelLayout(
            type,
            options,
            Name,
            path,
            table,
            c => GetValue(options.StartRow, c),
            last
        );
        for (int row = options.StartRow + (options.HasHeader ? 1 : 0); row <= lastRow; row++)
        {
            var item = layout.Read(row, c => GetValue(row, c), create);
            if (item != null)
                add(item);
        }
    }
    #endregion

    #region 区域导出
    /// <summary>
    /// 逐行写入或追加对象，保留范围外的值，失败前已写入的行保留
    /// </summary>
    /// <typeparam name="T">公开属性所属类型</typeparam>
    /// <param name="rows">源记录，不能含空引用</param>
    /// <param name="options">关闭表头可从指定坐标直接更新数据</param>
    /// <param name="append">校验已有表头后追加到映射列末尾</param>
    public void WriteRows<T>(
        IEnumerable<T> rows,
        ExcelMapOptions? options = null,
        bool append = false
    ) =>
        WriteRange(
            typeof(T),
            rows ?? throw new ArgumentNullException(nameof(rows)),
            null,
            options ?? new(),
            append
        );

    /// <summary>
    /// 逐行写入数据表，数据库空值清除对应单元格
    /// </summary>
    /// <param name="table">源表</param>
    /// <param name="options">默认从 A1 写入标题和数据</param>
    /// <param name="append">是否追加到映射列末尾</param>
    public void WriteTable(DataTable table, ExcelMapOptions? options = null, bool append = false) =>
        WriteRange(
            typeof(DataRow),
            table?.Rows ?? throw new ArgumentNullException(nameof(table)),
            table,
            options ?? new(),
            append
        );

    /// <summary>
    /// 限制追加搜索范围并校验已有标题的顺序
    /// </summary>
    /// <param name="type">记录类型</param>
    /// <param name="rows">记录序列</param>
    /// <param name="table">可选源表</param>
    /// <param name="options">目标范围</param>
    /// <param name="append">是否追加</param>
    private void WriteRange(
        Type type,
        IEnumerable rows,
        DataTable? table,
        ExcelMapOptions options,
        bool append
    )
    {
        var layout = new ExcelLayout(type, options, Name, path, table);
        int row = options.StartRow;
        int start = options.StartColumn;
        int end = options.EndRow ?? 1048576;
        if (append)
        {
            var last = cells
                .Keys.Where(k =>
                    k.Row >= options.StartRow
                    && k.Row <= end
                    && k.Column >= start
                    && k.Column < start + layout.Maps.Length
                )
                .Select(k => k.Row)
                .DefaultIfEmpty(row - 1)
                .Max();
            row = last + 1;
        }
        if (options.HasHeader)
        {
            foreach (var map in layout.Maps)
            {
                int col = start + map.Index;
                if (row == options.StartRow)
                    SetValue(row, col, map.Header);
                else if (!Equals(GetValue(options.StartRow, col), map.Header))
                    throw new DataKitException(
                        DataErrorCode.ColumnMismatch,
                        "追加时标题顺序不一致。",
                        filePath: path,
                        location: new DataErrorLocation(
                            options.StartRow,
                            col,
                            map.Header,
                            Name,
                            map.MemberName
                        )
                    );
            }
            if (row == options.StartRow)
                row++;
        }
        foreach (var item in rows)
        {
            if (row > end)
                throw new ArgumentOutOfRangeException(nameof(options), "写入行超出目标范围。");
            var values = layout.Write(
                row,
                item ?? throw new ArgumentException("记录不能为空。", nameof(rows))
            );
            for (int i = 0; i < values.Length; i++)
                SetValue(row, start + i, values[i]);
            row++;
        }
    }
    #endregion
}
