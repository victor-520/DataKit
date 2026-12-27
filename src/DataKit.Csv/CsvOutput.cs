using System;
using System.IO;

namespace DataKit.Csv;

/// <summary>
/// CSV 输出，外部流与文本对象从当前位置使用并始终保持打开
/// </summary>
public sealed class CsvOutput
{
    #region Prop
    /// <summary>
    /// 文件入口的路径
    /// </summary>
    internal string? Path { get; }

    /// <summary>
    /// 调用者提供的字节流
    /// </summary>
    internal Stream? Stream { get; }

    /// <summary>
    /// 调用者提供的文本输出
    /// </summary>
    internal TextWriter? Text { get; }
    #endregion

    #region Ctor
    /// <summary>
    /// 绑定唯一输出来源
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="stream">字节流</param>
    /// <param name="text">文本输出</param>
    private CsvOutput(string? path = null, Stream? stream = null, TextWriter? text = null) =>
        (Path, Stream, Text) = (path, stream, text);
    #endregion

    #region 来源绑定
    /// <summary>
    /// 绑定文件路径
    /// </summary>
    /// <param name="value">输出目标</param>
    /// <returns>CSV 输出描述</returns>
    public static implicit operator CsvOutput(string value) =>
        new(path: value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>
    /// 绑定字节流
    /// </summary>
    /// <param name="value">输出目标</param>
    /// <returns>CSV 输出描述</returns>
    public static implicit operator CsvOutput(Stream value) =>
        new(stream: value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>
    /// 绑定文本对象
    /// </summary>
    /// <param name="value">输出目标</param>
    /// <returns>CSV 输出描述</returns>
    public static implicit operator CsvOutput(TextWriter value) =>
        new(text: value ?? throw new ArgumentNullException(nameof(value)));
    #endregion
}
