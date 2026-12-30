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
using DataKit.Excel;
using DataKit.Json;
using DataKit.Xml;

/// <summary>
/// 在独占目录中交叉验证共享服务、静态入口与安全替换
/// </summary>
internal static class Stress
{
    #region 文件竞争与释放
    /// <summary>
    /// 检查每次读回的完整版本以及全部任务退出后的文件和路径锁
    /// </summary>
    /// <param name="root">本次进程独占的空目录</param>
    /// <returns>四种格式全部验证完成的任务</returns>
    internal static async Task Run(string root)
    {
        var csv = new CsvService();
        var json = new JsonService();
        var xml = new XmlService();
        var excel = new ExcelService();
        using var process = Process.GetCurrentProcess();
        var gates = (IDictionary)
            typeof(DataKitException)
                .Assembly.GetType("DataKit.Core.IO.DataFile", true)!
                .GetField("Writers", BindingFlags.Static | BindingFlags.NonPublic)!
                .GetValue(null)!;
        foreach (var format in new[] { "csv", "json", "xml", "xlsx" })
        {
            string PathFor(int i) => Path.Combine(root, $"{i}.{format}");
            string file = PathFor(0);
            void Write(string path, int id, bool shared)
            {
                var rows = Enumerable
                    .Range(1, 64)
                    .Select(i => new Sample { Id = i, Code = id })
                    .ToArray();
                switch (format)
                {
                    case "csv":
                        if (shared)
                            csv.Write(path, rows);
                        else
                            CsvData.Write(path, rows);
                        break;
                    case "json":
                        if (shared)
                            json.Write(path, rows);
                        else
                            JsonData.Write(path, rows);
                        break;
                    case "xml":
                        if (shared)
                            xml.Write(path, rows);
                        else
                            XmlData.Write(path, rows);
                        break;
                    default:
                        var book = shared ? excel.Create() : ExcelData.Create();
                        book.AddSheet("Data").WriteRows(rows);
                        if (shared)
                            excel.Save(path, book);
                        else
                            ExcelData.Save(path, book);
                        break;
                }
            }

            int Read(string path, bool shared)
            {
                var rows = format switch
                {
                    "csv" => (
                        shared ? csv.Read<Sample>(path) : CsvData.Read<Sample>(path)
                    ).ToArray(),
                    "json" => shared ? json.Read<Sample[]>(path) : JsonData.Read<Sample[]>(path),
                    "xml" => shared ? xml.Read<Sample[]>(path) : XmlData.Read<Sample[]>(path),
                    _ => (shared ? excel.Open(path) : ExcelData.Open(path))
                        .GetSheet("Data")
                        .ReadList<Sample>()
                        .ToArray(),
                };
                if (
                    rows?.Length != 64
                    || rows.Where((r, i) => r.Id != i + 1 || r.Code != rows[0].Code).Any()
                )
                    throw new InvalidDataException(path);
                return rows[0].Code;
            }

            void Snapshot(int n)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                long live = GC.GetTotalMemory(true);
                process.Refresh();
                Console.WriteLine(
                    $"{format} loops={n} live={live} handles={process.HandleCount} ws={process.WorkingSet64} gates={gates.Count}"
                );
                if (gates.Count != 0)
                    throw new InvalidDataException("路径锁未释放");
            }

            async Task ParallelRun(Action<int> work)
            {
                using var barrier = new Barrier(4);
                await Task.WhenAll(
                    Enumerable
                        .Range(1, 4)
                        .Select(i =>
                            Task.Factory.StartNew(
                                () =>
                                {
                                    if (!barrier.SignalAndWait(TimeSpan.FromSeconds(20)))
                                        throw new TimeoutException();
                                    work(i);
                                },
                                TaskCreationOptions.LongRunning
                            )
                        )
                );
            }

            await ParallelRun(i =>
            {
                for (int j = 0; j < 20; j++)
                {
                    int id = i * 100 + j;
                    string path = PathFor(id);
                    Write(path, id, i % 2 == 0);
                    if (Read(path, i % 2 != 0) != id)
                        throw new InvalidDataException();
                    File.Delete(path);
                }
            });
            await ParallelRun(i =>
            {
                for (int j = 0; j < 10; j++)
                    Write(file, i, i % 2 == 0);
            });
            int version = Read(file, false);
            if (version is < 1 or > 4)
                throw new InvalidDataException();
            await ParallelRun(i =>
            {
                for (int j = 0; j < 10; j++)
                    if (Read(file, i % 2 == 0) != version)
                        throw new InvalidDataException();
            });
            byte[] original = File.ReadAllBytes(file);
            using (var reader = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    Write(file, 99, false);
                    throw new InvalidDataException("预期 Windows 共享冲突");
                }
                catch (IOException) { }
            }
            VerifyOriginal();
            void VerifyOriginal()
            {
                if (
                    !File.ReadAllBytes(file).SequenceEqual(original)
                    || Directory.GetFiles(root).Length != 1
                )
                    throw new InvalidDataException(file);
                using var exclusive = File.Open(
                    file,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
            }

            foreach (bool cancel in new[] { true, false })
            {
                using var cts = new CancellationTokenSource();
                bool hit = false;
                var rows = Enumerable.Range(0, 20001).Select(_ => new Probe()).ToArray();
                rows[15000].Trigger = () =>
                {
                    hit = true;
                    if (cancel)
                        cts.Cancel();
                    else
                        throw new InvalidOperationException("P10 fault");
                };
                try
                {
                    await (
                        format switch
                        {
                            "csv" => CsvData.WriteAsync(file, rows, token: cts.Token),
                            "json" => JsonData.WriteAsync(file, rows, token: cts.Token),
                            "xml" => XmlData.WriteAsync(file, rows, token: cts.Token),
                            _ => ExcelRows.WriteAsync(file, "Data", rows, token: cts.Token),
                        }
                    );
                    throw new InvalidDataException("未中断");
                }
                catch (OperationCanceledException) when (cancel && cts.IsCancellationRequested) { }
                catch (DataKitException ex)
                    when (!cancel && ex.GetBaseException().Message == "P10 fault") { }
                if (!hit)
                    throw new InvalidDataException();
                VerifyOriginal();
            }

            if (format is "csv" or "xlsx")
            {
                using var stop = new CancellationTokenSource();
                int seen = 0;
                try
                {
                    if (format == "csv")
                    {
                        await foreach (
                            var row in CsvData.ReadAsync<Sample>(file, token: stop.Token)
                        )
                            if (++seen == 10)
                                stop.Cancel();
                    }
                    else
                    {
                        await ExcelRows.ReadAsync<Sample>(
                            file,
                            "Data",
                            (_, _) =>
                            {
                                if (++seen == 10)
                                    stop.Cancel();
                                return true;
                            },
                            token: stop.Token
                        );
                    }
                    throw new InvalidDataException("读取未中断");
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested && seen == 10)
                { }
                VerifyOriginal();
            }
            for (int j = -10; j <= 200; j++)
            {
                Write(file, j, j % 2 == 0);
                if (Read(file, j % 2 != 0) != j)
                    throw new InvalidDataException();
                using (
                    var exclusive = File.Open(
                        file,
                        FileMode.Open,
                        FileAccess.ReadWrite,
                        FileShare.None
                    )
                ) { }
                if (j is 0 or 100 or 200)
                    Snapshot(j);
            }
            File.Delete(file);
        }
        foreach (int cardinality in new[] { 1, 1, 32, 32 })
        {
            for (int i = 0; i < 32; i++)
                XmlData.Serialize(
                    new Sample(),
                    new XmlOptions { DefaultNamespace = "urn:p10:" + i % cardinality }
                );
            var dynamicAssemblies = AppDomain
                .CurrentDomain.GetAssemblies()
                .Where(a => a.IsDynamic)
                .ToArray();
#if NETFRAMEWORK
            Console.WriteLine(
                $"namespaces={cardinality} dynamic={dynamicAssemblies.Length} live={GC.GetTotalMemory(true)}"
            );
#else
            Console.WriteLine(
                $"namespaces={cardinality} dynamic={dynamicAssemblies.Length} permanent={dynamicAssemblies.Count(a => !a.IsCollectible)} live={GC.GetTotalMemory(true)}"
            );
#endif
        }
    }
    #endregion
}

/// <summary>
/// 在序列化取值时触发取消或模拟业务属性异常
/// </summary>
public sealed class Probe
{
    #region Prop
    /// <summary>
    /// 仅测试端设置的故障入口
    /// </summary>
    internal Action? Trigger { get; set; }

    /// <summary>
    /// 通过可读写属性同时覆盖 XML 和表格映射
    /// </summary>
    public int Value
    {
        get
        {
            Trigger?.Invoke();
            return 12345678;
        }
        set { }
    }
    #endregion
}
