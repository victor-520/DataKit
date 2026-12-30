using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using DataKit.Core;
using DataKit.Core.Tabular;

namespace DataKit.Csv;

/// <summary>
/// 一次操作内复用的列绑定，输入按实际标题定位，输出按配置索引排列
/// </summary>
internal sealed class CsvLayout
{
    #region Field
    /// <summary>
    /// 当前格式约定
    /// </summary>
    private readonly CsvOptions options;

    /// <summary>
    /// 诊断使用的文件路径
    /// </summary>
    private readonly string? path;

    /// <summary>
    /// 记录类型
    /// </summary>
    private readonly Type type;

    /// <summary>
    /// 一次导出的属性访问器
    /// </summary>
    private readonly Func<object, object?>[] getters;

    /// <summary>
    /// 一次导入的属性赋值器
    /// </summary>
    private readonly Action<object, object?>[] setters;

    /// <summary>
    /// 导入时的字段类型
    /// </summary>
    private readonly Type[] destinations;

    /// <summary>
    /// 允许按位置选列时由首条数据确定原始宽度
    /// </summary>
    private bool bindPositions;

    /// <summary>
    /// 表格来源或接收表
    /// </summary>
    private readonly DataTable? table;

    /// <summary>
    /// 映射列在原记录中的实际位置
    /// </summary>
    private int[] positions = Array.Empty<int>();

    /// <summary>
    /// 参与转换的目标列
    /// </summary>
    private ColumnMap[] maps;

    /// <summary>
    /// 校验时保留源表头，便于定位别名列
    /// </summary>
    private string[]? inputHeaders;
    #endregion

    #region Prop
    /// <summary>
    /// 使用与空值标记不同的首字符，防止转义后发生碰撞
    /// </summary>
    private string EscapePrefix =>
        options.NullToken?.StartsWith("\\", StringComparison.Ordinal) == true ? "~" : "\\";

    /// <summary>
    /// 原始记录宽度，零表示尚未从首条记录推断
    /// </summary>
    internal int Width { get; private set; }

    /// <summary>
    /// 导出的实际标题，含可选的公式防护
    /// </summary>
    private string[] Titles => maps.Select(m => Protect(m.Header)).ToArray();

    /// <summary>
    /// 普通写入、追加和轮换共用的全部前置记录
    /// </summary>
    internal string[][] Prefix { get; } = Array.Empty<string[]>();

    /// <summary>
    /// 标题比较与成员名称比较相互独立
    /// </summary>
    private StringComparer Comparer =>
        options.IgnoreHeaderCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    #endregion

    #region Ctor
    /// <summary>
    /// 解析显式列或公开属性，保留数组宽度延迟推断能力
    /// </summary>
    /// <param name="type">记录类型</param>
    /// <param name="options">本次选项</param>
    /// <param name="path">文件路径</param>
    /// <param name="reading">是否读取</param>
    /// <param name="table">用于读写的表</param>
    internal CsvLayout(
        Type type,
        CsvOptions options,
        string? path,
        bool reading,
        DataTable? table = null
    )
    {
        options.Validate();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            type = type.GetGenericArguments()[0].MakeArrayType();
        this.type = type;
        this.options = options;
        this.path = path;
        this.table = table;
        if (type.IsArray && type.GetArrayRank() != 1)
            throw new ArgumentException("每条记录必须是一维数组。");
        if (
            type.IsArray && (options.Columns != null || options.Ignore.Count > 0)
            || !type.IsArray && options.Headers != null
        )
            throw new ArgumentException("数组使用 Headers，对象与表格使用 Columns。");
        var members =
            type.IsArray || table != null
                ? Array.Empty<PropertyInfo>()
                : ColumnBinding.Members(type, reading);
        var names =
            type.IsArray ? options.Headers ?? Array.Empty<string>()
            : table != null ? table.Columns.Cast<DataColumn>().Select(c => c.ColumnName)
            : members.Select(p => p.Name);
        maps = ColumnBinding.Resolve(options.Columns, names, options.Ignore);
        if (
            maps.Length == 0
            && !(
                reading && (type.IsArray || table?.Columns.Count == 0) && options.Columns == null
                || type.IsArray && !options.HasHeader && options.Headers == null
            )
        )
            throw new ArgumentException("至少需要一列，带表头的数组输出须指定 Headers。");
        if (table != null && reading && table.Columns.Count == 0)
            foreach (var m in maps)
                table.Columns.Add(m.MemberName);
        getters =
            !reading && table == null && !type.IsArray
                ? new Func<object, object?>[maps.Length]
                : Array.Empty<Func<object, object?>>();
        setters =
            reading && table == null && !type.IsArray
                ? new Action<object, object?>[maps.Length]
                : Array.Empty<Action<object, object?>>();
        destinations = reading ? new Type[maps.Length] : Array.Empty<Type>();
        for (int i = 0; i < maps.Length; i++)
        {
            var name = maps[i].MemberName;
            if (table != null)
            {
                var column =
                    table.Columns[name]
                    ?? throw new ArgumentException("找不到映射的数据列：" + name);
                if (reading)
                    destinations[i] = column.DataType;
            }
            else if (!type.IsArray)
            {
                if (reading)
                {
                    var property =
                        members.SingleOrDefault(p => p.Name == name)
                        ?? throw new ArgumentException("找不到可写属性：" + name);
                    setters[i] = CsvAccess.Setter(property);
                    destinations[i] = property.PropertyType;
                }
                else
                    getters[i] = CsvAccess.Getter(
                        members,
                        name,
                        options.Flatten && options.Columns != null,
                        options.Converters.ContainsKey(name)
                    );
            }
        }
        Width = maps.Length;
        positions = Enumerable.Range(0, Width).ToArray();
        bindPositions =
            reading && !options.HasHeader && maps.Any(m => m.SourceIndex != null || !m.Required);
        var titles = Titles;
        if (Width > 0)
            IndexTitles(titles, false);
        if (!reading)
        {
            var lines = new List<string[]>();
            foreach (var line in options.LeadingRows)
            {
                if (line == null || line.Length == 0 || line.Any(v => v == null))
                    throw new ArgumentException("前置记录必须包含非空引用字段。");
                lines.Add(line.Select(Protect).ToArray());
            }
            if (options.HasHeader)
                lines.Add(titles);
            Prefix = lines.ToArray();
        }
        if (options.NullToken != null && Protect(options.NullToken) != options.NullToken)
            throw new ArgumentException("启用公式防护后不能使用危险前缀的空值标记。");
    }
    #endregion

    #region 列校验
    /// <summary>
    /// 规范化匹配键，保留原始字段
    /// </summary>
    /// <param name="title">原始标题</param>
    /// <returns>匹配用标题</returns>
    private string Key(string title) => options.TrimHeaders ? title.Trim() : title;

    /// <summary>
    /// 输出始终要求标题唯一，读取可保留首个同名位置
    /// </summary>
    /// <param name="titles">一行标题</param>
    /// <param name="input">是否允许使用输入重名策略</param>
    /// <returns>标题到零基物理列号的映射</returns>
    private Dictionary<string, int> IndexTitles(string[] titles, bool input)
    {
        var index = new Dictionary<string, int>(Comparer);
        for (int i = 0; i < titles.Length; i++)
        {
            var name = Key(titles[i]);
            if (string.IsNullOrWhiteSpace(name))
                throw new DataKitException(
                    DataErrorCode.MissingColumn,
                    "表头不能为空。",
                    filePath: path,
                    location: new(options.HeaderRow, i + 1)
                );
            if (index.ContainsKey(name))
            {
                if (input && options.UseFirstDuplicate)
                    continue;
                throw new DataKitException(
                    DataErrorCode.DuplicateColumn,
                    "表头重复。",
                    filePath: path,
                    location: new(options.HeaderRow, i + 1, titles[i])
                );
            }
            index.Add(name, i);
        }
        return index;
    }

    /// <summary>
    /// 动态表按物理顺序推断，数组保留所有位置
    /// </summary>
    /// <param name="titles">文件中的绑定表头</param>
    internal void Bind(string[] titles)
    {
        inputHeaders = titles;
        var index = IndexTitles(titles, true);
        Width = titles.Length;
        if (maps.Length == 0)
        {
            Infer(titles.Select(Key).ToArray(), index);
            return;
        }
        if (type.IsArray && titles.Length != maps.Length)
            throw new DataKitException(
                DataErrorCode.ColumnMismatch,
                "数组列数不匹配。",
                filePath: path,
                location: new(options.HeaderRow)
            );
        Locate(index, options.HeaderRow);
    }

    /// <summary>
    /// 显式位置优先，其次主标题、声明顺序中的第一个可用别名
    /// </summary>
    /// <param name="index">标题索引，无表头时为空</param>
    /// <param name="row">用于错误定位的逻辑行号</param>
    private void Locate(Dictionary<string, int>? index, long row)
    {
        var used = new HashSet<int>();
        for (int i = 0; i < maps.Length; i++)
        {
            var m = maps[i];
            int at = m.SourceIndex ?? m.Index;
            if (index != null && m.SourceIndex == null)
            {
                if (!index.TryGetValue(Key(Protect(m.Header)), out at))
                {
                    at = -1;
                    foreach (var alias in m.Aliases)
                        if (index.TryGetValue(Key(Protect(alias)), out var found))
                        {
                            at = found;
                            break;
                        }
                }
            }
            if (at < 0 || at >= Width)
            {
                if (m.Required)
                    throw new DataKitException(
                        DataErrorCode.MissingColumn,
                        "缺少映射列。",
                        filePath: path,
                        location: new(row, columnName: m.Header, memberPath: m.MemberName)
                    );
                at = -1;
            }
            else if (!used.Add(at))
                throw new DataKitException(
                    DataErrorCode.DuplicateColumn,
                    "多个成员指向同一输入列。",
                    filePath: path,
                    location: new(row, at + 1, m.Header, memberPath: m.MemberName)
                );
            positions[i] = at;
        }
    }

    /// <summary>
    /// 根据首条记录生成数组或字符串表格列
    /// </summary>
    /// <param name="names">原始名称</param>
    /// <param name="index">动态表去重使用的首个位置</param>
    private void Infer(string[] names, Dictionary<string, int>? index = null)
    {
        maps = names
            .Select((n, i) => new ColumnMap(i, n))
            .Where(m =>
                !options.Ignore.Contains(m.MemberName)
                && (table == null || index == null || index[m.MemberName] == m.Index)
            )
            .ToArray();
        positions = maps.Select(m => m.Index).ToArray();
        if (table != null)
            foreach (var m in maps)
                table.Columns.Add(m.MemberName);
    }

    /// <summary>
    /// 校验逻辑行宽度并按需确定无表头列
    /// </summary>
    /// <param name="width">实际宽度</param>
    /// <param name="row">逻辑行号</param>
    internal void CheckWidth(int width, long row)
    {
        if (bindPositions)
        {
            Width = width;
            Locate(null, row);
            bindPositions = false;
        }
        if (Width == 0 && width > 0)
        {
            Width = width;
            Infer(Enumerable.Range(1, width).Select(i => "Column" + i).ToArray());
        }
        if (width == 0 || width != Width)
            throw new DataKitException(
                DataErrorCode.ColumnMismatch,
                "记录列数不一致。",
                filePath: path,
                location: new(row, Math.Min(Width, width) + 1)
            );
    }
    #endregion

    #region 记录转换
    /// <summary>
    /// 将当前行赋给新对象或新表行
    /// </summary>
    /// <typeparam name="T">目标记录</typeparam>
    /// <param name="fields">已解除 CSV 引号的字段</param>
    /// <param name="row">逻辑记录号</param>
    /// <returns>完成转换的记录</returns>
    /// <param name="run">可选的批量校验状态</param>
    internal T Decode<T>(string[] fields, long row, ImportRun<T>? run = null)
    {
        object target =
            table != null ? table.NewRow()
            : typeof(T).IsArray ? Array.CreateInstance(type.GetElementType()!, maps.Length)
            : Activator.CreateInstance(typeof(T))!;
        for (int i = 0; i < maps.Length; i++)
        {
            var m = maps[i];
            var index = positions[i];
            if (index < 0 && m.MissingValue == null)
                continue;
            var dest =
                type.IsArray ? type.GetElementType()!
                : destinations.Length == 0 ? typeof(string)
                : destinations[i];
            run?.Cell(
                m,
                index < 0 ? null : index + 1,
                index < 0 ? null : fields[index],
                index < 0 ? null : inputHeaders?[index]
            );
            try
            {
                string? text = index < 0 ? m.MissingValue : Unescape(fields[index]);
                object? value;
                if (text == null && table != null)
                    value = DBNull.Value;
                else if (
                    text != null
                    && options.Converters.TryGetValue(m.MemberName, out var converter)
                )
                    value = converter.Parse(text, dest, options.Culture);
                else
                    value = ValueConverter.ConvertTo(text, dest, m, row, path, options.Culture);
                if (
                    value == null
                    && dest.IsValueType
                    && Nullable.GetUnderlyingType(dest) == null
                    && table == null
                )
                    throw new InvalidCastException();
                if (target is DataRow data)
                    data[m.MemberName] = value ?? DBNull.Value;
                else if (target is Array array)
                    array.SetValue(value, i);
                else if (type.IsArray)
                    ((IList)target).Add(value);
                else
                    setters[i](target, value);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (run == null)
                    throw Failure(m, index, row, ex);
                run.Conversion(m, dest, ex);
                if (run.Stopped)
                    break;
            }
        }
        if (target is DataRow record)
            table!.Rows.Add(record);
        return (T)target;
    }

    /// <summary>
    /// 获取记录的导出字段，实际引号由 CSV 引擎处理
    /// </summary>
    /// <param name="record">非空记录</param>
    /// <param name="row">逻辑记录号</param>
    /// <returns>导出文本数组</returns>
    internal string[] Encode(object record, long row)
    {
        if (type.IsArray)
            CheckWidth(((IList)record).Count, row);
        var fields = new string[maps.Length];
        for (int i = 0; i < maps.Length; i++)
        {
            var m = maps[i];
            try
            {
                object? value =
                    record is DataRow data ? data[m.MemberName]
                    : type.IsArray ? ((IList)record)[i]
                    : getters[i](record);
                if (
                    options.Flatten
                    && options.Columns != null
                    && table == null
                    && value is IEnumerable and not string
                    && !options.Converters.ContainsKey(m.MemberName)
                )
                    throw new InvalidCastException("集合需要显式转换器。");
                if (value is null or DBNull)
                {
                    fields[i] = options.NullToken ?? "";
                    continue;
                }
                bool custom = options.Converters.TryGetValue(m.MemberName, out var converter);
                var text = custom
                    ? converter!.Format(value, options.Culture)
                    : (string)
                        ValueConverter.ConvertTo(
                            value,
                            typeof(string),
                            m,
                            row,
                            path,
                            options.Culture
                        )!;
                if (
                    custom
                    || value is string or char
                    || m.AsText
                    || m.Format != null
                    || value is not IConvertible
                )
                    text = Protect(text);
                if (
                    options.NullToken != null
                    && (
                        text == options.NullToken
                        || text.StartsWith(EscapePrefix, StringComparison.Ordinal)
                    )
                )
                    text = EscapePrefix + text;
                fields[i] = text;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw Failure(m, i, row, ex);
            }
        }
        return fields;
    }

    /// <summary>
    /// 使用实际 CSV 列号补充转换错误
    /// </summary>
    /// <param name="map">列定义</param>
    /// <param name="index">实际列索引</param>
    /// <param name="row">逻辑记录号</param>
    /// <param name="error">原始错误</param>
    /// <returns>带字段上下文的异常</returns>
    private DataKitException Failure(ColumnMap map, int index, long row, Exception error) =>
        new(
            DataErrorCode.ConversionFailed,
            "字段转换失败。",
            (error as DataKitException)?.InnerException ?? error,
            path,
            new(row, index < 0 ? null : index + 1, map.Header, memberPath: map.MemberName)
        );
    #endregion

    #region 文本转义
    /// <summary>
    /// 恢复空值及字面量
    /// </summary>
    /// <param name="text">原始文本</param>
    /// <returns>字段值或空值</returns>
    private string? Unescape(string text)
    {
        if (options.NullToken == null)
            return text;
        if (text == options.NullToken)
            return null;
        if (
            text.StartsWith(EscapePrefix, StringComparison.Ordinal)
            && (
                text.Substring(1) == options.NullToken
                || text.StartsWith(EscapePrefix + EscapePrefix, StringComparison.Ordinal)
            )
        )
            return text.Substring(1);
        return text;
    }

    /// <summary>
    /// 保护公式前缀并保留原始空白
    /// </summary>
    /// <param name="text">标题或文本</param>
    /// <returns>处理后的导出值</returns>
    private string Protect(string text)
    {
        if (!options.ProtectFormulas || text.Length == 0)
            return text;
        var trimmed = text.TrimStart();
        return
            text[0] is '\t' or '\r' or '\n'
            || trimmed.Length > 0 && "=+-@＝＋－＠".IndexOf(trimmed[0]) >= 0
            ? "'" + text
            : text;
    }
    #endregion
}
