using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DataKit.Core;

/// <summary>
/// 控制一次导入，默认只检查到首错且不保存原值
/// </summary>
public sealed class ImportOptions
{
    #region Prop
    /// <summary>
    /// 为真时继续处理可恢复错误
    /// </summary>
    public bool CollectErrors { get; set; }

    /// <summary>
    /// 为真时保留通过全部规则的对象
    /// </summary>
    public bool KeepValidRows { get; set; }

    /// <summary>
    /// 最多报告的错误条数，必须为正数
    /// </summary>
    public int MaxErrors { get; set; } = 100;

    /// <summary>
    /// 原值格式化或脱敏函数，未设置时不采集
    /// </summary>
    public Func<object, string?>? FormatRawValue { get; set; }

    /// <summary>
    /// 脱敏后保留的 UTF-16 长度上限，零表示关闭
    /// </summary>
    public int MaxRawLength { get; set; } = 128;

    /// <summary>
    /// 每条错误同步通知，异常向调用者传播
    /// </summary>
    public Action<ImportError>? OnError { get; set; }

    /// <summary>
    /// 每处理一条数据报告累计记录数
    /// </summary>
    public IProgress<long>? Progress { get; set; }
    #endregion
}

/// <summary>
/// 单个字段、整行或输入源错误，不携带原始异常
/// </summary>
public sealed class ImportError
{
    #region Prop
    /// <summary>
    /// 沿用公共错误分类
    /// </summary>
    public DataErrorCode ErrorCode { get; }

    /// <summary>
    /// 来源文件，流或对象可能没有路径
    /// </summary>
    public string? FilePath { get; }

    /// <summary>
    /// 可用的行、列、工作表及成员坐标
    /// </summary>
    public DataErrorLocation Location { get; }

    /// <summary>
    /// 经调用方策略处理的原始字段
    /// </summary>
    public string? RawValue { get; }

    /// <summary>
    /// 映射目标或字段选择器的类型
    /// </summary>
    public Type? TargetType { get; }

    /// <summary>
    /// 固定诊断或宿主提供的规则说明
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// 两种文件报告共用固定列序
    /// </summary>
    internal static string[] Headers =>
        new[]
        {
            "ErrorCode",
            "FilePath",
            "SheetName",
            "RowNumber",
            "LineNumber",
            "ColumnNumber",
            "ColumnName",
            "MemberPath",
            "RawValue",
            "TargetType",
            "Message",
        };
    #endregion


    #region Ctor
    /// <summary>
    /// 固化报告所需信息
    /// </summary>
    /// <param name="code">错误分类</param>
    /// <param name="path">文件路径</param>
    /// <param name="location">已知来源坐标</param>
    /// <param name="raw">按策略处理后的文本</param>
    /// <param name="type">目标类型</param>
    /// <param name="message">不含敏感数据的错误说明</param>
    internal ImportError(
        DataErrorCode code,
        string? path,
        DataErrorLocation location,
        string? raw,
        Type? type,
        string message
    )
    {
        ErrorCode = code;
        FilePath = path;
        Location = location;
        RawValue = raw;
        TargetType = type;
        Message = message;
    }

    #endregion


    #region 报告投影
    /// <summary>
    /// 将所有可控字段按文本输出，避免表格工具识别公式
    /// </summary>
    /// <param name="format">自定义说明生成器</param>
    /// <returns>按报告表头排列的文本</returns>
    internal string[] Fields(Func<ImportError, string>? format)
    {
        var l = Location;
        return new[]
        {
            ErrorCode.ToString(),
            FilePath,
            l.SheetName,
            l.RowNumber?.ToString(CultureInfo.InvariantCulture),
            l.LineNumber?.ToString(CultureInfo.InvariantCulture),
            l.ColumnNumber?.ToString(CultureInfo.InvariantCulture),
            l.ColumnName,
            l.MemberPath,
            RawValue,
            TargetType?.FullName,
            format == null ? Message : format(this),
        }
            .Select(Protect)
            .ToArray();
    }

    /// <summary>
    /// 包括全角前缀和前置空白
    /// </summary>
    /// <param name="text">待保护文本</param>
    /// <returns>安全文本</returns>
    private static string Protect(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var trimmed = text!.TrimStart();
        return
            text[0] is '\t' or '\r' or '\n'
            || trimmed.Length > 0 && "=+-@＝＋－＠".IndexOf(trimmed[0]) >= 0
            ? "'" + text
            : text;
    }
    #endregion
}

/// <summary>
/// 一次验证的计数及已处理前缀，取消时抛出异常
/// </summary>
/// <typeparam name="T">导入记录类型</typeparam>
public sealed class ImportResult<T>
{
    #region Prop
    /// <summary>
    /// 文件或枚举操作状态，数据不合规单独记录
    /// </summary>
    public DataResult Operation { get; internal set; } = new(null, null);

    /// <summary>
    /// 已开始校验的数据记录数，不含标题
    /// </summary>
    public long TotalRows { get; internal set; }

    /// <summary>
    /// 通过校验的行数，与是否保存无关
    /// </summary>
    public long ValidCount { get; internal set; }

    /// <summary>
    /// 至少有一条数据错误的行数
    /// </summary>
    public long InvalidCount => TotalRows - ValidCount;

    /// <summary>
    /// 包括终止性输入错误的条数
    /// </summary>
    public int ErrorCount => Errors.Count;

    /// <summary>
    /// 因首错、限额或读取失败而提前停止
    /// </summary>
    public bool IsPartial { get; internal set; }

    /// <summary>
    /// 完整读取且没有错误
    /// </summary>
    public bool IsValid => !IsPartial && ErrorCount == 0;

    /// <summary>
    /// 仅显式开启保留时填充
    /// </summary>
    public IReadOnlyList<T> ValidRows { get; }

    /// <summary>
    /// 按发现顺序排列的有界错误列表
    /// </summary>
    public IReadOnlyList<ImportError> Errors { get; }
    #endregion


    #region Ctor
    /// <summary>
    /// 只读展示本次运行的结果
    /// </summary>
    /// <param name="rows">保留的有效行</param>
    /// <param name="errors">错误记录</param>
    internal ImportResult(List<T> rows, List<ImportError> errors)
    {
        ValidRows = rows.AsReadOnly();
        Errors = errors.AsReadOnly();
    }
    #endregion
}
