using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using DataKit.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace DataKit.Json;

/// <summary>
/// 隔离全局设置，按单次操作创建序列化器
/// </summary>
internal static class JsonCodec
{
    #region Field
    /// <summary>
    /// 按实际合同区分需要数组包装的集合与普通字典
    /// </summary>
    private static readonly DefaultContractResolver Contracts = new();

    /// <summary>
    /// 复用属性契约缓存，保留显式名称和字典键
    /// </summary>
    private static readonly DefaultContractResolver CamelResolver = new()
    {
        NamingStrategy = new CamelCaseNamingStrategy(),
    };
    #endregion


    #region 文本转换
    /// <summary>
    /// 将对象写为单个 JSON 值，仅按显式策略输出历史类型映射
    /// </summary>
    /// <typeparam name="T">源类型</typeparam>
    /// <param name="value">源值</param>
    /// <param name="options">转换策略</param>
    /// <param name="path">错误来源路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>完整 JSON 文本</returns>
    internal static string Encode<T>(
        T value,
        JsonOptions? options,
        string? path,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        options ??= new();
        var serializer = Create(options, false);
        using var buffer = new StringWriter(CultureInfo.InvariantCulture);
        using var writer = new JsonTextWriter(buffer);
        try
        {
            serializer.Serialize(writer, value);
            token.ThrowIfCancellationRequested();
            var json = buffer.ToString();
            if (options.WriteLegacyTypes)
                Validate(
                    json,
                    options,
                    path,
                    token,
                    ((LegacyBinder)serializer.SerializationBinder).Written
                );
            return json;
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            throw new DataKitException(
                DataErrorCode.SerializationFailed,
                "JSON 序列化失败。",
                ex,
                path,
                new DataErrorLocation(memberPath: writer.Path)
            );
        }
    }

    /// <summary>
    /// 先检查整个文档的类型权限，再按目标类型读取原文以保留小数精度
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <param name="json">单个 JSON 值</param>
    /// <param name="options">转换策略</param>
    /// <param name="path">错误来源路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>转换结果或允许的空值</returns>
    internal static T? Decode<T>(
        string json,
        JsonOptions? options,
        string? path,
        CancellationToken token
    )
    {
        if (json == null)
            throw new ArgumentNullException(nameof(json));
        token.ThrowIfCancellationRequested();
        options ??= new();
        if (options.MaxCharacters <= 0)
            throw new ArgumentOutOfRangeException(nameof(options.MaxCharacters));
        if (json.Length > options.MaxCharacters)
            throw new DataKitException(
                DataErrorCode.ResourceLimitExceeded,
                "JSON 输入字符过多。",
                filePath: path
            );
        var serializer = Create(options, true);
        using var reader = new JsonTextReader(new StringReader(json))
        {
            MaxDepth = options.MaxDepth,
            DateParseHandling = DateParseHandling.None,
        };
        bool validated = false;
        try
        {
            Validate(json, options, path, token);
            validated = true;
            var result = serializer.Deserialize<T>(reader);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (JsonReaderException ex)
        {
            throw new DataKitException(
                validated ? DataErrorCode.DeserializationFailed : DataErrorCode.InvalidFormat,
                validated ? "JSON 无法转换为目标类型。" : "JSON 内容无效。",
                ex,
                path,
                validated
                    ? ConversionLocation(json, options.MaxDepth, ex, token)
                    : Location(ex.Path, ex.LineNumber, ex.LinePosition)
            );
        }
        catch (Exception ex)
            when (ex
                    is not DataKitException
                        and not OperationCanceledException
                        and not OutOfMemoryException
            )
        {
            throw new DataKitException(
                DataErrorCode.DeserializationFailed,
                "JSON 无法转换为目标类型。",
                ex,
                path,
                Location(reader.Path, reader.LineNumber, reader.LinePosition)
            );
        }
    }

    /// <summary>
    /// 强类型读取可能在更新数组索引前失败，仅在失败时按原行列查找已通过校验的标记
    /// </summary>
    /// <param name="json">已校验的原文</param>
    /// <param name="maxDepth">与校验阶段相同的深度限制</param>
    /// <param name="error">目标类型读取异常</param>
    /// <param name="token">取消令牌</param>
    /// <returns>匹配标记的位置，未匹配时保留引擎报告的位置</returns>
    private static DataErrorLocation ConversionLocation(
        string json,
        int maxDepth,
        JsonReaderException error,
        CancellationToken token
    )
    {
        using var reader = new JsonTextReader(new StringReader(json))
        {
            MaxDepth = maxDepth,
            DateParseHandling = DateParseHandling.None,
        };
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (
                reader.LineNumber < error.LineNumber
                || reader.LineNumber == error.LineNumber && reader.LinePosition < error.LinePosition
            )
                continue;
            if (reader.LineNumber == error.LineNumber && reader.LinePosition == error.LinePosition)
                return Location(reader.Path, error.LineNumber, error.LinePosition);
            break;
        }
        return Location(error.Path, error.LineNumber, error.LinePosition);
    }

    /// <summary>
    /// 仅传递已知的物理位置
    /// </summary>
    /// <param name="member">节点路径</param>
    /// <param name="line">行号</param>
    /// <param name="column">列号</param>
    /// <returns>可用位置</returns>
    private static DataErrorLocation Location(string? member, int line, int column) =>
        new(
            memberPath: member,
            lineNumber: line > 0 ? line : null,
            columnNumber: column > 0 ? column : null
        );
    #endregion


    #region 类型与格式校验
    /// <summary>
    /// 拒绝未授权元数据，包括未知属性中引擎可能跳过的嵌套类型
    /// </summary>
    /// <param name="json">待检查文本</param>
    /// <param name="options">类型许可与深度上限</param>
    /// <param name="path">来源路径</param>
    /// <param name="token">逐标记检查的取消令牌</param>
    /// <param name="written">写回时按绑定顺序核对名称，拒绝绕开绑定器的元数据</param>
    private static void Validate(
        string json,
        JsonOptions options,
        string? path,
        CancellationToken token,
        Queue<string>? written = null
    )
    {
        using var reader = new JsonTextReader(new StringReader(json))
        {
            MaxDepth = options.MaxDepth,
            DateParseHandling = DateParseHandling.None,
        };
        bool found = false;
        int open = 0;
        bool first = false;
        var wrappers = new Stack<int>();
        bool expectValues = false;
        bool expectArray = false;
        bool expectEnd = false;
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (reader.TokenType == JsonToken.Comment)
                continue;
            found = true;
            if (
                expectValues
                    && (
                        reader.TokenType != JsonToken.PropertyName
                        || (string?)reader.Value != "$values"
                    )
                || expectArray && reader.TokenType != JsonToken.StartArray
                || written != null
                    && first
                    && (
                        reader.TokenType != JsonToken.PropertyName
                        || (string?)reader.Value != "$type"
                    )
                || written != null && reader.TokenType == JsonToken.StartArray && !expectArray
            )
                throw new DataKitException(
                    DataErrorCode.TypeNotAllowed,
                    "历史类型包装不匹配。",
                    filePath: path,
                    location: Location(reader.Path, reader.LineNumber, reader.LinePosition)
                );
            if (expectEnd)
            {
                if (reader.TokenType != JsonToken.EndObject)
                    throw new DataKitException(
                        DataErrorCode.TypeNotAllowed,
                        "集合包装含额外属性。",
                        filePath: path
                    );
                wrappers.Pop();
            }
            expectEnd =
                reader.TokenType == JsonToken.EndArray
                && wrappers.Count > 0
                && reader.Depth == wrappers.Peek();
            expectArray = false;
            if (reader.TokenType is JsonToken.StartArray or JsonToken.StartObject)
                open++;
            if (reader.TokenType is JsonToken.EndArray or JsonToken.EndObject)
                open--;
            if (reader.TokenType is JsonToken.Undefined or JsonToken.StartConstructor)
                throw new DataKitException(
                    DataErrorCode.InvalidFormat,
                    "不支持此 JSON 表达式。",
                    filePath: path,
                    location: Location(reader.Path, reader.LineNumber, reader.LinePosition)
                );
            if (reader.TokenType == JsonToken.PropertyName)
            {
                var name = (string)reader.Value!;
                if (
                    name == "$type"
                    && first
                    && reader.Read()
                    && reader.TokenType == JsonToken.String
                    && options.LegacyTypes.TryGetValue((string)reader.Value!, out var type)
                    && (
                        written == null
                        || written.Count > 0 && written.Dequeue() == (string)reader.Value!
                    )
                )
                {
                    first = false;
                    expectValues = Contracts.ResolveContract(type) is JsonArrayContract;
                    if (expectValues)
                        wrappers.Push(reader.Depth);
                    continue;
                }
                if (expectValues)
                {
                    expectValues = false;
                    expectArray = true;
                    continue;
                }
                if (name is "$type" or "$id" or "$ref" or "$value" || name == "$values")
                    throw new DataKitException(
                        DataErrorCode.TypeNotAllowed,
                        "未授权的 JSON 元数据。",
                        filePath: path,
                        location: Location(reader.Path, reader.LineNumber, reader.LinePosition)
                    );
            }
            first = reader.TokenType == JsonToken.StartObject;
        }
        if (!found || open != 0 || written?.Count > 0)
            throw new DataKitException(
                DataErrorCode.InvalidFormat,
                "需要完整的 JSON 值。",
                filePath: path,
                location: Location(reader.Path, reader.LineNumber, reader.LinePosition)
            );
    }

    /// <summary>
    /// 读写分别启用受限绑定，保留历史程序集版本
    /// </summary>
    /// <param name="options">当前操作的策略</param>
    /// <param name="reading">是否读取</param>
    /// <returns>独立引擎实例</returns>
    private static JsonSerializer Create(JsonOptions options, bool reading)
    {
        if (options.MaxDepth <= 0)
            throw new ArgumentOutOfRangeException(nameof(options.MaxDepth));
        var serializer = new JsonSerializer
        {
            SerializationBinder = new LegacyBinder(options),
            TypeNameHandling = reading
                ? options.LegacyTypes.Count > 0
                    ? TypeNameHandling.Auto
                    : TypeNameHandling.None
                : options.WriteLegacyTypes
                    ? TypeNameHandling.Objects | TypeNameHandling.Arrays
                    : TypeNameHandling.None,
            TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Full,
            MaxDepth = options.MaxDepth,
            CheckAdditionalContent = true,
            DateParseHandling = DateParseHandling.None,
            FloatParseHandling = options.FloatAsDecimal
                ? FloatParseHandling.Decimal
                : FloatParseHandling.Double,
            Formatting = options.Indented ? Formatting.Indented : Formatting.None,
            NullValueHandling = options.IgnoreNulls
                ? NullValueHandling.Ignore
                : NullValueHandling.Include,
            MissingMemberHandling = options.RejectUnknownProperties
                ? MissingMemberHandling.Error
                : MissingMemberHandling.Ignore,
        };
        if (options.DateFormat != null)
            serializer.DateFormatString = options.DateFormat;
        if (options.CamelCase)
            serializer.ContractResolver = CamelResolver;
        foreach (var converter in options.Converters)
            serializer.Converters.Add(converter);
        if (options.EnumAsString)
            serializer.Converters.Add(new StringEnumConverter());
        return serializer;
    }
    #endregion


    #region 嵌套类型
    /// <summary>
    /// 只查调用方映射，禁止动态加载程序集
    /// </summary>
    /// <param name="options">显式类型许可</param>
    private sealed class LegacyBinder(JsonOptions options) : ISerializationBinder
    {
        #region Prop
        /// <summary>
        /// 本次输出中实际经过类型授权的名称
        /// </summary>
        internal Queue<string> Written { get; } = new();
        #endregion

        #region Override ISerializationBinder
        /// <inheritdoc />
        public Type BindToType(string? assemblyName, string typeName)
        {
            var key = assemblyName == null ? typeName : typeName + ", " + assemblyName;
            return options.LegacyTypes.TryGetValue(key, out var type)
                ? type
                : throw new JsonSerializationException("未登记的类型。");
        }

        /// <inheritdoc />
        public void BindToName(Type serializedType, out string? assemblyName, out string? typeName)
        {
            if (
                !options.WriteLegacyTypes
                || !options.WriteNames.TryGetValue(serializedType, out var name)
            )
                throw new JsonSerializationException("未登记写入类型。");
            assemblyName = null;
            typeName = name;
            Written.Enqueue(name);
        }
        #endregion
    }
    #endregion
}
