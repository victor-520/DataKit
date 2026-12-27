using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading.Tasks;
#if SAMPLE_All || SAMPLE_Csv
using DataKit.Csv;
#endif
#if SAMPLE_All || SAMPLE_Excel
using DataKit.Excel;
#endif
#if SAMPLE_All || SAMPLE_Json
using DataKit.Json;
#endif
#if SAMPLE_All || SAMPLE_Xml
using DataKit.Xml;
#endif

namespace DataKit.Samples;

/// <summary>
/// 各格式共用的设备记录，用文本保留编号前导零
/// </summary>
public sealed class Device
{
    #region Prop
    /// <summary>
    /// 设备的原始编号
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// 包含分隔符和 XML 特殊字符的设备名
    /// </summary>
    public string Name { get; set; } = string.Empty;
    #endregion
}

/// <summary>
/// 在独立目录运行所引用模块的读写示例
/// </summary>
internal static class Demo
{
    #region 运行示例
    /// <summary>
    /// 返回输出目录和实际加载的模块，失败时保留异常供宿主展示
    /// </summary>
    /// <returns>成功标志与运行报告</returns>
    internal static async Task<(bool Success, string Report)> RunAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "DataKit-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
#if SAMPLE_All || SAMPLE_Csv
            await RunCsvAsync(Path.Combine(folder, "devices.csv"));
#endif
#if SAMPLE_All || SAMPLE_Excel
            await RunExcelAsync(Path.Combine(folder, "devices.xlsx"));
#endif
#if SAMPLE_All || SAMPLE_Json
            await RunJsonAsync(Path.Combine(folder, "devices.json"));
#endif
#if SAMPLE_All || SAMPLE_Xml
            await RunXmlAsync(Path.Combine(folder, "devices.xml"));
#endif
            var modules = AppDomain
                .CurrentDomain.GetAssemblies()
                .Where(a =>
                    a.GetName().Name?.StartsWith("DataKit.", StringComparison.Ordinal) == true
                )
                .Select(a =>
                    $"{a.GetName().Name} {a.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName}"
                )
                .OrderBy(name => name);
            return (
                true,
                $"读写校验通过 {folder}{Environment.NewLine}"
                    + string.Join(Environment.NewLine, modules)
            );
        }
        catch (Exception error)
        {
            return (false, folder + Environment.NewLine + error);
        }
    }
    #endregion

    #region 数据往返
#if SAMPLE_All || SAMPLE_Csv
    /// <summary>
    /// 验证Csv 的文件往返和数据完整性
    /// </summary>
    /// <param name="path">本次运行独占的文件路径</param>
    /// <returns>完成读写及校验的任务</returns>
    private static async Task RunCsvAsync(string path)
    {
        ICsvService csv = new CsvService();
        await CsvData.WriteAsync(
            path,
            new[]
            {
                new Device { Id = "001", Name = "电机,A&B" },
            }
        );
        await csv.AppendAsync(
            path,
            new[]
            {
                new Device { Id = "002", Name = "电机,A&B" },
            }
        );
        int count = 0;
        await foreach (var row in csv.ReadAsync<Device>(path))
        {
            Check(row, ++count == 1 ? "001" : "002");
        }
        if (count != 2)
            throw new InvalidDataException("CSV 追加后应有两条记录");
    }
#endif
#if SAMPLE_All || SAMPLE_Excel
    /// <summary>
    /// 验证Excel 的文件往返和数据完整性
    /// </summary>
    /// <param name="path">本次运行独占的文件路径</param>
    /// <returns>完成读写及校验的任务</returns>
    private static async Task RunExcelAsync(string path)
    {
        IExcelService excel = new ExcelService();
        var book = ExcelData.Create();
        book.AddSheet("设备")
            .WriteRows(
                new[]
                {
                    new Device { Id = "001", Name = "电机,A&B" },
                }
            );
        await excel.SaveAsync(path, book);
        var saved = await ExcelData.OpenAsync(path);
        Check(saved.GetSheet("设备").ReadList<Device>().Single());
    }
#endif
#if SAMPLE_All || SAMPLE_Json
    /// <summary>
    /// 验证Json 的文件往返和数据完整性
    /// </summary>
    /// <param name="path">本次运行独占的文件路径</param>
    /// <returns>完成读写及校验的任务</returns>
    private static async Task RunJsonAsync(string path)
    {
        IJsonService service = new JsonService();
        var text = JsonData.Serialize(new Device { Id = "001", Name = "电机,A&B" });
        var device = service.Deserialize<Device>(text);
        Check(device);
        await service.WriteAsync(path, device!);
        Check(await JsonData.ReadAsync<Device>(path));
    }
#endif
#if SAMPLE_All || SAMPLE_Xml
    /// <summary>
    /// 验证Xml 的文件往返和数据完整性
    /// </summary>
    /// <param name="path">本次运行独占的文件路径</param>
    /// <returns>完成读写及校验的任务</returns>
    private static async Task RunXmlAsync(string path)
    {
        IXmlService service = new XmlService();
        var text = XmlData.Serialize(new Device { Id = "001", Name = "电机,A&B" });
        var device = service.Deserialize<Device>(text);
        Check(device);
        await service.WriteAsync(path, device!);
        Check(await XmlData.ReadAsync<Device>(path));
    }
#endif

    /// <summary>
    /// 遇到空记录、编号变化或名称失真时终止当前示例
    /// </summary>
    /// <param name="device">读取或反序列化的设备</param>
    /// <param name="id">期望的文本编号</param>
    private static void Check(Device? device, string id = "001")
    {
        if (device is null || device.Id != id || device.Name != "电机,A&B")
            throw new InvalidDataException($"设备 {id} 数据不一致");
    }
    #endregion
}
