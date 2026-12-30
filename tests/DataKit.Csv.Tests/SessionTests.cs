using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using Xunit;

namespace DataKit.Csv.Tests;

/// <summary>
/// 在独立目录验证会话提交、冲突和故障边界
/// </summary>
public sealed class SessionTests : IDisposable
{
    #region Field
    /// <summary>
    /// 每例独立的合成数据目录
    /// </summary>
    private readonly string root = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")))
        .FullName;
    #endregion

    #region Prop
    /// <summary>
    /// 入口文件
    /// </summary>
    private string PathName => Path.Combine(root, "data.csv");

    /// <summary>
    /// 唯一的自定义分片名
    /// </summary>
    private string Next => Path.Combine(root, "next.csv");

    /// <summary>
    /// 用于单列数组的明确标题
    /// </summary>
    private static CsvOptions Format => new() { Headers = new[] { "Id" } };
    #endregion

    #region Override IDisposable
    /// <summary>
    /// 只移除用例创建的两个已知目标
    /// </summary>
    public void Dispose()
    {
        File.Delete(PathName);
        File.Delete(Next);
        Directory.Delete(root);
    }
    #endregion

    #region 历史与编码
    /// <summary>
    /// 核对仅标记文件、特殊字符、表头唯一性与已有行尾继承
    /// </summary>
    /// <param name="code">编码编号</param>
    /// <returns>测试任务</returns>
    [Theory]
    [InlineData(65001)]
    [InlineData(1200)]
    [InlineData(1201)]
    public async Task Preamble(int code)
    {
        var enc = Encoding.GetEncoding(code);
        File.WriteAllBytes(PathName, enc.GetPreamble());
        var format = Format;
        format.NewLine = "\n";
        format.Encoding.EmitBom = true;
        await using (
            var w = await CsvData.OpenWriterAsync<string[]>(PathName, new() { Format = format })
        )
        {
            await w.WriteAsync(new[] { "中,\"\n文" });
            w.WriteBatch(new[] { new[] { "" }, new[] { "2" } });
        }
        using (var w = CsvData.OpenWriter<string[]>(PathName, new() { Format = Format }))
        {
            Assert.Equal(4, w.ValidatedRows);
            w.Write(new[] { "3" });
        }
        Assert.Equal(
            enc.GetPreamble().Concat(enc.GetBytes("Id\n\"中,\"\"\n文\"\n\"\"\n2\n3\n")).ToArray(),
            File.ReadAllBytes(PathName)
        );
    }

    /// <summary>
    /// 校验末行补齐、字段宽度和异步批次的前缀边界
    /// </summary>
    /// <returns>异步测试</returns>
    [Fact]
    public async Task Prefix()
    {
        File.WriteAllText(PathName, "1,2");
        var format = new CsvOptions { HasHeader = false };
        await using (
            var writer = await CsvData.OpenWriterAsync<int[]>(
                PathName,
                new() { Format = format, FlushEvery = 2 }
            )
        )
        {
            await writer.WriteBatchAsync(Rows());
            Assert.Equal(2, writer.Flushed);
            Assert.Throws<DataKitException>(() =>
                writer.WriteBatch(new[] { new[] { 7, 8 }, new[] { 9 } })
            );
            Assert.Equal(3, writer.Accepted);
            await writer.FlushAsync(true);
            Assert.Equal(3, writer.DiskSynced);
            Assert.Null(writer.Failure);
        }
        Assert.Equal("1,2\r\n3,4\r\n5,6\r\n7,8\r\n", File.ReadAllText(PathName));
        static async IAsyncEnumerable<int[]> Rows()
        {
            yield return new[] { 3, 4 };
            await Task.Yield();
            yield return new[] { 5, 6 };
        }
    }

    /// <summary>
    /// 任何历史错误都应在首条新记录前失败并释放预留
    /// </summary>
    /// <param name="content">损坏样本</param>
    [Theory]
    [InlineData("B,A\n1,2")]
    [InlineData("A,B\n1,2\n3")]
    [InlineData("A,B\n1,2\n\"abc")]
    public void History(string content)
    {
        File.WriteAllText(PathName, content);
        Assert.Throws<DataKitException>(() =>
            CsvData.OpenWriter<int[]>(
                PathName,
                new() { Format = new() { Headers = new[] { "A", "B" } } }
            )
        );
        Assert.Equal(content, File.ReadAllText(PathName));
        File.WriteAllBytes(PathName, new byte[] { 0xff, 0xff });
        Assert.Equal(
            DataErrorCode.InvalidEncoding,
            Assert
                .Throws<DataKitException>(() =>
                    CsvData.OpenWriter<int[]>(PathName, new() { Format = Format })
                )
                .ErrorCode
        );
    }

    /// <summary>
    /// 拒绝无法表示的字符后继续提交合法行
    /// </summary>
    [Fact]
    public void EncodingFailure()
    {
        var format = Format;
        format.Encoding.Encoding = Encoding.ASCII;
        using (var w = CsvData.OpenWriter<string[]>(PathName, new() { Format = format }))
        {
            Assert.Equal(
                DataErrorCode.InvalidEncoding,
                Assert.Throws<DataKitException>(() => w.Write(new[] { "中" })).ErrorCode
            );
            w.Write(new[] { "ok" });
        }
        Assert.Equal("Id\r\nok\r\n", File.ReadAllText(PathName));
    }

    /// <summary>
    /// 验证表格映射及入队快照不受行复用影响
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task Table()
    {
        var t = new DataTable();
        t.Columns.Add("Id", typeof(int));
        var row = t.Rows.Add(1);
        await using (
            var w = await CsvData.OpenTableWriterAsync(PathName, t, new() { Capacity = 5 })
        )
        {
            w.Write(row);
            row[0] = 2;
            await w.WriteBatchAsync(t.Rows.Cast<DataRow>());
        }
        Assert.Equal(new[] { "Id", "1", "2" }, File.ReadAllLines(PathName));
    }
    #endregion

    #region 互斥与关闭
    /// <summary>
    /// 模拟流在两条记录之间失效，失败后不可续写且能够重开
    /// </summary>
    [Fact]
    public void Interrupted()
    {
        var w = CsvData.OpenWriter<int[]>(PathName, new() { Format = Format });
        w.Write(new[] { 1 });
        w.Flush();
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var file = w.GetType().GetField("file", flags)!.GetValue(w)!;
        ((FileStream)file.GetType().GetField("stream", flags)!.GetValue(file)!).Dispose();
        var error = Assert.Throws<ObjectDisposedException>(() => w.Write(new[] { 2 }));
        Assert.Same(error, w.Failure);
        Assert.Same(error, Assert.Throws<ObjectDisposedException>(() => w.Write(new[] { 3 })));
        Assert.Same(error, Assert.Throws<ObjectDisposedException>(w.Dispose));
        Assert.Equal(1, w.Flushed);
        CsvData.Append(PathName, new[] { new[] { 4 } }, Format);
        Assert.Equal(new[] { "Id", "1", "4" }, File.ReadAllLines(PathName));
    }

    /// <summary>
    /// 批次取消保留已提交前缀，允许继续写入
    /// </summary>
    [Fact]
    public void Recover()
    {
        using var cancel = new CancellationTokenSource();
        using (var w = CsvData.OpenWriter<int[]>(PathName, new() { Format = Format, Capacity = 8 }))
        {
            Assert.ThrowsAny<OperationCanceledException>(() => w.WriteBatch(Rows(), cancel.Token));
            Assert.Equal(1, w.Accepted);
            Assert.Null(w.Failure);
            w.Write(new[] { 3 });
        }
        Assert.Equal(new[] { "Id", "1", "3" }, File.ReadAllLines(PathName));
        IEnumerable<int[]> Rows()
        {
            yield return new[] { 1 };
            cancel.Cancel();
            yield return new[] { 2 };
        }
    }

    /// <summary>
    /// 文件独占、目录不存在、同路径冲突和释放后普通追加
    /// </summary>
    [Fact]
    public void Conflict()
    {
        Assert.Throws<DirectoryNotFoundException>(() =>
            CsvData.OpenWriter<int[]>(Path.Combine(root, "missing", "a"), new() { Format = Format })
        );
        using (File.Create(PathName))
            Assert.Throws<IOException>(() =>
                CsvData.OpenWriter<int[]>(PathName, new() { Format = Format })
            );
        using (var w = CsvData.OpenWriter<int[]>(PathName, new() { Format = Format }))
        {
            w.Write(new[] { 1 });
            Assert.Throws<IOException>(() =>
                CsvData.OpenWriter<int[]>(PathName, new() { Format = Format })
            );
            Assert.Throws<IOException>(() =>
                CsvData.Append(PathName, new[] { new[] { 2 } }, Format)
            );
            Assert.Throws<IOException>(() =>
                CsvData.Write(PathName, new[] { new[] { 2 } }, Format)
            );
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                Assert.Throws<IOException>(() => File.Delete(PathName));
                Assert.Throws<IOException>(() =>
                    File.Open(PathName, FileMode.Truncate, FileAccess.Write).Dispose()
                );
            }
        }
        CsvData.Append(PathName, new[] { new[] { 2 } }, Format);
        Assert.Equal(new[] { "Id", "1", "2" }, File.ReadAllLines(PathName));
    }

    /// <summary>
    /// 多生产者各自有序，关闭与刷新竞争后独占重开
    /// </summary>
    /// <param name="capacity">队列上限</param>
    /// <returns>测试任务</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    public async Task Concurrent(int capacity)
    {
        var w = CsvData.OpenWriter<int[]>(PathName, new() { Capacity = capacity, Format = Format });
        await Task.WhenAll(
            Enumerable
                .Range(0, 4)
                .Select(n =>
                    Task.Run(async () =>
                    {
                        for (int i = 0; i < 200; i++)
                            await w.WriteAsync(new[] { n * 200 + i });
                    })
                )
        );
        var flush = Task.Run(async () =>
        {
            try
            {
                await w.FlushAsync();
            }
            catch (ObjectDisposedException) { }
        });
        await Task.WhenAll(
            flush,
            Task.Run(w.Dispose),
            w.DisposeAsync().AsTask(),
            w.CompleteAsync()
        );
        w.Dispose();
        Assert.Throws<ObjectDisposedException>(() => w.Write(new[] { 1 }));
        Assert.Equal(800, w.Flushed);
        Assert.Equal(0, w.Pending);
        var ids = CsvData.Read<int[]>(PathName, Format).Select(r => r[0]).ToArray();
        for (int i = 0; i < 4; i++)
            Assert.Equal(Enumerable.Range(i * 200, 200), ids.Where(n => n / 200 == i));
        using var exclusive = File.Open(
            PathName,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None
        );
    }

    /// <summary>
    /// 低流量时到期提交并在无新记录时刷新
    /// </summary>
    /// <param name="capacity">队列上限</param>
    /// <returns>测试任务</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public async Task Timer(int capacity)
    {
        await using var w = CsvData.OpenWriter<int[]>(
            PathName,
            new()
            {
                Capacity = capacity,
                Format = Format,
                FlushInterval = TimeSpan.FromMilliseconds(20),
            }
        );
        w.Write(new[] { 1 });
        for (int i = 0; i < 200 && w.Flushed == 0; i++)
            await Task.Delay(10);
        Assert.Equal(1, w.Flushed);
        Assert.Equal(0, w.DiskSynced);
    }
    #endregion

    #region 轮换与背压
    /// <summary>
    /// 以旧时间戳模拟跨日，保留原件并重写标题
    /// </summary>
    [Fact]
    public void Daily()
    {
        File.WriteAllText(PathName, "Id\n1\n");
        File.SetLastWriteTime(PathName, DateTime.Today.AddDays(-2));
        using (
            var w = CsvData.OpenWriter<int[]>(
                PathName,
                new()
                {
                    Format = Format,
                    RotateDaily = true,
                    RotationPath = (_, _, _) => Next,
                }
            )
        )
            w.Write(new[] { 2 });
        Assert.Equal("Id\n1\n", File.ReadAllText(PathName));
        Assert.Equal("Id\n2\n", File.ReadAllText(Next));
    }

    /// <summary>
    /// 阻塞轮换使容量耗尽，验证拒绝、取消及关闭唤醒
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task Full()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var w = CsvData.OpenWriter<int[]>(
            PathName,
            new()
            {
                Capacity = 1,
                MaxBytes = 7,
                Format = Format,
                RotationPath = (_, _, _) =>
                {
                    entered.Set();
                    if (!release.Wait(5000))
                        throw new TimeoutException();
                    return Next;
                },
            }
        );
        try
        {
            w.Write(new[] { 1 });
            await w.WriteAsync(new[] { 2 });
            Assert.True(entered.Wait(5000));
            Assert.False(w.TryWrite(new[] { 3 }));
            using var cancel = new CancellationTokenSource();
            var pending = w.WriteAsync(new[] { 4 }, cancel.Token).AsTask();
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            var blocked = w.WriteAsync(new[] { 5 }).AsTask();
            var closing = w.CompleteAsync();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => blocked);
            release.Set();
            await closing;
            Assert.Equal(2, w.Flushed);
            Assert.Equal(new[] { "Id", "2" }, File.ReadAllLines(Next));
        }
        finally
        {
            release.Set();
            await w.DisposeAsync();
        }
    }

    /// <summary>
    /// 后台轮换冲突或权限故障应传给等待者及关闭端
    /// </summary>
    /// <param name="denied">是否模拟权限拒绝</param>
    /// <returns>测试任务</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedRotation(bool denied)
    {
        File.WriteAllText(Next, "keep");
        var w = CsvData.OpenWriter<int[]>(
            PathName,
            new()
            {
                Capacity = 1,
                MaxBytes = 7,
                Format = Format,
                RotationPath = (_, _, _) => denied ? throw new UnauthorizedAccessException() : Next,
            }
        );
        await w.WriteAsync(new[] { 1 });
        await w.WriteAsync(new[] { 2 });
        var error = await Record.ExceptionAsync(async () => await w.WriteAsync(new[] { 3 }));
        Assert.IsType(denied ? typeof(UnauthorizedAccessException) : typeof(IOException), error);
        Assert.Same(error, w.Failure);
        Assert.Same(error, await Record.ExceptionAsync(() => w.FlushAsync()));
        Assert.Same(error, await Record.ExceptionAsync(() => w.CompleteAsync()));
        Assert.Equal(1, w.Pending);
        Assert.Equal("keep", File.ReadAllText(Next));
        Assert.Equal(new[] { "Id", "1" }, File.ReadAllLines(PathName));
    }
    #endregion
}
