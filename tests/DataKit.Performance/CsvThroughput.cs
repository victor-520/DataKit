using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DataKit.Csv;

/// <summary>
/// 在同一合成样本上比较四种 CSV 追加方式，逐行复读独立于计时
/// </summary>
internal static class CsvThroughput
{
    #region 追加基准
    /// <summary>
    /// 先预热各模式，再采集三轮独立样本
    /// </summary>
    /// <param name="path">本轮专用临时文件</param>
    /// <returns>所有规模验证完成的任务</returns>
    internal static async Task Run(string path)
    {
        Console.WriteLine(
            "mode,rows,trial,ms,rowsPerSec,p50us,p95us,p99us,maxUs,meanUs,"
                + Metrics.Columns
                + ",wsBefore,wsAfter,handlesBefore,handlesAfter,bytes,actual,missing,duplicate,orderErrors,validatedHistory"
        );
        foreach (string mode in new[] { "single", "batch", "session", "buffer" })
        {
            await Measure(path, mode, 1000, 0);
            foreach (int n in new[] { 1000, 10000, 100000, 1000000 })
            {
                if (mode == "single" && n > 1000 || mode == "batch" && n > 100000)
                    break;
                for (int trial = 1; trial <= 3; trial++)
                    await Measure(path, mode, n, trial);
            }
        }
    }

    /// <summary>
    /// 用预置的一条历史记录验证追加，统计每次调用时间及关闭后资源
    /// </summary>
    /// <param name="path">样本文件</param>
    /// <param name="mode">写入方式</param>
    /// <param name="n">新增记录数</param>
    /// <param name="trial">轮次，零为预热</param>
    /// <returns>完成全量核验的任务</returns>
    private static async Task Measure(string path, string mode, int n, int trial)
    {
        CsvData.Write(path, new[] { new Sample() });
        int step = mode == "batch" ? 1000 : 1;
        var ticks = new long[n / step];
        using var process = Process.GetCurrentProcess();
        GC.GetTotalMemory(true);
        process.Refresh();
        long ws = process.WorkingSet64;
        int handles = process.HandleCount;
        var metrics = new Metrics(path, process);
        var timer = Stopwatch.StartNew();
        var writer = mode is "session" or "buffer"
            ? await CsvData.OpenWriterAsync<Sample>(
                path,
                new() { Capacity = mode == "buffer" ? 4096 : 0 }
            )
            : null;
        await using (writer)
        {
            for (int i = 0; i < n; i += step)
            {
                var start = Stopwatch.GetTimestamp();
                if (writer != null)
                    await writer.WriteAsync(Row(i + 1));
                else
                    CsvData.Append(path, Enumerable.Range(i + 1, step).Select(Row));
                ticks[i / step] = Stopwatch.GetTimestamp() - start;
            }
        }
        timer.Stop();
        string counters = metrics.Finish(process, timer);
        process.Refresh();
        long after = process.WorkingSet64;
        int endHandles = process.HandleCount;
        if (
            writer != null
            && (
                writer.ValidatedRows != 2
                || writer.Accepted != n
                || writer.Written != n
                || writer.Flushed != n
                || writer.Pending != 0
            )
        )
            throw new InvalidDataException("提交计数异常");
        int actual = -1;
        var seen = new bool[n + 1];
        foreach (var row in CsvData.Read<Sample>(path))
        {
            actual++;
            if (
                row.Id < 0
                || row.Id > n
                || seen[row.Id]
                || row.Id != actual
                || row.Code != row.Id % 97
            )
                throw new InvalidDataException($"文件核验失败，记录 {actual}");
            seen[row.Id] = true;
        }
        if (actual != n || seen.Contains(false))
            throw new InvalidDataException("记录缺失");
        using (var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        { }
        if (trial == 0)
            return;
        Array.Sort(ticks);
        double Us(double p) =>
            ticks[(int)Math.Ceiling(ticks.Length * p) - 1] * 1e6 / Stopwatch.Frequency;
        Console.WriteLine(
            FormattableString.Invariant(
                $"{mode},{n},{trial},{timer.Elapsed.TotalMilliseconds:F3},{n / timer.Elapsed.TotalSeconds:F0},{Us(.5):F2},{Us(.95):F2},{Us(.99):F2},{Us(1):F2},{ticks.Average() * 1e6 / Stopwatch.Frequency:F3},{counters},{ws},{after},{handles},{endHandles},{new FileInfo(path).Length},{actual},0,0,0,{writer?.ValidatedRows}"
            )
        );
    }

    /// <summary>
    /// 生成与 P10 一致的双列样本
    /// </summary>
    /// <param name="id">连续编号</param>
    /// <returns>带模校验值的记录</returns>
    private static Sample Row(int id) => new() { Id = id, Code = id % 97 };
    #endregion
}
