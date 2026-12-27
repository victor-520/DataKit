using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.Tabular;
using Xunit;
using Xunit.Abstractions;

namespace DataKit.Excel.Tests;

/// <summary>
/// 用独立模型验证多表映射、区域修改与按行文件处理
/// </summary>
public sealed class MappingTests
{
    #region Field
    /// <summary>
    /// 记录规模测试数据
    /// </summary>
    private readonly ITestOutputHelper output;
    #endregion

    #region Ctor
    /// <summary>
    /// 接收当前用例的测试日志
    /// </summary>
    /// <param name="output">测试输出</param>
    public MappingTests(ITestOutputHelper output) => this.output = output;
    #endregion

    #region 工作表映射
    /// <summary>
    /// 模拟分表设备清单和本地化表头，确保编号和布尔规则由调用端控制
    /// </summary>
    /// <returns>文件往返任务</returns>
    [Fact]
    public async Task MultiSheet()
    {
        var options = new ExcelMapOptions
        {
            StartRow = 3,
            StartColumn = 2,
            Columns = new[]
            {
                new ColumnMap(1, "Code", "编号", asText: true),
                new ColumnMap(0, "Enabled", "启用"),
            },
            Readers = { { "Enabled", v => Equals(v, "是") } },
            Writers = { { "Enabled", v => Equals(v, true) ? "是" : "否" } },
        };
        var book = ExcelData.Create();
        var sheet = book.AddSheet("轴");
        sheet.SetValue(1, 1, "说明");
        var rows = new List<Entry>
        {
            new() { Code = "0007", Enabled = true },
        };
        sheet.WriteRows(rows, options);
        sheet.WriteRows(rows, options, append: true);
        Assert.Equal("是", sheet.GetValue(4, 2));
        Assert.Equal("0007", sheet.GetValue(5, 3));
        using var table = new DataTable();
        table.Columns.Add("点号", typeof(int));
        table.Columns.Add("备注");
        table.Rows.Add(7, DBNull.Value);
        var inputs = book.AddSheet("数字输入");
        inputs.WriteTable(table);
        inputs.WriteTable(table, append: true);
        using var file = new MemoryStream();
        await ExcelData.SaveAsync(file, book);
        file.Position = 0;
        var copy = await ExcelData.OpenAsync(file);
        options.EndRow = 4;
        var item = Assert.Single(copy.GetSheet("轴").ReadList<Entry>(options));
        Assert.Equal("0007", item.Code);
        Assert.True(item.Enabled);
        using var imported = copy.GetSheet("数字输入").ReadTable(schema: table);
        Assert.Equal(2, imported.Rows.Count);
        Assert.Equal(7, imported.Rows[1][0]);
        Assert.True(imported.Rows[0].IsNull(1));
    }

    /// <summary>
    /// 更新指定矩形，保留范围外数据并检查追加标题
    /// </summary>
    [Fact]
    public void Update()
    {
        var sheet = ExcelData.Create().AddSheet("区域");
        sheet.SetValue(3, 4, "保留");
        var options = new ExcelMapOptions
        {
            StartRow = 3,
            StartColumn = 2,
            EndColumn = 3,
            HasHeader = false,
            EndRow = 3,
            Ignore = { "Enabled" },
        };
        sheet.WriteRows(
            new[]
            {
                new Entry { Code = "初始", Count = 3 },
            },
            options
        );
        sheet.WriteRows(
            new[]
            {
                new Entry { Code = "修改", Count = 7 },
            },
            options
        );
        Assert.Equal("保留", sheet.GetValue(3, 4));
        Assert.Equal(7, Assert.Single(sheet.ReadList<Entry>(options)).Count);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            sheet.WriteRows(new[] { new Entry() }, options, true)
        );
        options.HasHeader = true;
        Assert.Equal(
            DataErrorCode.ColumnMismatch,
            Assert
                .Throws<DataKitException>(() =>
                    sheet.WriteRows(new[] { new Entry() }, options, true)
                )
                .ErrorCode
        );
    }

    /// <summary>
    /// 反向标题、空行、重复和缺失列均按工作表坐标处理
    /// </summary>
    [Fact]
    public void Headers()
    {
        var sheet = ExcelData.Create().AddSheet("清单");
        sheet.SetValue(1, 1, "Count");
        sheet.SetValue(1, 2, "Code");
        sheet.SetValue(3, 1, 5);
        sheet.SetValue(3, 2, "001");
        var ex = Assert.Throws<DataKitException>(() => sheet.ReadList<Entry>());
        Assert.Equal(DataErrorCode.MissingColumn, ex.ErrorCode);
        var options = new ExcelMapOptions { AllowMissingColumns = true };
        Assert.Equal(5, Assert.Single(sheet.ReadList<Entry>(options)).Count);
        options.SkipEmptyRows = false;
        using var table = sheet.ReadTable(options);
        Assert.Equal(2, table.Rows.Count);
        Assert.True(table.Rows[0].IsNull("Code"));
        sheet.SetValue(1, 3, "Code");
        Assert.Equal(
            DataErrorCode.DuplicateColumn,
            Assert.Throws<DataKitException>(() => sheet.ReadTable()).ErrorCode
        );
        options.EndColumn = 2;
        using var limited = sheet.ReadTable(options);
        Assert.Equal(2, limited.Columns.Count);
    }

    /// <summary>
    /// 错误位置使用绝对坐标而非配置索引
    /// </summary>
    [Fact]
    public void Context()
    {
        var sheet = ExcelData.Create().AddSheet("位置");
        sheet.SetValue(4, 5, "数量");
        sheet.SetValue(6, 5, "非法");
        var options = new ExcelMapOptions
        {
            StartRow = 4,
            StartColumn = 3,
            Columns = new[] { new ColumnMap(0, "Count", "数量") },
        };
        var ex = Assert.Throws<DataKitException>(() => sheet.ReadList<Entry>(options));
        Assert.Equal(DataErrorCode.ConversionFailed, ex.ErrorCode);
        Assert.Equal(6, ex.Location!.RowNumber);
        Assert.Equal(5, ex.Location.ColumnNumber);
        Assert.Equal("数量", ex.Location.ColumnName);
        Assert.Equal("Count", ex.Location.MemberPath);
        Assert.Equal("位置", ex.Location.SheetName);
        options.Writers["Count"] = _ => throw new FormatException();
        ex = Assert.Throws<DataKitException>(() => sheet.WriteRows(new[] { new Entry() }, options));
        Assert.Equal(3, ex.Location!.ColumnNumber);
        Assert.IsType<FormatException>(ex.InnerException);
    }

    /// <summary>
    /// 无标题时忽略中间列不能使后面的数据左移
    /// </summary>
    [Fact]
    public void PositionalTable()
    {
        var sheet = ExcelData.Create().AddSheet("记录");
        sheet.SetValue(1, 1, "甲");
        sheet.SetValue(1, 2, "乙");
        sheet.SetValue(1, 3, "丙");
        using var table = sheet.ReadTable(
            new ExcelMapOptions { HasHeader = false, Ignore = { "Column2" } }
        );
        Assert.Equal("丙", table.Rows[0]["Column3"]);
        using var named = sheet.ReadTable(
            new ExcelMapOptions
            {
                HasHeader = false,
                StartColumn = 2,
                Columns = new[] { new ColumnMap(0, "Name") },
            }
        );
        Assert.Single(named.Columns.Cast<DataColumn>());
        Assert.Equal("乙", named.Rows[0]["Name"]);
    }

    /// <summary>
    /// 指定数据列类型与日期格式，导出时重排并排除其他列
    /// </summary>
    [Fact]
    public void TypedTable()
    {
        using var source = new DataTable();
        source.Columns.Add("Other");
        source.Columns.Add("Day", typeof(DateTime));
        source.Columns.Add("Id", typeof(long));
        source.Rows.Add("忽略", new DateTime(2026, 1, 1), 1234567890123456789L);
        var options = new ExcelMapOptions
        {
            Columns = new[]
            {
                new ColumnMap(0, "Id", "编号", asText: true),
                new ColumnMap(1, "Day", "日期", "yyyyMMdd"),
            },
        };
        var sheet = ExcelData.Create().AddSheet("记录");
        sheet.WriteTable(source, options);
        Assert.Equal("20260101", sheet.GetValue(2, 2));
        Assert.Equal("1234567890123456789", sheet.GetValue(2, 1));
        using var table = sheet.ReadTable(options, source);
        Assert.Equal(source.Rows[0]["Day"], table.Rows[0]["Day"]);
        Assert.True(table.Rows[0].IsNull("Other"));
    }
    #endregion

    #region 逐行文件
    /// <summary>
    /// 检查序列单次枚举、读取提前退出、取消与源文件保护
    /// </summary>
    /// <returns>文件处理任务</returns>
    [Fact]
    public async Task Streaming()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        try
        {
            int generated = 0;
            var rows = Enumerable
                .Range(1, 4)
                .Select(i => new Entry { Code = "00" + i, Count = ++generated });
            var options = new ExcelMapOptions { StartRow = 2, StartColumn = 2 };
            await ExcelRows.WriteAsync(path, "清单", rows, options);
            Assert.Equal(4, generated);
            int count = 0;
            await ExcelRows.ReadAsync<Entry>(
                path,
                "清单",
                (row, item) =>
                {
                    Assert.Equal(3, row);
                    Assert.Equal("001", item.Code);
                    Assert.Equal(1, item.Count);
                    count++;
                    return false;
                },
                options
            );
            Assert.Equal(1, count);
            var original = File.ReadAllBytes(path);
            options.Readers["Code"] = _ => throw new FormatException();
            var readError = await Assert.ThrowsAsync<DataKitException>(() =>
                ExcelRows.ReadAsync<Entry>(path, "清单", (_, _) => true, options)
            );
            Assert.Equal(path, readError.FilePath);
            Assert.Equal(3, readError.Location!.RowNumber);
            Assert.Equal(2, readError.Location.ColumnNumber);
            options.Readers.Clear();
            options.Writers["Code"] = _ => throw new FormatException();
            var error = await Assert.ThrowsAsync<DataKitException>(() =>
                ExcelRows.WriteAsync(path, "清单", rows, options)
            );
            Assert.Equal("Code", error.Location?.MemberPath);
            Assert.Equal(original, File.ReadAllBytes(path));
            using var cancel = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ExcelRows.ReadAsync<Entry>(
                    path,
                    "清单",
                    (_, _) =>
                    {
                        cancel.Cancel();
                        return true;
                    },
                    options,
                    cancel.Token
                )
            );
            using var exclusive = File.Open(
                path,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// 用递增序号校验整批行，无需缓存源集合
    /// </summary>
    /// <returns>生成和回读任务</returns>
    [Fact]
    public async Task Volume()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        try
        {
            int total = int.TryParse(
                Environment.GetEnvironmentVariable("DATAKIT_P72_ROWS"),
                out int size
            )
                ? size
                : 2000;
            var clock = Stopwatch.StartNew();
            await ExcelRows.WriteAsync(
                path,
                "批次",
                Enumerable
                    .Range(1, total)
                    .Select(i => new Entry
                    {
                        Count = i,
                        Code = "N" + i,
                        Enabled = i % 2 == 0,
                    })
            );
            long write = clock.ElapsedMilliseconds;
            clock.Restart();
            int count = 0;
            await ExcelRows.ReadAsync<Entry>(
                path,
                "批次",
                (_, item) =>
                {
                    if (item.Count != ++count)
                        throw new InvalidDataException();
                    return true;
                }
            );
            Assert.Equal(total, count);
            using var process = Process.GetCurrentProcess();
            output.WriteLine(
                $"rows={count} write={write}ms read={clock.ElapsedMilliseconds}ms bytes={new FileInfo(path).Length} peak={process.PeakWorkingSet64}"
            );
        }
        finally
        {
            File.Delete(path);
        }
    }
    #endregion

    #region 嵌套类型
    /// <summary>
    /// 不引用业务程序集的清单记录
    /// </summary>
    public sealed class Entry
    {
        #region Prop
        /// <summary>
        /// 保留前导零的编号
        /// </summary>
        public string? Code { get; set; }

        /// <summary>
        /// 数量
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// 启用状态
        /// </summary>
        public bool Enabled { get; set; }
        #endregion
    }
    #endregion
}
