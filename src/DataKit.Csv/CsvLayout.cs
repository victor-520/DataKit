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
    /// 反射成员按映射顺序缓存
    /// </summary>
    private readonly PropertyInfo?[] properties;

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
    internal string[] Titles => maps.Select(m => Protect(m.Header)).ToArray();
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
                : type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(p =>
                        p.GetIndexParameters().Length == 0
                        && (reading ? p.GetSetMethod() : p.GetGetMethod()) != null
                    )
                    .ToArray();
        var names =
            type.IsArray ? options.Headers ?? Array.Empty<string>()
            : table != null ? table.Columns.Cast<DataColumn>().Select(c => c.ColumnName)
            : members.Select(p => p.Name);
        maps =
            options.Columns?.OrderBy(m => m.Index).ToArray()
            ?? names
                .Where(n => !options.Ignore.Contains(n))
                .Select((n, i) => new ColumnMap(i, n))
                .ToArray();
        if (
            maps.Where((m, i) => m.Index != i).Any()
            || maps.Select(m => m.MemberName).Distinct().Count() != maps.Length
        )
            throw new ArgumentException("列索引须从零连续且成员名唯一。");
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
        properties = new PropertyInfo?[maps.Length];
        for (int i = 0; i < maps.Length; i++)
        {
            var name = maps[i].MemberName;
            if (table != null)
            {
                if (!table.Columns.Contains(name))
                    throw new ArgumentException("找不到映射的数据列：" + name);
            }
            else if (!type.IsArray)
                properties[i] =
                    members.SingleOrDefault(p => p.Name == name)
                    ?? throw new ArgumentException("找不到可用的公开属性：" + name);
        }
        Width = maps.Length;
        positions = Enumerable.Range(0, Width).ToArray();
        if (Width > 0)
            CheckTitles(Titles);
        if (options.NullToken != null && Protect(options.NullToken) != options.NullToken)
            throw new ArgumentException("启用公式防护后不能使用危险前缀的空值标记。");
    }
    #endregion

    #region 列校验
    /// <summary>
    /// 检查空标题和重复标题
    /// </summary>
    /// <param name="titles">实际列名称</param>
    private void CheckTitles(string[] titles)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < titles.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(titles[i]))
                throw new DataKitException(
                    DataErrorCode.MissingColumn,
                    "表头不能为空。",
                    filePath: path,
                    location: new(1, i + 1)
                );
            if (!seen.Add(titles[i]))
                throw new DataKitException(
                    DataErrorCode.DuplicateColumn,
                    "表头重复。",
                    filePath: path,
                    location: new(1, i + 1, titles[i])
                );
        }
    }

    /// <summary>
    /// 绑定表头，允许对象忽略额外列
    /// </summary>
    /// <param name="titles">输入标题</param>
    internal void Bind(string[] titles)
    {
        CheckTitles(titles);
        Width = titles.Length;
        if (maps.Length == 0)
        {
            Infer(titles);
            return;
        }
        if (type.IsArray && titles.Length != maps.Length)
            throw new DataKitException(
                DataErrorCode.ColumnMismatch,
                "数组列数不匹配。",
                filePath: path,
                location: new(1)
            );
        var expected = Titles;
        for (int i = 0; i < maps.Length; i++)
        {
            int index = Array.IndexOf(titles, expected[i]);
            if (index < 0)
                throw new DataKitException(
                    DataErrorCode.MissingColumn,
                    "缺少映射列。",
                    filePath: path,
                    location: new(1, columnName: expected[i], memberPath: maps[i].MemberName)
                );
            positions[i] = index;
        }
    }

    /// <summary>
    /// 根据首条记录生成数组或字符串表格列
    /// </summary>
    /// <param name="names">原始名称</param>
    private void Infer(string[] names)
    {
        maps = names
            .Select((n, i) => new ColumnMap(i, n))
            .Where(m => !options.Ignore.Contains(m.MemberName))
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
    internal T Decode<T>(string[] fields, long row)
    {
        object target =
            table != null ? table.NewRow()
            : typeof(T).IsArray ? Array.CreateInstance(type.GetElementType()!, maps.Length)
            : Activator.CreateInstance(typeof(T))!;
        for (int i = 0; i < maps.Length; i++)
        {
            var m = maps[i];
            var index = positions[i];
            var dest =
                table != null ? table.Columns[m.MemberName]!.DataType
                : type.IsArray ? type.GetElementType()!
                : properties[i]!.PropertyType;
            try
            {
                string? text = Unescape(fields[index]);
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
                    properties[i]!.SetValue(target, value);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw Failure(m, index, row, ex);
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
                    : properties[i]!.GetValue(record);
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
            new(row, index + 1, map.Header, memberPath: map.MemberName)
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
