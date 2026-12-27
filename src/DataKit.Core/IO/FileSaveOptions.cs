namespace DataKit.Core.IO;

/// <summary>
/// 目标文件的创建和替换策略
/// </summary>
public enum FileSaveMode
{
    /// <summary>
    /// 仅新建，提交时同名文件已存在则失败
    /// </summary>
    CreateNew,

    /// <summary>
    /// 先写同目录临时文件，成功后替换或新建
    /// </summary>
    SafeReplace,

    /// <summary>
    /// 直接截断或创建，失败时可能留下不完整文件
    /// </summary>
    Overwrite,
}

/// <summary>
/// 文件写入策略，父目录必须已存在
/// </summary>
public sealed class FileSaveOptions
{
    #region Prop
    /// <summary>
    /// 默认安全替换，只有显式选择直接覆盖才会在写入前截断原件
    /// </summary>
    public FileSaveMode Mode { get; set; } = FileSaveMode.SafeReplace;
    #endregion
}
