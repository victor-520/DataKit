using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.Tabular;
using DataKit.Csv;
using DataKit.Excel;
using DataKit.Json;
using Xunit;

namespace DataKit.IntegrationTests;

/// <summary>
/// 用独立输入比对严格读取、导入统计及报告
/// </summary>
public sealed class ImportTests
{
    #region 批量导入
    /// <summary>
    /// 同一批记录包含多字段错误、重复键、越界及有效行
    /// </summary>
    /// <param name="excel">是否使用工作簿输入</param>
    /// <returns>异步验收任务</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultiError(bool excel)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + (excel ? ".xlsx" : ".csv"));
        var csv = path + ".out.csv";
        var xlsx = path + ".out.xlsx";
        try
        {
            var records = new[] { "Id,Qty,Min", ",=1+1,bad", "中文,2,1", "中文,12,3", "甲,2,5" };
            if (excel)
            {
                var book = ExcelData.Create();
                var sheet = book.AddSheet("数据");
                for (int i = 0; i < records.Length; i++)
                {
                    var cells = records[i].Split(',');
                    for (int j = 0; j < cells.Length; j++)
                        sheet.SetValue(i + 1, j + 1, cells[j]);
                }
                ExcelData.Save(path, book);
                await Assert.ThrowsAsync<DataKitException>(() =>
                    ExcelRows.ReadAsync<Entry>(path, "数据", (_, _) => true)
                );
            }
            else
            {
                File.WriteAllLines(path, records);
                Assert.Throws<DataKitException>(() => CsvData.Read<Entry>(path).ToList());
            }
            var original = File.ReadAllBytes(path);
            var rules = new ImportRules<Entry>()
                .Field("Id", x => x.Id, ImportChecks.Required, "编号必填")
                .Field("Qty", x => x.Qty, ImportChecks.Range(1, 10), "数量越界")
                .Unique(x => x.Id, "Id")
                .Row(x => x.Qty >= x.Min, "数量不足");
            var options = new ImportOptions
            {
                CollectErrors = true,
                KeepValidRows = true,
                FormatRawValue = v => v.ToString(),
            };
            var result = excel
                ? await ExcelRows.ValidateAsync(path, "数据", rules, options)
                : await CsvData.ValidateAsync(path, rules, options);
            Assert.True(result.Operation.IsSuccess);
            Assert.False(result.IsPartial);
            Assert.Equal(4, result.TotalRows);
            Assert.Equal(3, result.InvalidCount);
            Assert.Equal(1, result.ValidCount);
            Assert.Equal("中文", Assert.Single(result.ValidRows).Id);
            Assert.Equal(6, result.ErrorCount);
            Assert.Equal(3, result.Errors.Count(e => e.Location.RowNumber == 2));
            var first = result.Errors[0];
            Assert.Equal(DataErrorCode.ConversionFailed, first.ErrorCode);
            Assert.Equal(path, first.FilePath);
            Assert.Equal("Qty", first.Location.MemberPath);
            Assert.Equal(2, first.Location.ColumnNumber);
            Assert.Equal(typeof(int), first.TargetType);
            Assert.Equal(excel ? "数据" : null, first.Location.SheetName);
            Assert.Contains(result.Errors, e => e.ErrorCode == DataErrorCode.DuplicateValue);
            await CsvData.WriteErrorsAsync(csv, result.Errors, _ => " @危险");
            await ExcelRows.WriteErrorsAsync(xlsx, result.Errors);
            var lines = CsvData.Read<string[]>(csv).ToList();
            Assert.Equal(6, lines.Count);
            Assert.Equal("'=1+1", lines[0][8]);
            Assert.Equal("' @危险", lines[0][10]);
            var report = ExcelData.Open(xlsx).GetSheet(1);
            Assert.Equal("ErrorCode", report.GetValue("A1"));
            Assert.Equal("'=1+1", report.GetValue("I2"));
            Assert.Equal("数量不足", report.GetValue("K7"));
            await Assert.ThrowsAsync<IOException>(() =>
                CsvData.WriteErrorsAsync(csv, result.Errors)
            );
            await Assert.ThrowsAsync<IOException>(() =>
                ExcelRows.WriteErrorsAsync(xlsx, result.Errors)
            );
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
            File.Delete(csv);
            File.Delete(xlsx);
        }
    }

    /// <summary>
    /// 文本物理行、别名、空行与列宽恢复
    /// </summary>
    /// <returns>异步验收任务</returns>
    [Fact]
    public async Task Locations()
    {
        using var input = new StringReader("Qty,编号,Min\n1,\"中,文\n甲\",0\nwrong,乙,1\n\n2,丙,0");
        var csv = new CsvOptions
        {
            Columns = new[]
            {
                new ColumnMap(0, "Id").WithInput(new[] { "编号" }),
                new ColumnMap(1, "Qty"),
                new ColumnMap(2, "Min"),
            },
        };
        var result = await CsvData.ValidateAsync<Entry>(
            input,
            validation: new() { CollectErrors = true },
            options: csv
        );
        Assert.Equal(4, result.TotalRows);
        Assert.Equal(2, result.ValidCount);
        Assert.Empty(result.ValidRows);
        Assert.Equal(2, result.ErrorCount);
        Assert.Null(result.Errors[0].RawValue);
        Assert.Equal(3, result.Errors[0].Location.RowNumber);
        Assert.Equal(4, result.Errors[0].Location.LineNumber);
        Assert.Equal(1, result.Errors[0].Location.ColumnNumber);
        Assert.Equal(DataErrorCode.ColumnMismatch, result.Errors[1].ErrorCode);
    }

    /// <summary>
    /// 错误表头和未闭引号终止，不继续解释后续内容
    /// </summary>
    /// <param name="text">异常输入</param>
    /// <param name="code">错误分类</param>
    /// <returns>异步验收任务</returns>
    [Theory]
    [InlineData("Id,Qty\nx,1", DataErrorCode.MissingColumn)]
    [InlineData("Id,Id,Min\nx,1,2", DataErrorCode.DuplicateColumn)]
    [InlineData("Id,Qty,Min\nx,1,0\n\"bad,1,0", DataErrorCode.InvalidFormat)]
    [InlineData("", DataErrorCode.MissingColumn)]
    public async Task Fatal(string text, DataErrorCode code)
    {
        using var input = new StringReader(text);
        var result = await CsvData.ValidateAsync<Entry>(
            input,
            validation: new() { CollectErrors = true }
        );
        Assert.True(result.IsPartial);
        Assert.Equal(code, result.Operation.ErrorCode);
        Assert.Equal(code, Assert.Single(result.Errors).ErrorCode);
        if (code == DataErrorCode.InvalidFormat)
            Assert.Equal(1, result.ValidCount);
    }

    /// <summary>
    /// 非法字节和损坏工作簿不能作为普通坏行恢复
    /// </summary>
    /// <returns>异步验收任务</returns>
    [Fact]
    public async Task BrokenInputs()
    {
        using var bytes = new MemoryStream(new byte[] { 0xef, 0xbb, 0xbf, 0xff });
        var invalid = await CsvData.ValidateAsync<Entry>(bytes);
        Assert.Equal(DataErrorCode.InvalidEncoding, invalid.Operation.ErrorCode);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        try
        {
            File.WriteAllText(path, "broken");
            var result = await ExcelRows.ValidateAsync<Entry>(path, "数据");
            Assert.Equal(DataErrorCode.InvalidFormat, result.Operation.ErrorCode);
            Assert.True(result.IsPartial);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// 错误预算在行内生效，回调只看到脱敏截断结果
    /// </summary>
    /// <param name="collect">是否收集多条错误</param>
    /// <param name="count">预计回调次数</param>
    /// <returns>异步验收任务</returns>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task Budget(bool collect, int count)
    {
        using var input = new StringReader("Id,Qty,Min\n中,secret,hidden\n乙,2,1");
        int calls = 0;
        var result = await CsvData.ValidateAsync<Entry>(
            input,
            validation: new()
            {
                CollectErrors = collect,
                MaxErrors = 2,
                FormatRawValue = _ => "***",
                MaxRawLength = 2,
                OnError = e =>
                {
                    Assert.Equal("**", e.RawValue);
                    calls++;
                },
            }
        );
        Assert.Equal(count, calls);
        Assert.Equal(count, result.ErrorCount);
        Assert.True(result.IsPartial);
        Assert.Equal(1, result.TotalRows);
    }

    /// <summary>
    /// 回调中请求取消时不再读取下一行
    /// </summary>
    /// <returns>异步验收任务</returns>
    [Fact]
    public async Task Cancellation()
    {
        using var cts = new CancellationTokenSource();
        using var input = new StringReader("Id,Qty,Min\na,b,c\n乙,2,1");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CsvData.ValidateAsync<Entry>(
                input,
                validation: new() { CollectErrors = true, OnError = _ => cts.Cancel() },
                token: cts.Token
            )
        );
    }
    #endregion


    #region 集合规则
    /// <summary>
    /// 配置对象、组合键和跨运行隔离
    /// </summary>
    [Fact]
    public void Config()
    {
        var rows = JsonData.Deserialize<Entry[]>(
            "[{\"Id\":\"甲\",\"Qty\":1},{\"Id\":\"甲\",\"Qty\":1}]"
        )!;
        var rules = new ImportRules<Entry>()
            .Unique(x => (x.Id, x.Qty))
            .Field("Id", x => x.Id, ImportChecks.Length(1, 3), "长度");
        for (int i = 0; i < 2; i++)
            Assert.Equal(
                DataErrorCode.DuplicateValue,
                Assert.Single(rules.Validate(rows).Errors).ErrorCode
            );
        Assert.False(ImportChecks.NotEmpty(""));
        Assert.False(ImportChecks.Required(DBNull.Value));
        Assert.False(ImportChecks.Defined((DayOfWeek)99));
        Assert.True(ImportChecks.Range(1m, 2m)(1.5m));
        Assert.True(ImportChecks.Range(DateTime.MinValue, DateTime.MaxValue)(DateTime.Today));
        Assert.True(ImportChecks.OneOf(new[] { "甲", "乙" })("甲"));
    }

    /// <summary>
    /// 表行保留列定位并隔离正则超时与宿主异常
    /// </summary>
    [Fact]
    public void Table()
    {
        using var table = new DataTable();
        table.Columns.Add("Text");
        table.Rows.Add(new string('a', 50000) + "!");
        var rules = new ImportRules<DataRow>()
            .Field(
                "Text",
                r => (string)r[0],
                ImportChecks.Matches("^(a+)+$", TimeSpan.FromMilliseconds(1)),
                "格式"
            )
            .Row(_ => throw new InvalidOperationException("sensitive"), "断言");
        var result = ImportChecks.ValidateTable(table, rules, new() { CollectErrors = true });
        Assert.Equal(DataErrorCode.ValidationTimeout, result.Errors[0].ErrorCode);
        Assert.Equal(1, result.Errors[0].Location.ColumnNumber);
        Assert.Equal(DataErrorCode.RuleFailed, result.Errors[1].ErrorCode);
        Assert.DoesNotContain("sensitive", result.Errors[1].Message);
    }

    /// <summary>
    /// 表格转换仅验证，不改变原始列类型或值
    /// </summary>
    [Fact]
    public void TableConversion()
    {
        using var table = new DataTable();
        table.Columns.Add("Qty");
        table.Rows.Add("15");
        table.Rows.Add("bad");
        var progress = new Counter();
        var result = ImportChecks.ValidateTable(
            table,
            new ImportRules<DataRow>().Convertible<int>("Qty", r => r["Qty"]),
            new() { CollectErrors = true, Progress = progress }
        );
        Assert.Equal(2, progress.Count);
        Assert.Equal(1, result.ValidCount);
        Assert.Equal(DataErrorCode.ConversionFailed, Assert.Single(result.Errors).ErrorCode);
        Assert.Equal(typeof(int), result.Errors[0].TargetType);
        Assert.Equal("15", table.Rows[0][0]);
    }

    /// <summary>
    /// 规则不能把取消误报为业务错误
    /// </summary>
    [Fact]
    public void CancelRule()
    {
        var rules = new ImportRules<int>().Row(_ => throw new OperationCanceledException(), "取消");
        Assert.ThrowsAny<OperationCanceledException>(() => rules.Validate(new[] { 1 }));
    }

    /// <summary>
    /// 验证模式不得在批次结束后保留对象引用
    /// </summary>
    [Fact]
    public void ReleaseRows()
    {
        var samples = new WeakReference[10];
        var rows = Enumerable
            .Range(0, 100000)
            .Select(i =>
            {
                var item = new Entry { Id = i.ToString() };
                if (i % 10000 == 0)
                    samples[i / 10000] = new WeakReference(item);
                return item;
            });
        var result = new ImportRules<Entry>().Validate(rows);
        GC.Collect();
        Assert.All(samples, reference => Assert.False(reference.IsAlive));
        GC.KeepAlive(result);
    }

    /// <summary>
    /// 百万条延迟输入仅计数，不持有行集合
    /// </summary>
    [Fact]
    public void LazyRows()
    {
        var rules = new ImportRules<int>().Row(v => v >= 0, "负数");
        var result = rules.Validate(Enumerable.Range(0, 1000000));
        Assert.True(result.IsValid);
        Assert.Equal(1000000, result.ValidCount);
        Assert.Empty(result.ValidRows);
    }
    #endregion


    #region 嵌套类型
    /// <summary>
    /// 同步记录最后一次进度
    /// </summary>
    private sealed class Counter : IProgress<long>
    {
        #region Prop
        /// <summary>
        /// 已扫描记录数
        /// </summary>
        internal long Count { get; private set; }
        #endregion


        #region Override IProgress
        /// <inheritdoc />
        public void Report(long value) => Count = value;
        #endregion
    }

    /// <summary>
    /// 调用方输入模型
    /// </summary>
    public sealed class Entry
    {
        #region Prop
        /// <summary>
        /// 可包含中文和换行的标识
        /// </summary>
        public string? Id { get; set; }

        /// <summary>
        /// 受范围约束的数量
        /// </summary>
        public int Qty { get; set; }

        /// <summary>
        /// 当前行下限
        /// </summary>
        public int Min { get; set; }
        #endregion
    }
    #endregion
}
