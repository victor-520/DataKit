using System;

namespace DataKit.Core;

/// <summary>
/// 携带错误分类、来源和原始异常的数据处理异常
/// </summary>
public sealed class DataKitException : Exception
{
    #region Prop
    /// <summary>
    /// 可供调用方判断的错误分类
    /// </summary>
    public DataErrorCode ErrorCode { get; }

    /// <summary>
    /// 已知的数据位置，无法定位时为空
    /// </summary>
    public DataErrorLocation? Location { get; }

    /// <summary>
    /// 来源文件路径，流或内存输入可为空
    /// </summary>
    public string? FilePath { get; }
    #endregion


    #region Ctor
    /// <summary>
    /// 创建数据异常并保留原始异常链
    /// </summary>
    /// <param name="errorCode">数据错误分类</param>
    /// <param name="message">面向调用方的错误说明，避免包含原始数据</param>
    /// <param name="innerException">原始异常，可为空</param>
    /// <param name="filePath">来源文件路径，可为空</param>
    /// <param name="location">已知位置，可为空</param>
    /// <exception cref="ArgumentNullException">错误说明为 null</exception>
    public DataKitException(
        DataErrorCode errorCode,
        string message,
        Exception? innerException = null,
        string? filePath = null,
        DataErrorLocation? location = null
    )
        : base(message ?? throw new ArgumentNullException(nameof(message)), innerException)
    {
        ErrorCode = errorCode;
        FilePath = filePath;
        Location = location;
    }
    #endregion
}
