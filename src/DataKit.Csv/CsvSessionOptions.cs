using System;

namespace DataKit.Csv;

/// <summary>
/// 持续写入的格式、排队和轮换设置，打开后至释放前不得更改设置或其引用对象
/// </summary>
public sealed class CsvSessionOptions
{
    #region Prop
    /// <summary>
    /// 字段与编码约定，追加忽略覆盖保存模式
    /// </summary>
    public CsvOptions Format { get; set; } = new();

    /// <summary>
    /// 后台队列的记录上限，零表示直接写入
    /// </summary>
    public int Capacity { get; set; }

    /// <summary>
    /// 每次后台处理的最大记录数，达到此数或容量时唤醒
    /// </summary>
    public int BatchSize { get; set; } = 256;

    /// <summary>
    /// 首条待处理记录等待凑批的时间上限，不含调度与文件操作
    /// </summary>
    public TimeSpan MaxWait { get; set; } = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// 每写入指定条数刷新，零表示关闭
    /// </summary>
    public int FlushEvery { get; set; }

    /// <summary>
    /// 定期刷新间隔，零表示关闭
    /// </summary>
    public TimeSpan FlushInterval { get; set; }

    /// <summary>
    /// 自动刷新和关闭时是否调用 FileStream.Flush(true) 请求磁盘同步
    /// </summary>
    public bool FlushToDisk { get; set; }

    /// <summary>
    /// 当本地日期改变时在下一条记录之前切换文件
    /// </summary>
    public bool RotateDaily { get; set; }

    /// <summary>
    /// 每个文件的目标字节上限，零表示关闭，单条超大记录允许独占一份文件
    /// </summary>
    public long MaxBytes { get; set; }

    /// <summary>
    /// 根据初始绝对路径、本地日期和从一递增的序号返回新路径，冲突时失败
    /// </summary>
    public Func<string, DateTime, int, string>? RotationPath { get; set; }
    #endregion

    #region 参数校验
    /// <summary>
    /// 在预留路径前验证容量和定时器范围
    /// </summary>
    internal void Validate()
    {
        if (
            Format == null
            || Capacity < 0
            || BatchSize <= 0
            || FlushEvery < 0
            || MaxBytes < 0
            || MaxWait.TotalMilliseconds is < 1 or > int.MaxValue
            || (
                FlushInterval != TimeSpan.Zero
                && FlushInterval.TotalMilliseconds is < 1 or > int.MaxValue
            )
        )
            throw new ArgumentException(
                "持续写入参数无效，启用的间隔须在 1 至 Int32.MaxValue 毫秒之间。"
            );
        Format.Validate();
    }
    #endregion
}
