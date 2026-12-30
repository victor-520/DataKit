using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DataKit.Core.IO;

/// <summary>
/// 统一管理文件句柄、同路径写入和安全提交
/// </summary>
internal static class DataFile
{
    #region Field
    /// <summary>
    /// 仅保留正在写入或等待写入的路径，计数包含等待者
    /// </summary>
    private static readonly Dictionary<string, (SemaphoreSlim Gate, int Users)> Writers = new(
        StringComparer.OrdinalIgnoreCase
    );

    /// <summary>
    /// 持续会话预留的规范路径，与普通写入登记共用同一监视器
    /// </summary>
    private static readonly HashSet<string> Sessions = new(StringComparer.OrdinalIgnoreCase);
    #endregion


    #region 文件读取
    /// <summary>
    /// 在回调结束时关闭文件，允许其他读取者并发访问
    /// </summary>
    /// <param name="path">非空文件路径</param>
    /// <param name="read">仅读取本次回调中的流</param>
    /// <param name="token">取消令牌</param>
    /// <returns>表示读取与释放的任务</returns>
    /// <exception cref="FileNotFoundException">文件不存在</exception>
    /// <exception cref="DirectoryNotFoundException">父目录不存在</exception>
    /// <exception cref="IOException">文件被独占或读取失败</exception>
    internal static Task ReadAsync(
        string path,
        Func<Stream, CancellationToken, Task> read,
        CancellationToken token = default
    )
    {
        var fullPath = GetFilePath(path);
        if (read == null)
            throw new ArgumentNullException(nameof(read));
        token.ThrowIfCancellationRequested();
        var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            4096,
            true
        );
        return StreamGuard.UseAsync(stream, FileAccess.Read, read, token, leaveOpen: false);
    }
    #endregion


    #region 文件保存
    /// <summary>
    /// 按规范化路径串行保存，提交成功后不再报告取消
    /// </summary>
    /// <param name="path">目标路径，不自动创建目录</param>
    /// <param name="write">写入并刷新自建包装器的回调，不得关闭底层流或递归保存同一路径</param>
    /// <param name="options">为空时使用安全替换</param>
    /// <param name="token">等待、写入和提交前检查的取消令牌</param>
    /// <returns>表示写入与提交的任务</returns>
    /// <exception cref="DirectoryNotFoundException">父目录不存在</exception>
    /// <exception cref="IOException">文件冲突或写入失败</exception>
    /// <exception cref="OperationCanceledException">提交前响应取消</exception>
    internal static Task SaveAsync(
        string path,
        Func<Stream, CancellationToken, Task> write,
        FileSaveOptions? options = null,
        CancellationToken token = default
    )
    {
        var fullPath = GetFilePath(path);
        if (write == null)
            throw new ArgumentNullException(nameof(write));
        var mode = options?.Mode ?? FileSaveMode.SafeReplace;
        if (
            mode
            is not (FileSaveMode.CreateNew or FileSaveMode.SafeReplace or FileSaveMode.Overwrite)
        )
            throw new ArgumentOutOfRangeException(nameof(options));
        return WithWriteLockAsync(fullPath, p => WriteFileAsync(p, write, mode, token), token);
    }

    /// <summary>
    /// 在与安全替换共享的路径锁内独占打开文件，回调负责校验原文并定位追加位置
    /// </summary>
    /// <param name="path">追加文件路径</param>
    /// <param name="append">仅向原文件末尾写入的回调</param>
    /// <param name="token">等待和追加期间的取消令牌</param>
    /// <returns>追加与刷新任务，失败时尝试恢复原长度</returns>
    internal static Task AppendAsync(
        string path,
        Func<Stream, CancellationToken, Task> append,
        CancellationToken token
    )
    {
        if (append == null)
            throw new ArgumentNullException(nameof(append));
        return WithWriteLockAsync(
            GetFilePath(path),
            async p =>
            {
                using var stream = new FileStream(
                    p,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    4096,
                    true
                );
                long length = stream.Length;
                try
                {
                    await append(stream, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    await stream.FlushAsync(token).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    try
                    {
                        if (stream.Length != length)
                            stream.SetLength(length);
                    }
                    catch (Exception rollback)
                    {
                        error.Data["DataKit.RollbackError"] = rollback;
                    }
                    throw;
                }
            },
            token
        );
    }

    /// <summary>
    /// 按绝对路径串行执行写操作，最后一个使用者退出时释放锁
    /// </summary>
    /// <param name="fullPath">已校验的绝对路径</param>
    /// <param name="action">锁内操作，不可重入同一路径</param>
    /// <param name="token">等待锁的取消令牌</param>
    /// <returns>写操作与释放锁的任务</returns>
    private static async Task WithWriteLockAsync(
        string fullPath,
        Func<string, Task> action,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        SemaphoreSlim gate;
        lock (Writers)
        {
            if (Sessions.Contains(fullPath))
                throw new IOException("路径已被持续写入会话占用。");
            if (!Writers.TryGetValue(fullPath, out var entry))
                entry = (new SemaphoreSlim(1, 1), 0);
            gate = entry.Gate;
            Writers[fullPath] = (gate, entry.Users + 1);
        }
        try
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                await action(fullPath).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }
        finally
        {
            lock (Writers)
            {
                var remaining = Writers[fullPath].Users - 1;
                if (remaining == 0)
                {
                    Writers.Remove(fullPath);
                    gate.Dispose();
                }
                else
                    Writers[fullPath] = (gate, remaining);
            }
        }
    }

    /// <summary>
    /// 仅清理成功创建且尚未提交的临时文件，保留写入或提交的主异常
    /// </summary>
    /// <param name="path">绝对路径</param>
    /// <param name="write">写入回调</param>
    /// <param name="mode">已校验的保存模式</param>
    /// <param name="token">取消令牌</param>
    /// <returns>表示文件写入和提交的任务</returns>
    private static async Task WriteFileAsync(
        string path,
        Func<Stream, CancellationToken, Task> write,
        FileSaveMode mode,
        CancellationToken token
    )
    {
        bool direct = mode == FileSaveMode.Overwrite;
        if (mode == FileSaveMode.CreateNew && File.Exists(path))
            throw new IOException("目标文件已存在。");
        var output = direct
            ? path
            : Path.Combine(
                Path.GetDirectoryName(path)!,
                ".datakit-" + Guid.NewGuid().ToString("N") + ".tmp"
            );
        var stream = new FileStream(
            output,
            direct ? FileMode.Create : FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            4096,
            true
        );
        try
        {
            await StreamGuard
                .UseAsync(
                    stream,
                    FileAccess.Write,
                    async (target, ct) =>
                    {
                        await write(target, ct).ConfigureAwait(false);
                        await target.FlushAsync(ct).ConfigureAwait(false);
                    },
                    token,
                    leaveOpen: false
                )
                .ConfigureAwait(false);
            if (direct)
                return;
            token.ThrowIfCancellationRequested();
            if (mode == FileSaveMode.SafeReplace && File.Exists(path))
                File.Replace(output, path, null);
            else
                File.Move(output, path);
        }
        catch (Exception ex) when (!direct)
        {
            try
            {
                File.Delete(output);
            }
            catch (Exception cleanup)
            {
                ex.Data["DataKit.CleanupError"] = cleanup;
                ex.Data["DataKit.TempPath"] = output;
            }
            throw;
        }
    }
    #endregion


    #region 持续写入
    /// <summary>
    /// 立即预留空闲路径，禁止普通写入排队至会话结束后覆盖数据
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <returns>供打开和释放使用的绝对路径</returns>
    internal static string Reserve(string path)
    {
        var fullPath = GetFilePath(path);
        lock (Writers)
        {
            if (Writers.ContainsKey(fullPath) || !Sessions.Add(fullPath))
                throw new IOException("路径已有写入者。");
        }
        return fullPath;
    }

    /// <summary>
    /// 关闭文件或打开失败后撤销预留
    /// </summary>
    /// <param name="fullPath">成功预留的绝对路径</param>
    internal static void Release(string fullPath)
    {
        lock (Writers)
            Sessions.Remove(fullPath);
    }
    #endregion

    #region 路径校验
    /// <summary>
    /// 在打开文件前固定绝对路径并拒绝目录形式的输入
    /// </summary>
    /// <param name="path">待校验路径</param>
    /// <returns>规范化的文件路径</returns>
    private static string GetFilePath(string path)
    {
        if (path == null)
            throw new ArgumentNullException(nameof(path));
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("文件路径不能为空。", nameof(path));
        var fullPath = Path.GetFullPath(path);
        if (string.IsNullOrWhiteSpace(Path.GetFileName(fullPath)) || Directory.Exists(fullPath))
            throw new ArgumentException("路径必须指向文件。", nameof(path));
        return fullPath;
    }
    #endregion
}
