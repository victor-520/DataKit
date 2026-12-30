using System;
using System.Collections.Generic;
using DataKit.Core.IO;
using DataKit.Core.Text;
using Newtonsoft.Json;

namespace DataKit.Json;

/// <summary>
/// JSON 映射与保存策略，操作期间请勿修改
/// </summary>
public sealed class JsonOptions
{
    #region Prop
    /// <summary>
    /// 按层级缩进，默认紧凑输出
    /// </summary>
    public bool Indented { get; set; }

    /// <summary>
    /// 将未显式命名的属性转为小驼峰，保留字典键
    /// </summary>
    public bool CamelCase { get; set; }

    /// <summary>
    /// 写入时省略空属性，读取时跳过属性的显式 null
    /// </summary>
    public bool IgnoreNulls { get; set; }

    /// <summary>
    /// 未映射的对象属性是否引发错误，默认忽略
    /// </summary>
    public bool RejectUnknownProperties { get; set; }

    /// <summary>
    /// 枚举按名称输出，默认按数值输出
    /// </summary>
    public bool EnumAsString { get; set; }

    /// <summary>
    /// 日期读写格式，默认采用 ISO 8601
    /// </summary>
    public string? DateFormat { get; set; }

    /// <summary>
    /// 无明确目标类型的浮点数按 decimal 解析，超出范围时报错
    /// </summary>
    public bool FloatAsDecimal { get; set; }

    /// <summary>
    /// 读取与受控写回校验允许的最大嵌套深度，必须为正数
    /// </summary>
    public int MaxDepth { get; set; } = 64;

    /// <summary>
    /// 输出已登记对象和集合的首个历史名称，默认只读映射
    /// </summary>
    public bool WriteLegacyTypes { get; set; }

    /// <summary>
    /// 输入文本的 UTF-16 代码单元上限，默认不限；流另限制为上限的四倍加四字节
    /// </summary>
    public int? MaxCharacters { get; set; }

    /// <summary>
    /// 文件和流的字节编码，默认写入无标记 UTF-8
    /// </summary>
    public TextEncodingOptions Encoding { get; set; } = new();

    /// <summary>
    /// 文件保存模式，默认安全替换
    /// </summary>
    public FileSaveOptions Save { get; set; } = new();

    /// <summary>
    /// 读取历史数据的精确名称映射
    /// </summary>
    internal Dictionary<string, Type> LegacyTypes { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 由登记顺序确定的唯一写回名称
    /// </summary>
    internal Dictionary<Type, string> WriteNames { get; } = new();

    /// <summary>
    /// 用户转换器按登记顺序匹配
    /// </summary>
    internal List<JsonConverter> Converters { get; } = new();
    #endregion


    #region 历史类型授权
    /// <summary>
    /// 将一个历史类型名限定到受信任的具体类型，仅对当前配置生效
    /// </summary>
    /// <typeparam name="T">允许构造的目标类型</typeparam>
    /// <param name="name">完整 $type 值或别名，区分大小写。同类型首个名称用于受控写回</param>
    /// <exception cref="ArgumentException">名称为空、重复或类型不可实例化</exception>
    public void AllowLegacyType<T>(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || typeof(T).IsAbstract || typeof(T).IsInterface)
            throw new ArgumentException("请指定完整名称和具体类型。", nameof(name));
        // 与绑定器重组的外层分隔符一致，泛型参数内的逗号属于原名。
        int depth = 0;
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] == '[')
                depth++;
            else if (name[i] == ']')
                depth--;
            else if (name[i] == ',' && depth == 0)
            {
                if (
                    i == 0
                    || char.IsWhiteSpace(name[i - 1])
                    || i + 2 >= name.Length
                    || name[i + 1] != ' '
                    || char.IsWhiteSpace(name[i + 2])
                )
                    throw new ArgumentException("程序集名前需要逗号和一个空格。", nameof(name));
                break;
            }
            if (depth < 0)
                break;
        }
        if (name != name.Trim() || depth != 0)
            throw new ArgumentException("历史名称首尾空白或括号不匹配。", nameof(name));
        LegacyTypes.Add(name, typeof(T));
        if (!WriteNames.ContainsKey(typeof(T)))
            WriteNames.Add(typeof(T), name);
    }
    #endregion


    #region 自定义转换
    /// <summary>
    /// 为指定类型登记双向 JSON 字符串转换，空引用保留为 null
    /// </summary>
    /// <typeparam name="T">精确匹配的类型</typeparam>
    /// <param name="format">生成未加 JSON 引号的文本</param>
    /// <param name="parse">从字符串还原对象</param>
    public void AddStringConverter<T>(Func<T, string> format, Func<string, T> parse)
    {
        if (format == null)
            throw new ArgumentNullException(nameof(format));
        if (parse == null)
            throw new ArgumentNullException(nameof(parse));
        Converters.Add(new TextConverter<T>(format, parse));
    }
    #endregion


    #region 嵌套类型
    /// <summary>
    /// 在引擎与调用方的文本转换函数之间传递标量
    /// </summary>
    /// <typeparam name="T">被转换的类型</typeparam>
    /// <param name="format">文本输出函数</param>
    /// <param name="parse">文本解析函数</param>
    private sealed class TextConverter<T>(Func<T, string> format, Func<string, T> parse)
        : JsonConverter
    {
        #region Override JsonConverter
        /// <inheritdoc />
        public override bool CanConvert(Type objectType) =>
            objectType == typeof(T) || Nullable.GetUnderlyingType(objectType) == typeof(T);

        /// <inheritdoc />
        public override void WriteJson(
            JsonWriter writer,
            object? value,
            JsonSerializer serializer
        ) => writer.WriteValue(value == null ? null : format((T)value));

        /// <inheritdoc />
        public override object? ReadJson(
            JsonReader reader,
            Type objectType,
            object? existingValue,
            JsonSerializer serializer
        )
        {
            if (
                reader.TokenType == JsonToken.Null
                && (!objectType.IsValueType || Nullable.GetUnderlyingType(objectType) != null)
            )
                return null;
            if (reader.TokenType != JsonToken.String)
                throw new JsonSerializationException("需要字符串。");
            return parse((string)reader.Value!);
        }
        #endregion
    }
    #endregion
}
