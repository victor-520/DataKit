using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core.IO;
using Xunit;

namespace DataKit.Core.Tests;

/// <summary>
/// 在独立目录验证文件提交、异常恢复和资源释放
/// </summary>
public sealed class DataFileTests : IDisposable
{
    #region Field
    /// <summary>
    /// 每个用例独占的临时目录
    /// </summary>
    private readonly string directory = Directory
        .CreateDirectory(
            Path.Combine(Path.GetTempPath(), "DataKit-" + Guid.NewGuid().ToString("N"))
        )
        .FullName;
    #endregion


    #region Prop
    /// <summary>
    /// 当前用例的目标路径
    /// </summary>
    private string Target => Path.Combine(directory, "data.bin");
    #endregion


    #region Override IDisposable
    /// <summary>
    /// 仅移除本用例创建的文件和空目录
    /// </summary>
    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(directory))
            File.Delete(file);
        Directory.Delete(directory);
    }
    #endregion


    #region 文件提交
    /// <summary>
    /// 模拟部分写入后的磁盘错误，核对异常、回滚、临时文件和后续重试
    /// </summary>
    /// <param name="append">为真时验证追加回滚，否则验证安全替换</param>
    /// <param name="code">模拟的 Windows 写入故障或空间不足错误码</param>
    /// <returns>重新提交并核对完成的任务</returns>
    [Theory]
    [InlineData(false, 29)]
    [InlineData(false, 112)]
    [InlineData(true, 29)]
    [InlineData(true, 112)]
    public async Task DiskFailure(bool append, int code)
    {
        File.WriteAllText(Target, "old");
        var original = File.ReadAllBytes(Target);
        var fault = new IOException("模拟磁盘错误", unchecked((int)0x80070000) | code);
        Task Fail(Stream stream, CancellationToken token)
        {
            stream.Seek(0, SeekOrigin.End);
            stream.WriteByte(7);
            stream.Flush();
            throw fault;
        }
        Assert.Same(
            fault,
            await Assert.ThrowsAsync<IOException>(() =>
                append
                    ? DataFile.AppendAsync(Target, Fail, default)
                    : DataFile.SaveAsync(Target, Fail)
            )
        );
        Assert.Equal(original, File.ReadAllBytes(Target));
        Assert.Single(Directory.GetFiles(directory));
        await DataFile.SaveAsync(Target, Write);
        using var reopened = File.Open(Target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(reopened.Length > 0);
    }

    /// <summary>
    /// 写入单个测试字节
    /// </summary>
    /// <param name="stream">写入目标</param>
    /// <param name="token">取消令牌</param>
    /// <returns>写入任务</returns>
    private static Task Write(Stream stream, CancellationToken token) =>
        stream.WriteAsync(new byte[] { 42 }, 0, 1, token);

    /// <summary>
    /// 验证新建、拒绝同名、替换和提前结束读取后释放文件
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task CreateReplaceAndRead()
    {
        var options = new FileSaveOptions { Mode = FileSaveMode.CreateNew };
        await DataFile.SaveAsync(Target, Write, options);
        await Assert.ThrowsAsync<IOException>(() => DataFile.SaveAsync(Target, Write, options));
        File.WriteAllText(Target, "old");
        await DataFile.SaveAsync(Target, Write);
        await DataFile.ReadAsync(
            Target,
            (s, _) =>
            {
                Assert.Equal(42, s.ReadByte());
                return Task.CompletedTask;
            }
        );
        using var exclusive = File.Open(
            Target,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None
        );
        Assert.Equal(1, exclusive.Length);
        Assert.Single(Directory.GetFiles(directory));
    }

    /// <summary>
    /// 验证回调失败保留原件和异常实例，直接覆盖允许截断
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task FailurePreservesOriginalUnlessDirect()
    {
        File.WriteAllText(Target, "old");
        var error = new InvalidOperationException();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DataFile.SaveAsync(
                Target,
                (s, _) =>
                {
                    s.WriteByte(2);
                    throw error;
                }
            )
        );
        Assert.Same(error, ex);
        Assert.Equal("old", File.ReadAllText(Target));
        Assert.Single(Directory.GetFiles(directory));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DataFile.SaveAsync(
                Target,
                (_, _) => throw error,
                new FileSaveOptions { Mode = FileSaveMode.Overwrite }
            )
        );
        Assert.Empty(File.ReadAllBytes(Target));
    }

    /// <summary>
    /// 验证写入后取消不发布新文件且不破坏原件
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task CancellationBeforeCommit()
    {
        using var source = new CancellationTokenSource();
        File.WriteAllText(Target, "old");
        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DataFile.SaveAsync(
                Target,
                (s, ct) =>
                {
                    s.WriteByte(1);
                    source.Cancel();
                    return Task.CompletedTask;
                },
                token: source.Token
            )
        );
        Assert.Equal(source.Token, ex.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DataFile.SaveAsync(
                Target,
                Write,
                new FileSaveOptions { Mode = FileSaveMode.Overwrite },
                source.Token
            )
        );
        Assert.Equal("old", File.ReadAllText(Target));
        Assert.Single(Directory.GetFiles(directory));
    }

    /// <summary>
    /// 验证独占句柄阻止读取与替换，失败后无临时文件
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task LockedFile()
    {
        File.WriteAllText(Target, "old");
        using (File.Open(Target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<IOException>(() =>
                DataFile.ReadAsync(Target, (_, _) => Task.CompletedTask)
            );
            await Assert.ThrowsAnyAsync<IOException>(() => DataFile.SaveAsync(Target, Write));
        }
        Assert.Equal("old", File.ReadAllText(Target));
        Assert.Single(Directory.GetFiles(directory));
    }

    /// <summary>
    /// 验证等待同一路径时取消不提前释放其他写入者的锁
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task ConcurrentWriters()
    {
        var release = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var first = DataFile.SaveAsync(Target, (_, _) => release.Task);
        using var source = new CancellationTokenSource();
        var waiting = DataFile.SaveAsync(
            Path.Combine(directory, ".", "data.bin"),
            Write,
            token: source.Token
        );
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        var last = DataFile.SaveAsync(Target, Write);
        Assert.False(last.IsCompleted);
        release.SetResult(true);
        await Task.WhenAll(first, last);
        Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(Target));
        Assert.Single(Directory.GetFiles(directory));
    }

    /// <summary>
    /// 验证新建时提交竞争不会覆盖另一写入者的文件
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task CreateNewRace()
    {
        await Assert.ThrowsAnyAsync<IOException>(() =>
            DataFile.SaveAsync(
                Target,
                (_, _) =>
                {
                    File.WriteAllText(Target, "winner");
                    return Task.CompletedTask;
                },
                new FileSaveOptions { Mode = FileSaveMode.CreateNew }
            )
        );
        Assert.Equal("winner", File.ReadAllText(Target));
        Assert.Single(Directory.GetFiles(directory));
    }

    /// <summary>
    /// 模拟清理遇到独占句柄并核对主异常及附加诊断
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task CleanupFailure()
    {
        FileStream? blocker = null;
        var original = new FormatException();
        try
        {
            var error = await Assert.ThrowsAsync<FormatException>(() =>
                DataFile.SaveAsync(
                    Target,
                    (s, _) =>
                    {
                        var path = ((FileStream)s).Name;
                        s.Dispose();
                        blocker = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                        throw original;
                    }
                )
            );
            Assert.Same(original, error);
            Assert.IsAssignableFrom<IOException>(error.Data["DataKit.CleanupError"]);
            Assert.Equal(blocker!.Name, error.Data["DataKit.TempPath"]);
            Assert.False(File.Exists(Target));
        }
        finally
        {
            blocker?.Dispose();
        }
    }
    #endregion


    #region 参数与资源
    /// <summary>
    /// 验证参数和路径错误不会创建文件或父目录
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task InvalidInputs()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => DataFile.SaveAsync(null!, Write));
        await Assert.ThrowsAsync<ArgumentNullException>(() => DataFile.SaveAsync(Target, null!));
        await Assert.ThrowsAsync<ArgumentException>(() => DataFile.SaveAsync(" ", Write));
        await Assert.ThrowsAsync<ArgumentException>(() => DataFile.SaveAsync(directory, Write));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            DataFile.SaveAsync(Target, Write, new FileSaveOptions { Mode = (FileSaveMode)99 })
        );
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            DataFile.ReadAsync(Target, (_, _) => Task.CompletedTask)
        );
        var missing = Path.Combine(directory, "missing", "data");
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            DataFile.SaveAsync(missing, Write)
        );
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            DataFile.ReadAsync(missing, (_, _) => Task.CompletedTask)
        );
        Assert.Empty(Directory.GetFileSystemEntries(directory));
    }

    /// <summary>
    /// 验证外部流默认保持打开，移交所有权后异常退出也释放
    /// </summary>
    /// <returns>表示验证过程的任务</returns>
    [Fact]
    public async Task StreamOwnership()
    {
        using var stream = new MemoryStream();
        await StreamGuard.UseAsync(stream, FileAccess.Write, Write);
        Assert.Equal(1, stream.Position);
        await Assert.ThrowsAsync<FormatException>(() =>
            StreamGuard.UseAsync(stream, FileAccess.Read, (_, _) => throw new FormatException())
        );
        Assert.True(stream.CanRead);
        await Assert.ThrowsAsync<FormatException>(() =>
            StreamGuard.UseAsync(
                stream,
                FileAccess.Read,
                (_, _) => throw new FormatException(),
                leaveOpen: false
            )
        );
        Assert.False(stream.CanRead);
        using var input = new MemoryStream(new byte[1], false);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            StreamGuard.UseAsync(input, FileAccess.Write, Write)
        );
        Assert.True(input.CanRead);
    }
    #endregion
}
