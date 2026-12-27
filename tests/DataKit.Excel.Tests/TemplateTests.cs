using System;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Xunit;
using Xunit.Abstractions;

namespace DataKit.Excel.Tests;

/// <summary>
/// 仅操作测试创建的模板及副本，直接核对包内容与回读值
/// </summary>
public sealed class TemplateTests : IDisposable
{
    #region Field
    /// <summary>
    /// 每个用例独占一个目录
    /// </summary>
    private readonly string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    /// <summary>
    /// 工作表元素命名空间
    /// </summary>
    private static readonly XNamespace X =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// 记录规模测试结果
    /// </summary>
    private readonly ITestOutputHelper output;

    /// <summary>
    /// 用于注入独立公式样本的部件
    /// </summary>
    private const string Part = "xl/worksheets/sheet1.xml";
    #endregion
    #region Prop
    /// <summary>
    /// 本用例生成的原件
    /// </summary>
    private string Source => Path.Combine(folder, "input.xlsx");

    /// <summary>
    /// 本用例的输出副本
    /// </summary>
    private string Copy => Path.Combine(folder, "copy.xlsx");
    #endregion
    #region Ctor
    /// <summary>
    /// 创建本次测试目录
    /// </summary>
    /// <param name="output">用例日志</param>
    public TemplateTests(ITestOutputHelper output)
    {
        this.output = output;
        Directory.CreateDirectory(folder);
    }
    #endregion
    #region Override IDisposable
    /// <summary>
    /// 清理独占目录并验证文件已释放
    /// </summary>
    public void Dispose() => Directory.Delete(folder, true);
    #endregion
    #region 模板保留
    /// <summary>
    /// 工作表按关系目标定位，数组公式从格不能被清空
    /// </summary>
    /// <returns>独立模板的另存检查</returns>
    [Fact]
    public async Task ArrayFormula()
    {
        CreateSample();
        using (
            var zip = new ZipArchive(
                File.Open(Source, FileMode.Open, FileAccess.ReadWrite),
                ZipArchiveMode.Update
            )
        )
        {
            var root = Xml(zip, Part);
            var formula = Find(root, "C2").Element(X + "f")!;
            formula.SetAttributeValue("t", "array");
            formula.SetAttributeValue("ref", "C2:C3");
            using var stream = zip.GetEntry(Part)!.Open();
            stream.SetLength(0);
            root.Save(stream);
            var relations = Xml(zip, "xl/_rels/workbook.xml.rels");
            var link = relations
                .Elements()
                .Single(e =>
                    ((string)e.Attribute("Target")!).EndsWith(
                        "sheet1.xml",
                        StringComparison.Ordinal
                    )
                );
            link.SetAttributeValue("Target", "worksheets/sheet1.xml");
            using var links = zip.GetEntry("xl/_rels/workbook.xml.rels")!.Open();
            links.SetLength(0);
            relations.Save(links);
        }
        var template = await ExcelTemplate.OpenAsync(Source);
        var sheet = template.GetSheet(1);
        Assert.Throws<InvalidOperationException>(() => sheet.Values.SetValue(3, 3, null));
        Assert.Throws<InvalidOperationException>(() => sheet.Merge("C3:D3"));
        sheet.Values.SetValue(3, 4, 12);
        await template.SaveAsAsync(Copy);
        using var copy = new ZipArchive(File.OpenRead(Copy));
        var saved = Xml(copy, Part);
        Assert.Equal("C2:C3", (string?)Find(saved, "C2").Element(X + "f")!.Attribute("ref"));
        Assert.Equal("12", Find(saved, "D3").Element(X + "v")!.Value);
    }

    /// <summary>
    /// 比较原件、未变部件、同表公式和共享样式，并验证批量填充
    /// </summary>
    /// <returns>副本回读任务</returns>
    [Fact]
    public async Task Preserve()
    {
        CreateSample();
        var before = File.ReadAllBytes(Source);
        var template = await ExcelTemplate.OpenAsync(Source);
        using (File.Open(Source, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        var sheet = template.GetSheet("数据");
        Assert.Same(sheet, template.GetSheet(1));
        Assert.Equal("A2*2", sheet.GetFormula(2, 2));
        Assert.Equal(99, sheet.Values.GetValue<int>(2, 2));
        Assert.Null(sheet.Values.GetValue(2, 3));
        Assert.Throws<InvalidOperationException>(() => sheet.Values.SetValue(2, 3, null));
        Assert.Throws<InvalidOperationException>(() => sheet.Values.SetValue(2, 2, 0));
        var table = new DataTable();
        table.Columns.Add("值", typeof(int));
        table.Rows.Add(42);
        sheet.Values.WriteTable(table, new ExcelMapOptions { StartRow = 2, HasHeader = false });
        sheet.Values.SetValue(3, 1, " =1+2 ");
        sheet.Values.SetValue(3, 2, "=1+2");
        sheet.Values.SetValue(3, 3, true);
        sheet.Values.SetValue(4, 1, null);
        await template.SaveAsAsync(Copy);
        Assert.Equal(before, File.ReadAllBytes(Source));
        using var original = new ZipArchive(File.OpenRead(Source));
        using var saved = new ZipArchive(File.OpenRead(Copy));
        Assert.Equal(original.Entries.Count, saved.Entries.Count);
        foreach (var entry in original.Entries.Where(e => e.FullName != Part))
            Assert.Equal(Bytes(original, entry.FullName), Bytes(saved, entry.FullName));
        var xml = Xml(saved, Part);
        var old = Xml(original, Part);
        foreach (var address in new[] { "B2", "C2", "D2" })
            Assert.True(XNode.DeepEquals(Find(old, address), Find(xml, address)));
        Assert.Equal("1", (string?)Find(xml, "A2").Attribute("s"));
        Assert.Equal("1", (string?)Find(xml, "A4").Attribute("s"));
        Assert.Empty(Find(xml, "A4").Elements());
        Assert.Null(Find(xml, "B3").Element(X + "f"));
        var copy = await ExcelTemplate.OpenAsync(Copy);
        var values = copy.GetSheet(1).Values;
        Assert.Equal(42, values.GetValue<int>(2, 1));
        Assert.Equal(99, values.GetValue<int>(2, 2));
        Assert.Equal(" =1+2 ", values.GetValue(3, 1));
        Assert.Equal("=1+2", values.GetValue(3, 2));
        Assert.True(values.GetValue<bool>(3, 3));
        Assert.Equal("00012", copy.GetSheet(2).Values.GetValue(1, 1));
    }

    /// <summary>
    /// 验证合并从格、交叠和无缓存公式保护及取消合并
    /// </summary>
    /// <returns>两次另存任务</returns>
    [Fact]
    public async Task MergeAndUnmerge()
    {
        CreateSample();
        var template = await ExcelTemplate.OpenAsync(Source);
        var sheet = template.GetSheet(1);
        Assert.Throws<InvalidOperationException>(() => sheet.Merge("B2:C2"));
        Assert.Throws<InvalidOperationException>(() => sheet.Merge("A1:A2"));
        Assert.Throws<ArgumentException>(() => sheet.Merge("B1:A1"));
        sheet.Merge("A1:C1");
        Assert.Throws<InvalidOperationException>(() => sheet.Merge("C1:D1"));
        Assert.Throws<InvalidOperationException>(() => sheet.Values.SetValue(1, 2, "覆盖"));
        await template.SaveAsAsync(Copy);
        var copy = await ExcelTemplate.OpenAsync(Copy);
        sheet = copy.GetSheet(1);
        Assert.Equal("A1:C1", sheet.GetMergedRange(1, 2));
        Assert.Equal("清单", sheet.GetEffectiveValue(1, 3));
        Assert.Equal(99d, sheet.GetEffectiveValue(2, 2));
        Assert.True(sheet.Unmerge(1, 2));
        Assert.False(sheet.Unmerge(1, 2));
        var result = Path.Combine(folder, "unmerged.xlsx");
        await copy.SaveAsAsync(result);
        var final = (await ExcelTemplate.OpenAsync(result)).GetSheet(1);
        Assert.Empty(final.MergedRanges);
        Assert.Null(final.GetEffectiveValue(1, 2));
        Assert.Equal("清单", final.GetEffectiveValue(1, 1));
    }

    /// <summary>
    /// 验证拒绝覆盖、取消及相同目标重试
    /// </summary>
    /// <returns>文件安全检查任务</returns>
    [Fact]
    public async Task SafeSave()
    {
        CreateSample();
        var before = File.ReadAllBytes(Source);
        var template = await ExcelTemplate.OpenAsync(Source);
        await Assert.ThrowsAsync<IOException>(() => template.SaveAsAsync(Source));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            template.SaveAsAsync(Copy, new CancellationToken(true))
        );
        Assert.Single(Directory.GetFiles(folder));
        await template.SaveAsAsync(Copy);
        await Assert.ThrowsAsync<IOException>(() => template.SaveAsAsync(Copy));
        Assert.Equal(before, File.ReadAllBytes(Source));
        using var handle = File.Open(Copy, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
    #endregion
    #region 多表另存
    /// <summary>
    /// 二次另存并修改另一张表后，首表的合并、公式缓存和样式仍完整
    /// </summary>
    /// <returns>两次保存和独立回读任务</returns>
    [Fact]
    public async Task BoundaryResave()
    {
        CreateSample();
        var original = File.ReadAllBytes(Source);
        var template = await ExcelTemplate.OpenAsync(Source);
        var sheet = template.GetSheet("数据");
        sheet.Merge("A1:C1");
        sheet.SetStyle(2, 2, new ExcelCellStyle { Bold = true, NumberFormat = "0.0000" });
        await template.SaveAsAsync(Copy);
        var next = await ExcelTemplate.OpenAsync(Copy);
        var other = next.GetSheet("保留");
        Assert.Equal("00012", other.Values.GetValue(1, 1));
        const decimal amount = 12345678901234567890.12345678m;
        other.Values.SetValue(2, 1, amount);
        var final = Path.Combine(folder, "二次另存.xlsx");
        await next.SaveAsAsync(final);
        var saved = await ExcelTemplate.OpenAsync(final);
        Assert.Equal(amount, saved.GetSheet(2).Values.GetValue<decimal>(2, 1));
        Assert.Equal("00012", saved.GetSheet(2).Values.GetValue(1, 1));
        var first = saved.GetSheet(1);
        Assert.Equal("A1:C1", Assert.Single(first.MergedRanges));
        Assert.Equal("清单", first.GetEffectiveValue(1, 3));
        Assert.Equal("A2*2", first.GetFormula(2, 2));
        Assert.Equal(99, first.Values.GetValue<int>(2, 2));
        Assert.Equal(original, File.ReadAllBytes(Source));
        using var before = new ZipArchive(File.OpenRead(Copy));
        using var after = new ZipArchive(File.OpenRead(final));
        Assert.Equal(Bytes(before, Part), Bytes(after, Part));
        Assert.Equal(Bytes(before, "xl/styles.xml"), Bytes(after, "xl/styles.xml"));
    }
    #endregion

    #region 显示与资源
    /// <summary>
    /// 新工作簿在内存中添加布局，远端样式不能绕过快照预算
    /// </summary>
    /// <returns>新工作簿另存任务</returns>
    [Fact]
    public async Task NewWorkbook()
    {
        var book = ExcelData.Create();
        book.AddSheet("新表");
        var template = await ExcelTemplate.FromWorkbookAsync(book);
        var sheet = template.GetSheet(1);
        sheet.Values.SetValue(1, 27, "编号");
        sheet.Merge("AA1:AB1");
        sheet.FreezePanes(1, 0);
        sheet.SetStyle(1, 27, new ExcelCellStyle { Bold = true });
        await template.SaveAsAsync(Copy);
        var copy = await ExcelTemplate.OpenAsync(Copy);
        Assert.Equal("编号", copy.GetSheet(1).GetEffectiveValue(1, 28));
        sheet.SetStyle(50000, 27, new ExcelCellStyle { Bold = true });
        var error = await Assert.ThrowsAsync<DataKit.Core.DataKitException>(() =>
            template.SaveAsAsync(Source)
        );
        Assert.Equal(DataKit.Core.DataErrorCode.ResourceLimitExceeded, error.ErrorCode);
        Assert.Single(Directory.GetFiles(folder));
    }

    /// <summary>
    /// 核对原样式索引、列段拆分、冻结筛选和日期数值类型
    /// </summary>
    /// <returns>样式回读任务</returns>
    [Fact]
    public async Task Layout()
    {
        CreateSample();
        var template = await ExcelTemplate.OpenAsync(Source);
        var sheet = template.GetSheet(1);
        sheet.SetRowHeight(1, 24);
        sheet.SetColumnWidth(2, 18);
        Assert.Equal(6, sheet.AutoFitColumn(1));
        sheet.FreezePanes(1, 1);
        sheet.SetAutoFilter("A1:D4");
        var style = new ExcelCellStyle
        {
            FontName = "Arial",
            FontSize = 14,
            Bold = true,
            FontColor = "FFFFFF",
            FillColor = "123456",
            BorderColor = "112233",
            HorizontalAlignment = "center",
            NumberFormat = "0.000",
        };
        sheet.SetStyle(2, 1, style);
        sheet.SetStyle(2, 2, style);
        var date = new DateTime(2026, 12, 28, 12, 34, 56, 123);
        sheet.Values.SetValue(3, 1, date);
        await template.SaveAsAsync(Copy);
        using var saved = new ZipArchive(File.OpenRead(Copy));
        using var original = new ZipArchive(File.OpenRead(Source));
        var xml = Xml(saved, Part);
        var styles = Xml(saved, "xl/styles.xml");
        var old = Xml(original, "xl/styles.xml");
        foreach (var group in new[] { "fonts", "fills", "borders", "cellXfs" })
        {
            var entries = styles.Element(X + group)!.Elements().ToArray();
            int index = 0;
            foreach (var prior in old.Element(X + group)!.Elements())
                Assert.True(XNode.DeepEquals(prior, entries[index++]));
        }
        var id = (int)Find(xml, "A2").Attribute("s")!;
        Assert.Equal(id, (int)Find(xml, "B2").Attribute("s")!);
        Assert.Equal("A2*2", Find(xml, "B2").Element(X + "f")!.Value);
        var xf = styles.Element(X + "cellXfs")!.Elements().ElementAt(id);
        Assert.Equal("center", (string?)xf.Element(X + "alignment")!.Attribute("horizontal"));
        Assert.Equal(
            "Arial",
            (string?)styles.Descendants(X + "font").Last().Element(X + "name")!.Attribute("val")
        );
        Assert.Equal(
            "FF123456",
            (string?)styles.Descendants(X + "fgColor").Last().Attribute("rgb")
        );
        Assert.Equal(
            4,
            styles
                .Descendants(X + "border")
                .Last()
                .Descendants(X + "color")
                .Count(e => (string?)e.Attribute("rgb") == "FF112233")
        );
        Assert.Equal(
            "0.000",
            (string?)styles.Descendants(X + "numFmt").First().Attribute("formatCode")
        );
        Assert.Equal("B2", (string?)xml.Descendants(X + "pane").Single().Attribute("topLeftCell"));
        Assert.Equal("A1:D4", (string?)xml.Element(X + "autoFilter")!.Attribute("ref"));
        Assert.Equal(24, (int)xml.Descendants(X + "row").First().Attribute("ht")!);
        Assert.Equal(
            new[] { 6, 18, 12 },
            xml.Descendants(X + "col").Select(c => (int)c.Attribute("width")!)
        );
        var values = ExcelData.Open(Copy).GetSheet(1);
        Assert.Equal(date, values.GetValue(3, 1));
        Assert.Equal(2d, values.GetValue(2, 1));
    }

    /// <summary>
    /// 记录整包加载、单表编辑和另存的测试进程峰值
    /// </summary>
    /// <returns>规模回读任务</returns>
    [Fact]
    public async Task Volume()
    {
        int count = int.TryParse(Environment.GetEnvironmentVariable("DATAKIT_P73_ROWS"), out var n)
            ? n
            : 1000;
        var book = ExcelData.Create();
        var sheet = book.AddSheet("清单");
        for (int i = 1; i <= count; i++)
        {
            sheet.SetValue(i, 1, i);
            sheet.SetValue(i, 2, "ID" + i);
        }
        await ExcelData.SaveAsync(Source, book);
        var timer = Stopwatch.StartNew();
        var template = await ExcelTemplate.OpenAsync(Source);
        template.GetSheet(1).Values.SetValue(count, 1, 42);
        await template.SaveAsAsync(Copy);
        timer.Stop();
        using var process = Process.GetCurrentProcess();
        output.WriteLine(
            $"rows={count}, bytes={new FileInfo(Copy).Length}, ms={timer.ElapsedMilliseconds}, peak={process.PeakWorkingSet64 / 1048576d:F1} MiB"
        );
        var result = ExcelData.Open(Copy).GetSheet(1);
        Assert.Equal(42, result.GetValue<int>(count, 1));
        Assert.Equal("ID" + count, result.GetValue(count, 2));
    }
    #endregion
    #region 独立样本
    /// <summary>
    /// 注入带样式的数字、过时缓存、无缓存公式和列段
    /// </summary>
    private void CreateSample()
    {
        var book = ExcelData.Create();
        book.AddSheet("数据");
        book.AddSheet("保留").SetValue(1, 1, "00012");
        ExcelData.Save(Source, book);
        using var zip = new ZipArchive(
            File.Open(Source, FileMode.Open, FileAccess.ReadWrite),
            ZipArchiveMode.Update
        );
        using var stream = zip.GetEntry(Part)!.Open();
        stream.SetLength(0);
        using var writer = new StreamWriter(stream);
        writer.Write(
            """<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><dimension ref="A1:D4"/><cols><col min="1" max="4" width="12" customWidth="1"/></cols><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>清单</t></is></c></row><row r="2"><c r="A2" s="1"><v>2</v></c><c r="B2" s="1"><f>A2*2</f><v>99</v></c><c r="C2"><f>A2+1</f></c><c r="D2"><v>12</v></c></row><row r="4"><c r="A4" s="1"><v>8</v></c></row></sheetData></worksheet>"""
        );
    }

    /// <summary>
    /// 直接读取未压缩内容
    /// </summary>
    /// <param name="zip">工作簿</param>
    /// <param name="name">部件名称</param>
    /// <returns>原始字节</returns>
    private static byte[] Bytes(ZipArchive zip, string name)
    {
        using var input = zip.GetEntry(name)!.Open();
        using var result = new MemoryStream();
        input.CopyTo(result);
        return result.ToArray();
    }

    /// <summary>
    /// 解析样本部件
    /// </summary>
    /// <param name="zip">工作簿</param>
    /// <param name="name">部件名称</param>
    /// <returns>根节点</returns>
    private static XElement Xml(ZipArchive zip, string name)
    {
        using var input = zip.GetEntry(name)!.Open();
        return XElement.Load(input);
    }

    /// <summary>
    /// 定位指定地址的唯一单元格
    /// </summary>
    /// <param name="root">工作表</param>
    /// <param name="address">单元格地址</param>
    /// <returns>单元格节点</returns>
    private static XElement Find(XElement root, string address) =>
        root.Descendants(X + "c").Single(e => (string?)e.Attribute("r") == address);
    #endregion
}
