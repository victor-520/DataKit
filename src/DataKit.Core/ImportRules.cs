using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using DataKit.Core.Tabular;

namespace DataKit.Core;

/// <summary>
/// 按注册顺序执行的导入规则，可在多次验证之间复用
/// </summary>
/// <typeparam name="T">导入记录类型</typeparam>
public sealed class ImportRules<T>
{
    #region Field
    /// <summary>
    /// 每次运行重新创建规则实例，隔离唯一键集合
    /// </summary>
    internal readonly List<Func<Rule>> Factories = new();
    #endregion


    #region 注册规则
    /// <summary>
    /// 注册字段选择器和断言，成员路径用于关联源列，断言返回假时记录指定说明
    /// </summary>
    /// <typeparam name="V">待检查的值类型</typeparam>
    /// <param name="member">对象成员路径</param>
    /// <param name="select">字段选择器</param>
    /// <param name="test">返回真表示通过的断言</param>
    /// <param name="message">不含敏感数据的错误说明</param>
    /// <returns>当前规则集</returns>
    public ImportRules<T> Field<V>(
        string member,
        Func<T, V> select,
        Func<V, bool> test,
        string message
    )
    {
        if (string.IsNullOrWhiteSpace(member))
            throw new ArgumentException("需要成员路径。", nameof(member));
        if (select == null)
            throw new ArgumentNullException(nameof(select));
        if (test == null)
            throw new ArgumentNullException(nameof(test));
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("需要错误说明。", nameof(message));
        Factories.Add(() =>
            new Rule(
                member,
                typeof(V),
                item => select(item),
                v => test((V)v!),
                message,
                DataErrorCode.ValidationFailed
            )
        );
        return this;
    }

    /// <summary>
    /// 用共享标量转换器验证表格或对象字段，不改动源值
    /// </summary>
    /// <typeparam name="V">转换目标类型</typeparam>
    /// <param name="member">对象成员路径</param>
    /// <param name="select">字段选择器</param>
    /// <param name="format">转换格式</param>
    /// <returns>当前规则集</returns>
    public ImportRules<T> Convertible<V>(
        string member,
        Func<T, object?> select,
        string? format = null
    )
    {
        if (select == null)
            throw new ArgumentNullException(nameof(select));
        var map = new ColumnMap(0, member, format: format);
        bool Test(object? raw)
        {
            try
            {
                ValueConverter.ConvertTo(raw, typeof(V), map);
                return true;
            }
            catch (DataKitException ex) when (ex.ErrorCode == DataErrorCode.ConversionFailed)
            {
                return false;
            }
        }
        Factories.Add(() =>
            new Rule(
                member,
                typeof(V),
                select,
                Test,
                "字段转换失败。",
                DataErrorCode.ConversionFailed
            )
        );
        return this;
    }

    /// <summary>
    /// 注册整行或跨字段断言，发生转换错误的记录不执行
    /// </summary>
    /// <param name="test">返回真表示通过的断言</param>
    /// <param name="message">不含敏感数据的错误说明</param>
    /// <returns>当前规则集</returns>
    public ImportRules<T> Row(Func<T, bool> test, string message)
    {
        if (test == null)
            throw new ArgumentNullException(nameof(test));
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("需要错误说明。", nameof(message));
        Factories.Add(() =>
            new Rule(
                null,
                null,
                item => item,
                v => test((T)v!),
                message,
                DataErrorCode.ValidationFailed
            )
        );
        return this;
    }

    /// <summary>
    /// 对可完整转换的记录检查单键或组合键，首个键占位，内存随不同键数增长
    /// </summary>
    /// <typeparam name="K">唯一键类型</typeparam>
    /// <param name="key">单字段或组合键选择器</param>
    /// <param name="member">对象成员路径</param>
    /// <param name="comparer">可选相等比较器</param>
    /// <returns>当前规则集</returns>
    public ImportRules<T> Unique<K>(
        Func<T, K> key,
        string? member = null,
        IEqualityComparer<K>? comparer = null
    )
    {
        if (key == null)
            throw new ArgumentNullException(nameof(key));
        Factories.Add(() =>
        {
            var seen = new HashSet<K>(comparer);
            return new Rule(
                member,
                typeof(K),
                item => key(item),
                v => seen.Add((K)v!),
                "键值重复。",
                DataErrorCode.DuplicateValue
            );
        });
        return this;
    }
    #endregion


    #region 集合校验
    /// <summary>
    /// 逐条验证对象或配置，来源路径仅用于诊断，不打开文件
    /// </summary>
    /// <param name="rows">输入记录序列</param>
    /// <param name="options">校验选项</param>
    /// <param name="filePath">诊断用来源路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>统计、错误及选取的行</returns>
    public ImportResult<T> Validate(
        IEnumerable<T> rows,
        ImportOptions? options = null,
        string? filePath = null,
        CancellationToken token = default
    )
    {
        if (rows == null)
            throw new ArgumentNullException(nameof(rows));
        var run = new ImportRun<T>(this, options, filePath, null, token);
        long index = 0;
        var operation = DataResult.Run(
            () =>
            {
                foreach (var item in rows)
                {
                    run.Begin(++index);
                    run.End(item);
                    if (run.Stopped)
                        break;
                }
            },
            filePath
        );
        return run.Finish(operation);
    }
    #endregion


    #region 嵌套类型
    /// <summary>
    /// 每次扫描使用的选择器和断言
    /// </summary>
    internal sealed class Rule
    {
        #region Prop
        /// <summary>
        /// 关联的输入属性
        /// </summary>
        internal string? Member { get; }

        /// <summary>
        /// 用于诊断的目标类型
        /// </summary>
        internal Type? Target { get; }

        /// <summary>
        /// 提取字段、键或整行
        /// </summary>
        internal Func<T, object?> Select { get; }

        /// <summary>
        /// 判断所选值是否通过
        /// </summary>
        internal Func<object?, bool> Test { get; }

        /// <summary>
        /// 失败说明
        /// </summary>
        internal string Message { get; }

        /// <summary>
        /// 未通过断言时的分类
        /// </summary>
        internal DataErrorCode Code { get; }
        #endregion


        #region Ctor
        /// <summary>
        /// 将规则配置绑定到本次扫描
        /// </summary>
        /// <param name="member">对象成员路径</param>
        /// <param name="target">映射目标类型</param>
        /// <param name="select">字段选择器</param>
        /// <param name="test">返回真表示通过的断言</param>
        /// <param name="message">不含敏感数据的错误说明</param>
        /// <param name="code">错误分类</param>
        internal Rule(
            string? member,
            Type? target,
            Func<T, object?> select,
            Func<object?, bool> test,
            string message,
            DataErrorCode code
        )
        {
            Member = member;
            Target = target;
            Select = select;
            Test = test;
            Message = message;
            Code = code;
        }
        #endregion
    }
    #endregion
}

/// <summary>
/// 供字段断言组合使用的常用检查
/// </summary>
public static class ImportChecks
{
    #region 表格校验
    /// <summary>
    /// 表行按原顺序验证，保留时返回原行引用
    /// </summary>
    /// <param name="table">待校验数据表</param>
    /// <param name="rules">导入规则</param>
    /// <param name="options">校验选项</param>
    /// <param name="token">取消令牌</param>
    /// <returns>表行校验结果</returns>
    public static ImportResult<DataRow> ValidateTable(
        DataTable table,
        ImportRules<DataRow> rules,
        ImportOptions? options = null,
        CancellationToken token = default
    )
    {
        if (table == null)
            throw new ArgumentNullException(nameof(table));
        if (rules == null)
            throw new ArgumentNullException(nameof(rules));
        return rules.Validate(table.Rows.Cast<DataRow>(), options, token: token);
    }

    #endregion


    #region 标量校验
    /// <summary>
    /// 排除空引用、数据库空值和纯空白字符串
    /// </summary>
    /// <param name="value">待检查的值</param>
    /// <returns>存在非空白值时为真</returns>
    public static bool Required(object? value) =>
        value is not (null or DBNull)
        && (value is not string text || !string.IsNullOrWhiteSpace(text));

    /// <summary>
    /// 排除空引用和空串，允许空白
    /// </summary>
    /// <param name="value">待检查的值</param>
    /// <returns>字符串非空时为真</returns>
    public static bool NotEmpty(string? value) => !string.IsNullOrEmpty(value);

    /// <summary>
    /// 检查 UTF-16 长度闭区间，空引用不通过
    /// </summary>
    /// <param name="min">包含在内的下限</param>
    /// <param name="max">包含在内的上限</param>
    /// <returns>长度断言</returns>
    public static Func<string?, bool> Length(int min, int max)
    {
        if (min < 0)
            throw new ArgumentOutOfRangeException(nameof(min));
        var check = Range(min, max);
        return text => text != null && check(text.Length);
    }

    /// <summary>
    /// 整数、小数或日期时间等可比较值的闭区间
    /// </summary>
    /// <typeparam name="V">待检查的值类型</typeparam>
    /// <param name="min">包含在内的下限</param>
    /// <param name="max">包含在内的上限</param>
    /// <returns>范围断言</returns>
    public static Func<V, bool> Range<V>(V min, V max)
        where V : IComparable<V>
    {
        if (min.CompareTo(max) > 0)
            throw new ArgumentException("下限不能超过上限。");
        return value => value.CompareTo(min) >= 0 && value.CompareTo(max) <= 0;
    }

    /// <summary>
    /// 仅接受已声明的枚举值
    /// </summary>
    /// <typeparam name="V">待检查的值类型</typeparam>
    /// <param name="value">待检查的值</param>
    /// <returns>已定义时为真</returns>
    public static bool Defined<V>(V value)
        where V : struct, Enum => Enum.IsDefined(typeof(V), value);

    /// <summary>
    /// 注册时复制允许集合
    /// </summary>
    /// <typeparam name="V">待检查的值类型</typeparam>
    /// <param name="values">允许的值</param>
    /// <param name="comparer">可选相等比较器</param>
    /// <returns>集合成员断言</returns>
    public static Func<V, bool> OneOf<V>(
        IEnumerable<V> values,
        IEqualityComparer<V>? comparer = null
    ) => new HashSet<V>(values, comparer).Contains;

    /// <summary>
    /// 默认限制每次匹配为 100 毫秒，不接受无限超时
    /// </summary>
    /// <param name="pattern">正则模式</param>
    /// <param name="timeout">单次匹配的正超时时间</param>
    /// <returns>正则匹配断言</returns>
    public static Func<string?, bool> Matches(string pattern, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromMilliseconds(100);
        if (limit <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        var regex = new Regex(pattern, RegexOptions.CultureInvariant, limit);
        return text => text != null && regex.IsMatch(text);
    }
    #endregion
}
