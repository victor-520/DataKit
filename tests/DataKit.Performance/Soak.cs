using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Csv;

/// <summary>
/// 受空间预算约束的本地持续写入与分片回读验证
/// </summary>
internal static class Soak
{
    #region 持续写入验证
    /// <summary>
    /// 使用单调时钟限速，刷新后并发核对已关闭的分片，失败时保留现场
    /// </summary>
    /// <param name="args">模式、秒数、每秒行数、分片 KiB、空间 MiB、保留 MiB、采样秒数和输出目录</param>
    /// <returns>零表示足时通过，二表示正常提前停止，其他异常由入口转为非零退出码</returns>
    internal static async Task<int> Run(string[] args)
    {
        if (args.Length != 8)
            throw new ArgumentException(
                "soak seconds rowsPerSecond segmentKiB maxMiB reserveMiB intervalSeconds output"
            );
        const long MiB = 1048576;
        int seconds = int.Parse(args[1]),
            rate = int.Parse(args[2]),
            interval = int.Parse(args[6]);
        long segment = int.Parse(args[3]) * 1024L,
            budget = int.Parse(args[4]) * MiB,
            reserve = int.Parse(args[5]) * MiB;
        if (
            seconds is < 1 or > 259200
            || rate is < 1 or > 5000
            || interval is < 1 or > 3600
            || segment is < 16384 or > 16777216
            || budget < 4 * segment + MiB
            || reserve < MiB * 512
        )
            throw new ArgumentOutOfRangeException(nameof(args));
        string root = Path.GetFullPath(args[7]);
        if (
            root.StartsWith(@"\\", StringComparison.Ordinal)
            || new DriveInfo(Path.GetPathRoot(root)!).DriveType != DriveType.Fixed
        )
            throw new ArgumentException("仅限本地固定盘");
        for (DirectoryInfo? dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("禁止链接目录");
        if (Directory.Exists(root) || File.Exists(root))
            throw new IOException("请指定新的输出目录");
        Directory.CreateDirectory(root);
        var disk = new DriveInfo(Path.GetPathRoot(root)!);
        string Part(int index) => Path.Combine(root, $"part-{index:D6}.csv");
        using var process = Process.GetCurrentProcess();
        using var log = new StreamWriter(
            File.Open(
                Path.Combine(root, "stats.csv"),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.Read
            )
        )
        {
            AutoFlush = true,
        };
        log.WriteLine(
            "utc,seconds,state,accepted,written,flushed,pending,peakPending,verified,parts,bytes,free,managed,ws,threads,handles,errors"
        );
        int stop = 0,
            index = 0,
            verified = 0,
            submitted = 0,
            next = 0,
            pressure = 0;
        long peak = 0;
        var clock = new Stopwatch();
        long Usage() => new DirectoryInfo(root).EnumerateFiles().Sum(f => f.Length);
        void Guard()
        {
            if (
                disk.AvailableFreeSpace < reserve + segment + MiB
                || Usage() + segment + MiB > budget
            )
                throw new IOException("空间保护");
        }
        Guard();
        using var writer = CsvData.OpenWriter<Sample>(
            Part(0),
            new()
            {
                Capacity = 256,
                BatchSize = 64,
                MaxBytes = segment,
                RotationPath = (_, _, i) =>
                {
                    Guard();
                    Volatile.Write(ref index, i);
                    return Part(i);
                },
            }
        );
        void Report(string state)
        {
            process.Refresh();
            log.WriteLine(
                $"{DateTime.UtcNow:O},{clock.Elapsed.TotalSeconds:F3},{state},{writer.Accepted},{writer.Written},{writer.Flushed},{writer.Pending},{peak},{Volatile.Read(ref verified)},{Volatile.Read(ref index) + 1},{Usage()},{disk.AvailableFreeSpace},{GC.GetTotalMemory(false)},{process.WorkingSet64},{process.Threads.Count},{process.HandleCount},{(state == "failed" ? 1 : 0)}"
            );
        }
        void ReadThrough(int end)
        {
            while (next < end)
            {
                string path = Part(next);
                int start = verified;
                foreach (var row in CsvData.Read<Sample>(path))
                {
                    if (row.Id != verified + 1 || row.Code != row.Id % 97)
                        throw new InvalidDataException($"分片 {next} 序号 {verified + 1}");
                    Interlocked.Increment(ref verified);
                }
                if (verified == start || new FileInfo(path).Length > segment)
                    throw new InvalidDataException(path);
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                if (
                    (
                        File.GetAttributes(path)
                        & (
                            FileAttributes.ReparsePoint
                            | FileAttributes.ReadOnly
                            | FileAttributes.Hidden
                            | FileAttributes.System
                        )
                    ) != 0
                )
                    throw new IOException("分片属性异常");
                File.Delete(path);
                next++;
            }
        }
        ConsoleCancelEventHandler handler = (_, e) =>
        {
            e.Cancel = true;
            Interlocked.Exchange(ref stop, 1);
        };
        Console.CancelKeyPress += handler;
        Task reader = Task.CompletedTask;
        // 只有本测试进程会退出，保留最后一次采样及未核对的分片。
        using var watchdog = new Timer(
            _ =>
            {
                Console.Error.WriteLine("持续写入或核对超过 120 秒无进展");
                Environment.Exit(3);
            },
            null,
            120000,
            Timeout.Infinite
        );
        try
        {
            clock.Start();
            Report("start");
            int tick = 0;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if (Volatile.Read(ref stop) != 0 || File.Exists(Path.Combine(root, "STOP")))
                    break;
                if (reader.IsCompleted)
                    await reader;
                int due = (int)
                    Math.Min(
                        (long)seconds * rate,
                        Math.Floor(clock.Elapsed.TotalSeconds * rate) + 1
                    );
                for (int j = 0; submitted < due && j < rate; j++)
                {
                    int id = submitted + 1;
                    await writer.WriteAsync(new Sample { Id = id, Code = id % 97 });
                    submitted = id;
                    peak = Math.Max(peak, writer.Pending);
                }
                if (clock.Elapsed.TotalSeconds >= tick + 1)
                {
                    tick = (int)clock.Elapsed.TotalSeconds;
                    watchdog.Change(120000, Timeout.Infinite);
                    Guard();
                    await writer.FlushAsync();
                    if (writer.Flushed != submitted || writer.Pending != 0)
                        throw new InvalidDataException("刷新计数");
                    int closed = Volatile.Read(ref index);
                    if (reader.IsCompleted && next < closed)
                    {
                        await reader;
                        reader = Task.Run(() => ReadThrough(closed));
                    }
                    process.Refresh();
                    pressure =
                        process.WorkingSet64 > 512 * MiB
                        || process.HandleCount > 1500
                        || process.Threads.Count > 128
                            ? pressure + 1
                            : 0;
                    if (pressure >= 3)
                        throw new InvalidOperationException("资源连续超限");
                    if (tick % interval == 0)
                        Report("running");
                }
                await Task.Delay(25);
            }
            bool complete = clock.Elapsed.TotalSeconds >= seconds;
            await writer.CompleteAsync();
            await reader;
            if (submitted != 0)
                ReadThrough(index + 1);
            if (
                writer.Failure != null
                || writer.Pending != 0
                || writer.Accepted != submitted
                || writer.Written != submitted
                || writer.Flushed != submitted
                || verified != submitted
                || complete && submitted < seconds * rate * 0.99
            )
                throw new InvalidDataException("最终计数或速率异常");
            Report(complete ? "passed" : "stopped");
            return complete ? 0 : 2;
        }
        catch
        {
            try
            {
                await writer.CompleteAsync();
            }
            finally
            {
                try
                {
                    await reader;
                }
                finally
                {
                    Report("failed");
                }
            }
            throw;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }
    #endregion
}
