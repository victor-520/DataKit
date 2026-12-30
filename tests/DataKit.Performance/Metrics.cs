using System;
using System.Diagnostics;
using System.IO;

/// <summary>
/// 在计时边界采集进程资源，排除计时后的强制回收
/// </summary>
internal sealed class Metrics
{
    #region Field
    /// <summary>
    /// 逐次采集的资源字段
    /// </summary>
    internal const string Columns = "allocated,gc0,gc1,gc2,cpuMs,cpuPct,ws,handles,threads";

    /// <summary>
    /// 批操作样本表头
    /// </summary>
    internal const string Header =
        "format,rows,trial,operation,ms,rowsPerSec,bytes," + Columns + ",liveDelta,processPeakWS";

    /// <summary>
    /// 起始累计分配字节数
    /// </summary>
    private readonly long start;

    /// <summary>
    /// 各代起始回收次数
    /// </summary>
    private readonly int[] gc =
    {
        GC.CollectionCount(0),
        GC.CollectionCount(1),
        GC.CollectionCount(2),
    };

    /// <summary>
    /// 进程起始处理器时间
    /// </summary>
    private readonly TimeSpan cpu;
    #endregion


    #region Prop
    /// <summary>
    /// 新框架按进程统计，旧框架按当前应用域统计
    /// </summary>
    private static long Allocated =>
#if NETFRAMEWORK
        AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
#else
        GC.GetTotalAllocatedBytes(true);
#endif
    #endregion


    #region Ctor
    /// <summary>
    /// 开始采样前检查本地盘和内存余量
    /// </summary>
    /// <param name="path">本轮样本路径</param>
    /// <param name="process">当前进程</param>
    internal Metrics(string path, Process process)
    {
#if NET8_0_OR_GREATER
        var info = GC.GetGCMemoryInfo();
        long reserve = Math.Min(
            1536L * 1024 * 1024,
            Math.Max(768L * 1024 * 1024, info.TotalAvailableMemoryBytes)
        );
        if (info.MemoryLoadBytes > info.HighMemoryLoadThresholdBytes - reserve)
            throw new InvalidOperationException("内存余量不足");
#endif
        if (new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace < 2L * 1024 * 1024 * 1024)
            throw new InvalidOperationException("磁盘余量不足");
        process.Refresh();
        cpu = process.TotalProcessorTime;
        start = Allocated;
    }
    #endregion


    #region 资源采样
    /// <summary>
    /// 计算计时期间的增量和按逻辑核心数归一的 CPU 占比
    /// </summary>
    /// <param name="process">当前进程</param>
    /// <param name="timer">已停止的操作计时器</param>
    /// <returns>与资源表头对应的统计值</returns>
    internal string Finish(Process process, Stopwatch timer)
    {
        long bytes = Allocated - start;
        process.Refresh();
        double ms = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        return $"{bytes},{GC.CollectionCount(0) - gc[0]},{GC.CollectionCount(1) - gc[1]},{GC.CollectionCount(2) - gc[2]},{ms:F3},{100 * ms / timer.Elapsed.TotalMilliseconds / Environment.ProcessorCount:F3},{process.WorkingSet64},{process.HandleCount},{process.Threads.Count}";
    }
    #endregion
}
