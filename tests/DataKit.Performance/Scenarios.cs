using System;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.Tabular;
using DataKit.Core.Text;
using DataKit.Csv;
using DataKit.Excel;
using DataKit.Json;
using DataKit.Xml;

/// <summary>
/// 以确定性输入验证映射、模板、历史配置和批量校验
/// </summary>
internal static class Scenarios
{
    #region 扩展基准
    /// <summary>
    /// 首轮预热，后续逐批记录往返或校验成本
    /// </summary>
    /// <param name="root">基准进程的专用目录</param>
    /// <param name="size">正式样本的输入行数</param>
    /// <returns>全部结果核对完成的任务</returns>
    internal static async Task Run(string root, int size)
    {
        if (size is not (1 or 1000 or 10000 or 100000))
            throw new ArgumentOutOfRangeException(nameof(size));
        using var process = Process.GetCurrentProcess();
        Console.WriteLine(Metrics.Header);
        for (int trial = 0; trial <= 3; trial++)
        {
            int n = trial == 0 ? Math.Min(size, 1000) : size;
            var rows = Enumerable
                .Range(1, n)
                .Select(i => new Sample { Id = i, Code = i % 97 })
                .ToArray();
            string csv = Path.Combine(root, "sample.csv"),
                book = Path.Combine(root, "sample.xlsx");
            async Task Measure(string format, string name, Func<Task<long>> action, int count)
            {
                long before = GC.GetTotalMemory(true);
                var metrics = new Metrics(root, process);
                var timer = Stopwatch.StartNew();
                long bytes = await action();
                timer.Stop();
                string counters = metrics.Finish(process, timer);
                long live = GC.GetTotalMemory(true) - before;
                if (trial != 0)
                    Console.WriteLine(
                        $"{format},{count},{trial},{name},{timer.Elapsed.TotalMilliseconds:F3},{count / timer.Elapsed.TotalSeconds:F0},{bytes},{counters},{live},{process.PeakWorkingSet64}"
                    );
            }
            void Check(Sample[] actual)
            {
                if (
                    actual.Length != n
                    || actual.Where((x, i) => x.Id != i + 1 || x.Code != (i + 1) % 97).Any()
                )
                    throw new InvalidDataException();
            }
            if (size == 1)
            {
                await Measure(
                    "xml",
                    "legacyModule",
                    () =>
                    {
                        var options = new XmlOptions { DefaultNamespace = "urn:legacy" };
                        var node = XmlNodes.ToElement(rows[0], options);
                        var copy = (Sample)XmlNodes.FromNode(node, typeof(Sample), options)!;
                        Check(new[] { copy });
                        using var reader = new System.Xml.XmlNodeReader(node);
                        var legacy = new System.Xml.Serialization.XmlSerializer(
                            typeof(Sample),
                            "urn:legacy"
                        );
                        Check(new[] { (Sample)legacy.Deserialize(reader)! });
                        return Task.FromResult((long)Encoding.UTF8.GetByteCount(node.OuterXml));
                    },
                    1
                );
                await Measure(
                    "xml",
                    "polymorphic",
                    () =>
                    {
                        string text = XmlData.Serialize(new object[] { 1, "设置", true });
                        var result = XmlData.Deserialize<object[]>(text)!;
                        if (!result.SequenceEqual(new object[] { 1, "设置", true }))
                            throw new InvalidDataException();
                        return Task.FromResult((long)Encoding.UTF8.GetByteCount(text));
                    },
                    1
                );
                continue;
            }
            foreach (int step in new[] { 0, 100, 2, 1 })
            {
                bool capped = step == 1;
                int count = capped ? 100 : n;
                var rules = new ImportRules<Sample>().Row(
                    x => step == 0 || x.Id % step != 0,
                    "编号"
                );
                await Measure(
                    "validation",
                    capped ? "cap100" : $"every{step}",
                    () =>
                    {
                        var result = rules.Validate(
                            rows,
                            new() { CollectErrors = true, MaxErrors = capped ? 100 : n }
                        );
                        int errors = step == 0 ? 0 : count / step;
                        if (
                            result.TotalRows != count
                            || result.ErrorCount != errors
                            || result.InvalidCount != errors
                            || result.IsPartial != capped
                        )
                            throw new InvalidDataException();
                        return Task.FromResult(0L);
                    },
                    count
                );
            }
            if (size > 10000)
                continue;
            var source = rows.Select(x => new { Axis = x, Name = "电机," + x.Id }).ToArray();
            foreach (
                var encoding in new[]
                {
                    TextEncodingOptions.Utf8,
                    TextEncodingOptions.Utf16Le,
                    TextEncodingOptions.Gbk,
                }
            )
            {
                await Measure(
                    "csv",
                    "flatten" + encoding.Encoding!.CodePage,
                    () =>
                    {
                        CsvData.Write(
                            csv,
                            source,
                            new CsvOptions
                            {
                                Encoding = encoding,
                                Flatten = true,
                                Columns = new[]
                                {
                                    new ColumnMap(0, "Axis.Id", "编号"),
                                    new ColumnMap(1, "Axis.Code", "编码"),
                                    new ColumnMap(2, "Name", "名称"),
                                },
                            }
                        );
                        using var data = CsvData.ReadTable(
                            csv,
                            options: new() { Encoding = encoding }
                        );
                        if (data.Rows.Count != n)
                            throw new InvalidDataException();
                        for (int i = 0; i < n; i++)
                        {
                            var r = data.Rows[i];
                            if (
                                Convert.ToInt32(r[0]) != i + 1
                                || Convert.ToInt32(r[1]) != (i + 1) % 97
                                || r[2].ToString() != source[i].Name
                            )
                                throw new InvalidDataException();
                        }
                        return Task.FromResult(new FileInfo(csv).Length);
                    },
                    n
                );
            }
            await Measure(
                "json",
                "legacy",
                () =>
                {
                    var options = new JsonOptions { WriteLegacyTypes = true };
                    options.AllowLegacyType<object[]>("Old.Items, Old");
                    options.AllowLegacyType<Sample>("Old.Part, Old");
                    string text = JsonData.Serialize(rows.Cast<object>().ToArray(), options);
                    if (!text.Contains("Old.Part"))
                        throw new InvalidDataException();
                    Check(JsonData.Deserialize<object[]>(text, options)!.Cast<Sample>().ToArray());
                    return Task.FromResult((long)Encoding.UTF8.GetByteCount(text));
                },
                n
            );
            await Measure(
                "xml",
                "namespace",
                () =>
                {
                    var options = new XmlOptions { DefaultNamespace = "urn:legacy" };
                    string text = XmlData.Serialize(rows, options);
                    Check(XmlData.Deserialize<Sample[]>(text, options)!);
                    return Task.FromResult((long)Encoding.UTF8.GetByteCount(text));
                },
                n
            );
            await Measure(
                "xlsx",
                "tables",
                () =>
                {
                    using var table = new DataTable();
                    table.Columns.Add("Id", typeof(int));
                    table.Columns.Add("Code", typeof(int));
                    foreach (var x in rows.Take(n / 2))
                        table.Rows.Add(x.Id, x.Code);
                    var b = ExcelData.Create();
                    b.AddSheet("A").WriteTable(table);
                    b.AddSheet("B").WriteRows(rows.Skip(n / 2));
                    ExcelData.Save(book, b);
                    var copy = ExcelData.Open(book);
                    using var first = copy.GetSheet("A").ReadTable(schema: table);
                    Check(
                        first
                            .Rows.Cast<DataRow>()
                            .Select(r => new Sample { Id = (int)r[0], Code = (int)r[1] })
                            .Concat(copy.GetSheet("B").ReadList<Sample>())
                            .ToArray()
                    );
                    return Task.FromResult(new FileInfo(book).Length);
                },
                n
            );
            await Measure(
                "xlsx",
                "template",
                async () =>
                {
                    var b = ExcelData.Create();
                    var sheet = b.AddSheet("A");
                    sheet.SetValue("A1", "{{Items.Id}}");
                    sheet.SetValue("B1", "{{Items.Code}}");
                    var t = await ExcelTemplate.FromWorkbookAsync(b);
                    var s = t.GetSheet(1);
                    s.Fill(new { Items = rows });
                    s.SetStyle("A1:B" + n, new ExcelCellStyle { Bold = true });
                    File.Delete(book);
                    await t.SaveAsAsync(book);
                    var result = ExcelData.Open(book).GetSheet(1);
                    for (int i = 1; i <= n; i++)
                        if (result.GetValue<int>(i, 1) != i || result.GetValue<int>(i, 2) != i % 97)
                            throw new InvalidDataException();
                    return new FileInfo(book).Length;
                },
                n
            );
        }
    }
    #endregion
}
