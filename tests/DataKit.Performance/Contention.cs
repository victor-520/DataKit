using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Csv;

/// <summary>
/// 验证本地文件竞争、进程边界和关闭后的锁回收
/// </summary>
internal static class Contention
{
    #region 并发核对
    /// <summary>
    /// 每个并发度分别核对同文件、独立路径、排队和取消
    /// </summary>
    /// <param name="root">本次进程的专用目录</param>
    /// <returns>所有工作任务退出且文件可独占重开的任务</returns>
    internal static async Task Run(string root)
    {
        string path = Path.Combine(root, "sample.csv");
        using var process = Process.GetCurrentProcess();
        var type = typeof(DataKitException).Assembly.GetType("DataKit.Core.IO.DataFile", true)!;
        object Cache(string name) =>
            type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        foreach (int workers in new[] { 1, 2, 4, 8, 16 })
        {
            var timer = Stopwatch.StartNew();
            async Task Parallel(Action<int> action)
            {
                using var gate = new Barrier(workers);
                await Task.WhenAll(
                    Enumerable
                        .Range(0, workers)
                        .Select(i =>
                            Task.Factory.StartNew(
                                () =>
                                {
                                    if (!gate.SignalAndWait(TimeSpan.FromSeconds(15)))
                                        throw new TimeoutException();
                                    action(i);
                                },
                                TaskCreationOptions.LongRunning
                            )
                        )
                );
            }
            Sample[] Batch(int i) => Enumerable.Range(i * 64 + 1, 64).Select(Row).ToArray();
            await Parallel(i =>
            {
                var own = Path.Combine(root, $"{workers}-{i}.csv");
                CsvData.Write(own, Batch(i));
                Verify(own, 64, i * 64);
                File.Delete(own);
                CsvData.Append(path, Batch(i));
            });
            await Parallel(_ => Verify(path, 64 * workers, 0));
            int denied = 0;
            File.Delete(path);
            var writer = CsvData.OpenWriter<Sample>(path, new() { Capacity = 8, BatchSize = 4 });
            using (writer)
            {
                await Parallel(i =>
                {
                    foreach (var row in Batch(i))
                        writer.Write(row);
                    try
                    {
                        CsvData.Read<Sample>(path).ToList();
                        throw new InvalidDataException("独占读取未被拒绝");
                    }
                    catch (IOException)
                    {
                        Interlocked.Increment(ref denied);
                    }
                });
            }
            Verify(path, workers * 64, 0);
            if (writer.Pending != 0 || writer.Flushed != 64 * workers || denied != workers)
                throw new InvalidDataException();
            File.Delete(path);
            for (int j = 0; j < 20; j++)
            {
                using var cancel = new CancellationTokenSource();
                var w = CsvData.OpenWriter<Sample>(path, new() { Capacity = 1, BatchSize = 1 });
                w.Write(Row(1));
                var pending = Task.Run(async () =>
                {
                    try
                    {
                        await w.WriteAsync(Row(2), cancel.Token);
                    }
                    catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                    catch (ObjectDisposedException) { }
                });
                await Task.WhenAll(pending, Task.Run(cancel.Cancel), Task.Run(w.Dispose));
                if (
                    w.Failure != null
                    || w.Accepted != w.Flushed
                    || w.Pending != 0
                    || w.Accepted is < 1 or > 2
                )
                    throw new InvalidDataException();
                Verify(path, (int)w.Accepted, 0);
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                File.Delete(path);
            }
            int locks = ((IDictionary)Cache("Writers")).Count;
            int sessions = ((System.Collections.Generic.HashSet<string>)Cache("Sessions")).Count;
            if (locks + sessions != 0)
                throw new InvalidDataException();
            long live = GC.GetTotalMemory(true);
            process.Refresh();
            Console.WriteLine(
                $"workers={workers} rows={workers * 64} denied={denied} races=20 gates={locks} sessions={sessions} live={live} ws={process.WorkingSet64} threads={process.Threads.Count} handles={process.HandleCount} ms={timer.ElapsedMilliseconds}"
            );
        }
    }

    /// <summary>
    /// 通过连续编号和校验码检出跨任务重复、漏写或错列
    /// </summary>
    /// <param name="path">待检查文件</param>
    /// <param name="count">预期记录数</param>
    /// <param name="offset">首条编号之前的序号</param>
    private static void Verify(string path, int count, int offset)
    {
        int seen = 0;
        foreach (var row in CsvData.Read<Sample>(path).OrderBy(x => x.Id))
        {
            if (row.Id != offset + (++seen) || row.Code != row.Id % 97)
                throw new InvalidDataException();
        }
        if (seen != count)
            throw new InvalidDataException();
    }

    /// <summary>
    /// 生成可独立复算的记录
    /// </summary>
    /// <param name="id">连续序号</param>
    /// <returns>带校验码的样本</returns>
    private static Sample Row(int id) => new() { Id = id, Code = id % 97 };
    #endregion


    #region 进程边界
    /// <summary>
    /// 子进程持有独占会话时验证拒绝，异常退出后重新追加
    /// </summary>
    /// <param name="root">父进程的专用目录</param>
    internal static void Recovery(string root)
    {
        string path = Path.Combine(root, "sample.csv");
        var assembly = Assembly.GetExecutingAssembly().Location;
        using var process = Process.GetCurrentProcess();
        string exe = process.MainModule!.FileName!;
        var command = Path.GetFileNameWithoutExtension(exe)
            .Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? $"\"{assembly}\" "
            : "";
        using var child = Process.Start(
            new ProcessStartInfo(exe, command + "interrupt " + Path.GetFileName(root))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            }
        )!;
        string marker = Path.Combine(root, "ready");
        if (
            !SpinWait.SpinUntil(() => File.Exists(marker) || child.HasExited, 20000)
            || child.HasExited
        )
            throw new TimeoutException();
        try
        {
            try
            {
                CsvData.Append(path, new[] { Row(2) });
                throw new InvalidDataException();
            }
            catch (IOException) { }
            try
            {
                CsvData.Read<Sample>(path).ToList();
                throw new InvalidDataException();
            }
            catch (IOException) { }
        }
        finally
        {
            File.Delete(marker);
        }
        if (!child.WaitForExit(20000) || child.ExitCode != 73)
            throw new InvalidDataException();
        Verify(path, 1, 0);
        CsvData.Append(path, new[] { Row(2) });
        Verify(path, 2, 0);
        Console.WriteLine("child=73 denied=read,append flushed=1 recovered=2");
    }

    /// <summary>
    /// 仅在父进程的新目录内创建样本，确认刷新后不执行会话关闭
    /// </summary>
    /// <param name="name">按固定前缀和随机标识限定的目录名</param>
    internal static void Interrupt(string name)
    {
        if (
            !name.StartsWith("P10-", StringComparison.Ordinal)
            || !Guid.TryParseExact(name.Substring(4), "N", out _)
        )
            throw new ArgumentException(nameof(name));
        string root = Path.GetFullPath(Path.Combine("artifacts", name));
        string path = Path.Combine(root, "sample.csv");
        using (File.Open(path, FileMode.CreateNew)) { }
        var w = CsvData.OpenWriter<Sample>(path);
        w.Write(Row(1));
        w.Flush(true);
        var marker = Path.Combine(root, "ready");
        using (File.Open(marker, FileMode.CreateNew)) { }
        bool released = SpinWait.SpinUntil(() => !File.Exists(marker), 30000);
        GC.KeepAlive(w);
        Environment.Exit(released ? 73 : 74);
    }
    #endregion
}
