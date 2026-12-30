using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Csv;
using DataKit.Excel;
using DataKit.Json;
using DataKit.Xml;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
#if NETFRAMEWORK
AppDomain.MonitoringIsEnabled = true;
#endif
if (args is ["interrupt", var directory])
{
    Contention.Interrupt(directory);
    return;
}
var root = Path.GetFullPath("artifacts/P10-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    if (args.Length > 0 && args[0] == "soak")
    {
        Environment.ExitCode = await Soak.Run(args);
        return;
    }
    if (args is ["contention"])
    {
        await Contention.Run(root);
        return;
    }
    if (args is ["recovery"])
    {
        Contention.Recovery(root);
        return;
    }
    if (args is ["extra", var size])
    {
        await Scenarios.Run(root, int.Parse(size));
        return;
    }
    if (args is ["p16"])
    {
        await CsvThroughput.Run(Path.Combine(root, "sample.csv"));
        return;
    }
    if (args is ["stress"])
    {
        await Stress.Run(root);
        return;
    }
    if (args.Length != 2 || args[0] is not ("csv" or "xlsx" or "json" or "xml"))
        throw new ArgumentException("csv|xlsx|json|xml rows 或 stress 或 p16");
    int count = int.Parse(args[1]);
    if (count is < 1 or > 1000000 || (args[0] is "json" or "xml" && count > 100000))
        throw new ArgumentOutOfRangeException(nameof(count));
    string format = args[0];
    string file = Path.Combine(root, "sample." + format);
    using var process = Process.GetCurrentProcess();
    Console.WriteLine(Metrics.Header);
    for (int trial = 0; trial <= 3; trial++)
    {
        int n = trial == 0 ? 1000 : count;
        var data = format is "json" or "xml" ? Rows(n).ToArray() : null;
        string? serialized = null;
        if (data != null)
        {
            bool json = format == "json";
            await Measure(
                "serialize",
                () =>
                    Task.FromResult(
                        serialized = json ? JsonData.Serialize(data) : XmlData.Serialize(data)
                    )
            );
            await Measure(
                "deserialize",
                () =>
                    Task.FromResult(
                        json
                            ? JsonData.Deserialize<Sample[]>(serialized!)!
                            : XmlData.Deserialize<Sample[]>(serialized!)!
                    )
            );
            serialized = null;
        }
        await Measure(
            "write",
            async () =>
            {
                switch (format)
                {
                    case "csv":
                        await CsvData.WriteAsync(file, Rows(n));
                        break;
                    case "xlsx":
                        await ExcelRows.WriteAsync(file, "Data", Rows(n));
                        break;
                    case "json":
                        JsonData.Write(file, data!);
                        break;
                    case "xml":
                        XmlData.Write(file, data!);
                        break;
                }
                return (object?)null;
            }
        );
        if (format is "csv" or "xlsx")
            await Measure(
                "stream",
                async () =>
                {
                    int index = 0;
                    if (format == "csv")
                        foreach (var row in CsvData.Read<Sample>(file))
                            Check(row, ++index);
                    else
                        await ExcelRows.ReadAsync<Sample>(
                            file,
                            "Data",
                            (_, row) =>
                            {
                                Check(row, ++index);
                                return true;
                            }
                        );
                    if (index != n)
                        throw new InvalidDataException();
                    return (object?)null;
                }
            );
        try
        {
            await Measure(
                "read",
                () =>
                    Task.FromResult<object?>(
                        format switch
                        {
                            "csv" => CsvData.Read<Sample>(file).ToList(),
                            "xlsx" => ExcelData.Open(file).GetSheet("Data").ReadList<Sample>(),
                            "json" => JsonData.Read<Sample[]>(file),
                            _ => XmlData.Read<Sample[]>(file),
                        }
                    )
            );
        }
        catch (DataKitException ex)
            when (format == "xlsx"
                && (n + 1) * 2 > 1000000
                && ex.ErrorCode == DataErrorCode.ResourceLimitExceeded
            )
        {
            Console.Error.WriteLine($"snapshot {n} {ex.ErrorCode}");
        }

        async Task Measure<T>(string operation, Func<Task<T>> action)
        {
            long before = GC.GetTotalMemory(true);
            var metrics = new Metrics(root, process);
            var timer = Stopwatch.StartNew();
            var result = await action();
            timer.Stop();
            string counters = metrics.Finish(process, timer);
            long live = GC.GetTotalMemory(true) - before;
            GC.KeepAlive(result);
            if (operation is "read" or "deserialize")
            {
                int index = 0;
                foreach (var row in (IEnumerable<Sample>)(object)result!)
                    Check(row, ++index);
                if (index != n)
                    throw new InvalidDataException();
            }
            long bytes =
                serialized != null
                    ? System.Text.Encoding.UTF8.GetByteCount(serialized)
                    : new FileInfo(file).Length;
            process.Refresh();
            if (trial > 0)
                Console.WriteLine(
                    $"{format},{n},{trial},{operation},{timer.Elapsed.TotalMilliseconds:F3},{n / timer.Elapsed.TotalSeconds:F0},{bytes},{counters},{live},{process.PeakWorkingSet64}"
                );
        }
    }
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}
finally
{
    foreach (string name in new[] { "csv", "xlsx", "json", "xml" })
        File.Delete(Path.Combine(root, "sample." + name));
    if (!Directory.EnumerateFileSystemEntries(root).Any())
        Directory.Delete(root);
    else
        Console.Error.WriteLine($"残留文件待检查 {root}");
}

static IEnumerable<Sample> Rows(int count) =>
    Enumerable.Range(1, count).Select(i => new Sample { Id = i, Code = i % 97 });

static void Check(Sample row, int i)
{
    if (row.Id != i || row.Code != i % 97)
        throw new InvalidDataException($"row {i}");
}

/// <summary>
/// 四种格式共用的两列整数样本
/// </summary>
public sealed class Sample
{
    #region Prop
    /// <summary>
    /// 从一开始的行序号
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// 用于检测错列和跨文件串值的校验码
    /// </summary>
    public int Code { get; set; }
    #endregion
}
