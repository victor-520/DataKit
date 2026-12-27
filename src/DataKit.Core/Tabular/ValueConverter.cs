using System;
using System.Globalization;

namespace DataKit.Core.Tabular;

/// <summary>
/// 按列共享标量转换规则，不依赖当前线程文化
/// </summary>
internal static class ValueConverter
{
    #region 字段转换
    /// <summary>
    /// 将数据库值或文本转换为目标类型，空字符串只对可空值类型视为空值
    /// </summary>
    /// <param name="value">原始字段</param>
    /// <param name="targetType">目标类型</param>
    /// <param name="column">列定义</param>
    /// <param name="rowNumber">从 1 开始的记录号</param>
    /// <param name="filePath">可选来源路径</param>
    /// <param name="culture">默认使用固定区域性</param>
    /// <returns>转换结果或允许的空值</returns>
    /// <exception cref="DataKitException">字段格式、类型或范围错误</exception>
    internal static object? ConvertTo(
        object? value,
        Type targetType,
        ColumnMap column,
        long? rowNumber = null,
        string? filePath = null,
        CultureInfo? culture = null
    )
    {
        if (targetType == null)
            throw new ArgumentNullException(nameof(targetType));
        if (column == null)
            throw new ArgumentNullException(nameof(column));
        if (rowNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(rowNumber));
        var underlying = Nullable.GetUnderlyingType(targetType);
        var type = underlying ?? targetType;
        culture ??= CultureInfo.InvariantCulture;
        try
        {
            if (value is null or DBNull || (value is "" && underlying != null))
            {
                if (underlying != null || !type.IsValueType)
                    return null;
                throw new InvalidCastException("目标类型不允许空值。");
            }
            if (type.IsInstanceOfType(value))
                return value;
            if (type == typeof(string))
                return Format(value, column.Format, culture);
            if (value is string text)
            {
                if (type == typeof(Guid))
                    return Guid.ParseExact(text, column.Format ?? "D");
                if (type == typeof(DateTime))
                    return DateTime.ParseExact(
                        text,
                        column.Format ?? "O",
                        culture,
                        DateTimeStyles.RoundtripKind
                    );
                if (type == typeof(DateTimeOffset))
                    return DateTimeOffset.ParseExact(
                        text,
                        column.Format ?? "O",
                        culture,
                        DateTimeStyles.None
                    );
                if (type == typeof(TimeSpan))
                    return TimeSpan.ParseExact(text, column.Format ?? "c", culture);
                if (type.IsEnum)
                {
                    if (!Enum.IsDefined(type, text))
                        throw new FormatException("需要已定义的枚举名称。");
                    return Enum.Parse(type, text);
                }
                if (type == typeof(decimal))
                    return decimal.Parse(text, NumberStyles.Float, culture);
                if (type == typeof(double) || type == typeof(float))
                {
                    object number =
                        type == typeof(float)
                            ? (object)float.Parse(text, NumberStyles.Float, culture)
                            : double.Parse(text, NumberStyles.Float, culture);
                    if (
                        double.IsInfinity(Convert.ToDouble(number, culture))
                        && text.Trim() != culture.NumberFormat.PositiveInfinitySymbol
                        && text.Trim() != culture.NumberFormat.NegativeInfinitySymbol
                    )
                        throw new OverflowException("浮点值超出范围。");
                    return number;
                }
            }
            return Convert.ChangeType(value, type, culture);
        }
        catch (Exception ex)
            when (ex
                    is FormatException
                        or OverflowException
                        or InvalidCastException
                        or ArgumentException
            )
        {
            var location = new DataErrorLocation(
                rowNumber,
                checked(column.Index + 1),
                column.Header,
                memberPath: column.MemberName
            );
            throw new DataKitException(
                DataErrorCode.ConversionFailed,
                $"列“{column.Header}”无法转换为 {type.Name}。",
                ex,
                filePath,
                location
            );
        }
    }

    /// <summary>
    /// 生成可往返的标量文本，保留显式格式
    /// </summary>
    /// <param name="value">非空字段</param>
    /// <param name="format">可选格式</param>
    /// <param name="culture">输出区域性</param>
    /// <returns>标量文本</returns>
    private static string Format(object value, string? format, CultureInfo culture)
    {
        if (value is bool flag)
            return flag ? "true" : "false";
        if (value is Enum item)
            return Enum.GetName(item.GetType(), item)
                ?? throw new FormatException("缺少枚举名称。");
        format ??= value switch
        {
            double => "G17",
            float => "G9",
            DateTime or DateTimeOffset => "O",
            TimeSpan => "c",
            Guid => "D",
            _ => null,
        };
        return value is IFormattable scalar
            ? scalar.ToString(format, culture)
            : Convert.ToString(value, culture)!;
    }
    #endregion
}
