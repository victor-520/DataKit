namespace DataKit.Core;

/// <summary>
/// 数据处理错误的稳定分类，文件访问和取消沿用框架异常
/// </summary>
public enum DataErrorCode
{
    /// <summary>
    /// 未分类的数据错误
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// 数据格式无效
    /// </summary>
    InvalidFormat = 1001,

    /// <summary>
    /// 不支持此格式
    /// </summary>
    UnsupportedFormat = 1002,

    /// <summary>
    /// 字节、编码或字节序标记冲突
    /// </summary>
    InvalidEncoding = 1003,

    /// <summary>
    /// 缺少必需列
    /// </summary>
    MissingColumn = 2001,

    /// <summary>
    /// 列定义重复
    /// </summary>
    DuplicateColumn = 2002,

    /// <summary>
    /// 列与映射不匹配
    /// </summary>
    ColumnMismatch = 2003,

    /// <summary>
    /// 字段值无法转换
    /// </summary>
    ConversionFailed = 2004,

    /// <summary>
    /// 序列化失败
    /// </summary>
    SerializationFailed = 3001,

    /// <summary>
    /// 反序列化失败
    /// </summary>
    DeserializationFailed = 3002,

    /// <summary>
    /// 类型不在许可范围内
    /// </summary>
    TypeNotAllowed = 3003,

    /// <summary>
    /// 找不到工作表
    /// </summary>
    SheetNotFound = 4001,

    /// <summary>
    /// 工作表无效
    /// </summary>
    InvalidSheet = 4002,

    /// <summary>
    /// 超过资源限制
    /// </summary>
    ResourceLimitExceeded = 5001,

    /// <summary>
    /// 数据保存失败
    /// </summary>
    SaveFailed = 5002,
}
