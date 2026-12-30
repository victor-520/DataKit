using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace DataKit.Csv;

/// <summary>
/// 单路径持续追加会话，缓冲模式下写入返回只代表已入队，释放时排空并传播失败
/// </summary>
/// <typeparam name="T">固定映射的记录类型</typeparam>
public sealed class CsvWriteSession<T> : IDisposable, IAsyncDisposable
{
    #region Field
    /// <summary>
    /// 生产端串行执行转换和接收，禁止在转换器中重入
    /// </summary>
    private readonly SemaphoreSlim producer = new(1, 1);

    /// <summary>
    /// 协调后台提交、主动刷新和关闭
    /// </summary>
    private readonly SemaphoreSlim consumer = new(1, 1);

    /// <summary>
    /// 已编码的待写记录，兼作状态监视器
    /// </summary>
    private readonly Queue<byte[]> queue = new();

    /// <summary>
    /// 队列空位，直接模式不分配
    /// </summary>
    private readonly SemaphoreSlim? slots;

    /// <summary>
    /// 合并唤醒通知，避免为每条记录创建定时任务
    /// </summary>
    private readonly SemaphoreSlim wake = new(0, 1);

    /// <summary>
    /// 停止接收时唤醒等待空位的生产者
    /// </summary>
    private readonly CancellationTokenSource stopping = new();

    /// <summary>
    /// 当前批次首条记录的等待时间
    /// </summary>
    private readonly Stopwatch age = new();

    /// <summary>
    /// 会话配置，期间不可修改
    /// </summary>
    private readonly CsvSessionOptions settings;

    /// <summary>
    /// 编码和文件资源
    /// </summary>
    private readonly CsvSessionFile file;

    /// <summary>
    /// 仅在缓冲或定时刷新启用时运行
    /// </summary>
    private readonly Task worker;

    /// <summary>
    /// 所有关闭请求共享同一个结束结果
    /// </summary>
    private Task? closing;

    /// <summary>
    /// 重入保护，仅覆盖同步用户回调
    /// </summary>
    [ThreadStatic]
    private static CsvWriteSession<T>? callback;
    #endregion

    #region Prop
    /// <summary>
    /// 容量较小时无需等待不可达的批量阈值
    /// </summary>
    private int Limit => Math.Min(settings.BatchSize, settings.Capacity);

    /// <summary>
    /// 本次打开实际验证的历史逻辑行数，含表头
    /// </summary>
    public long ValidatedRows => file.History;

    /// <summary>
    /// 已接收的累计行数，不含历史、表头及拒绝项
    /// </summary>
    public long Accepted => Interlocked.Read(ref accepted);
    private long accepted;

    /// <summary>
    /// 已交给文件流的完整记录数，可能仍在进程缓冲中
    /// </summary>
    public long Written => file.Written;

    /// <summary>
    /// 含正在写入与失败后尚未确认写完的记录
    /// </summary>
    public long Pending => Math.Max(0, Accepted - Written);

    /// <summary>
    /// 最近一次成功刷新覆盖的记录数
    /// </summary>
    public long Flushed => file.Flushed;

    /// <summary>
    /// 最近一次成功调用磁盘同步覆盖的记录数，不保证断电安全
    /// </summary>
    public long DiskSynced => file.Synced;

    /// <summary>
    /// 首次终止会话的异常，正常运行时为空
    /// </summary>
    public Exception? Failure => Volatile.Read(ref failure);
    private Exception? failure;
    #endregion

    #region Ctor
    /// <summary>
    /// 按配置启动一个可等待的消费任务
    /// </summary>
    /// <param name="file">已校验的文件</param>
    /// <param name="settings">固定设置</param>
    private CsvWriteSession(CsvSessionFile file, CsvSessionOptions settings)
    {
        this.settings = settings;
        this.file = file;
        if (settings.Capacity > 0)
            slots = new SemaphoreSlim(settings.Capacity, settings.Capacity);
        worker =
            slots != null || settings.FlushInterval != TimeSpan.Zero
                ? Task.Run(Pump)
                : Task.CompletedTask;
    }
    #endregion

    #region Override IDisposable
    /// <summary>
    /// 停止接收并等待排空和关闭，失败时重抛原异常
    /// </summary>
    public void Dispose() => CompleteAsync().GetAwaiter().GetResult();
    #endregion

    #region Override IAsyncDisposable
    /// <summary>
    /// 异步停止接收并释放文件
    /// </summary>
    /// <returns>与所有关闭调用共享的完成结果</returns>
    public ValueTask DisposeAsync() => new(CompleteAsync());
    #endregion

    #region 生命周期
    /// <summary>
    /// 创建写入会话
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="schema">可选表结构</param>
    /// <param name="settings">会话参数</param>
    /// <param name="token">打开取消令牌</param>
    /// <returns>独占会话</returns>
    internal static async Task<CsvWriteSession<T>> Open(
        string path,
        DataTable? schema,
        CsvSessionOptions settings,
        CancellationToken token
    )
    {
        var target = await CsvSessionFile
            .Open(path, typeof(T), schema, settings, token)
            .ConfigureAwait(false);
        try
        {
            return new CsvWriteSession<T>(target, settings);
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 停止接收、排空并刷新关闭，重复调用共享首次结果
    /// </summary>
    /// <returns>包含后台及关闭异常的完成任务</returns>
    public Task CompleteAsync()
    {
        CheckCallback();
        lock (queue)
        {
            if (closing != null)
                return closing;
            stopping.Cancel();
            Signal();
            return closing = Task.Run(Close);
        }
    }

    /// <summary>
    /// 等待生产者和消费任务退出，再提交尾批并始终释放文件
    /// </summary>
    /// <returns>关闭结果</returns>
    private async Task Close()
    {
        await producer.WaitAsync().ConfigureAwait(false);
        try
        {
            await worker.ConfigureAwait(false);
            ThrowFailure();
            await Drain(int.MaxValue).ConfigureAwait(false);
            file.Flush(settings.FlushToDisk);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            try
            {
                file.Dispose();
            }
            catch (Exception ex)
            {
                if (Failure is Exception primary)
                    primary.Data["DataKit.DisposeError"] = ex;
                else
                    Fail(ex);
            }
            producer.Release();
        }
        ThrowFailure();
    }

    /// <summary>
    /// 记录首次终止故障并唤醒等待者
    /// </summary>
    /// <param name="error">文件或后台异常</param>
    private void Fail(Exception error)
    {
        lock (queue)
        {
            failure ??= error;
            stopping.Cancel();
            Signal();
        }
    }

    /// <summary>
    /// 原样传播首次故障
    /// </summary>
    private void ThrowFailure()
    {
        if (Failure is Exception error)
            ExceptionDispatchInfo.Capture(error).Throw();
    }

    /// <summary>
    /// 拒绝已停止会话的新操作
    /// </summary>
    private void CheckOpen()
    {
        ThrowFailure();
        if (stopping.IsCancellationRequested)
            throw new ObjectDisposedException(nameof(CsvWriteSession<T>));
    }

    /// <summary>
    /// 防止同步回调等待自己所持有的信号量
    /// </summary>
    private void CheckCallback()
    {
        if (callback == this)
            throw new InvalidOperationException("写入回调不允许重入同一会话。");
    }
    #endregion

    #region 记录接收
    /// <summary>
    /// 同步提交一条记录，队满时等待
    /// </summary>
    /// <param name="item">非空记录</param>
    /// <param name="token">接收前取消令牌</param>
    public void Write(T item, CancellationToken token = default) =>
        WriteAsync(item, token).GetAwaiter().GetResult();

    /// <summary>
    /// 异步等待容量并提交记录，缓冲模式只确认接收
    /// </summary>
    /// <param name="item">非空记录</param>
    /// <param name="token">接收前取消令牌</param>
    /// <returns>接收任务</returns>
    public async ValueTask WriteAsync(T item, CancellationToken token = default) =>
        await Submit(item, true, token).ConfigureAwait(false);

    /// <summary>
    /// 生产端忙或队列已满时立即拒绝，直接模式仍需执行文件写入
    /// </summary>
    /// <param name="item">非空记录</param>
    /// <returns>已接收返回 true，拒绝返回 false，故障直接抛出</returns>
    public bool TryWrite(T item) => Submit(item, false, default).GetAwaiter().GetResult();

    /// <summary>
    /// 逐条提交同步序列，失败前已接收的前缀保留
    /// </summary>
    /// <param name="rows">记录来源</param>
    /// <param name="token">逐条检查的取消令牌</param>
    public void WriteBatch(IEnumerable<T> rows, CancellationToken token = default)
    {
        CheckOpen();
        token.ThrowIfCancellationRequested();
        foreach (var row in rows ?? throw new ArgumentNullException(nameof(rows)))
            Write(row, token);
    }

    /// <summary>
    /// 逐条异步提交同步序列
    /// </summary>
    /// <param name="rows">记录来源</param>
    /// <param name="token">逐条检查的取消令牌</param>
    /// <returns>整批接收任务，失败不回滚前缀</returns>
    public async Task WriteBatchAsync(IEnumerable<T> rows, CancellationToken token = default)
    {
        CheckOpen();
        token.ThrowIfCancellationRequested();
        foreach (var row in rows ?? throw new ArgumentNullException(nameof(rows)))
            await WriteAsync(row, token).ConfigureAwait(false);
    }

    /// <summary>
    /// 逐条消费异步序列，枚举期间不持有会话锁
    /// </summary>
    /// <param name="rows">异步记录来源</param>
    /// <param name="token">传递给数据源及接收端的取消令牌</param>
    /// <returns>整批接收任务，失败不回滚前缀</returns>
    public async Task WriteBatchAsync(IAsyncEnumerable<T> rows, CancellationToken token = default)
    {
        CheckOpen();
        token.ThrowIfCancellationRequested();
        if (rows == null)
            throw new ArgumentNullException(nameof(rows));
        await foreach (var row in rows.WithCancellation(token).ConfigureAwait(false))
            await WriteAsync(row, token).ConfigureAwait(false);
    }

    /// <summary>
    /// 为单条记录获取空位并在转换成功后按序接收
    /// </summary>
    /// <param name="item">待转换记录</param>
    /// <param name="wait">忙时是否等待</param>
    /// <param name="token">接收前取消令牌</param>
    /// <returns>是否已接收</returns>
    private async ValueTask<bool> Submit(T item, bool wait, CancellationToken token)
    {
        CheckCallback();
        CheckOpen();
        if (wait)
            await producer.WaitAsync(token).ConfigureAwait(false);
        else if (!producer.Wait(0))
            return false;
        bool reserved = false;
        try
        {
            CheckOpen();
            if (slots != null)
            {
                if (!slots.Wait(0))
                {
                    if (!wait)
                        return false;
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                        token,
                        stopping.Token
                    );
                    try
                    {
                        await slots.WaitAsync(linked.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        token.ThrowIfCancellationRequested();
                        CheckOpen();
                        throw;
                    }
                }
                reserved = true;
            }
            token.ThrowIfCancellationRequested();
            byte[] row;
            var previous = callback;
            callback = this;
            try
            {
                row = file.Prepare(item!, Accepted + 1);
            }
            finally
            {
                callback = previous;
            }
            token.ThrowIfCancellationRequested();
            lock (queue)
            {
                CheckOpen();
                if (slots != null)
                {
                    queue.Enqueue(row);
                    reserved = false;
                    if (queue.Count == 1)
                        age.Restart();
                    if (queue.Count == 1 || queue.Count == Limit)
                        Signal();
                }
                Interlocked.Increment(ref accepted);
            }
            if (slots == null)
            {
                await consumer.WaitAsync().ConfigureAwait(false);
                try
                {
                    ThrowFailure();
                    await Append(row).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Fail(ex);
                    throw;
                }
                finally
                {
                    consumer.Release();
                }
            }
            return true;
        }
        finally
        {
            if (reserved)
                slots!.Release();
            producer.Release();
        }
    }
    #endregion

    #region 刷新与后台消费
    /// <summary>
    /// 排空已接收记录并刷新
    /// </summary>
    /// <param name="toDisk">是否额外请求磁盘同步</param>
    /// <param name="token">刷新开始前的取消令牌</param>
    public void Flush(bool toDisk = false, CancellationToken token = default) =>
        FlushAsync(toDisk, token).GetAwaiter().GetResult();

    /// <summary>
    /// 暂停接收并排空此前记录，开始提交后不再取消
    /// </summary>
    /// <param name="toDisk">是否额外请求磁盘同步</param>
    /// <param name="token">等待期间取消令牌</param>
    /// <returns>刷新结果</returns>
    public async Task FlushAsync(bool toDisk = false, CancellationToken token = default)
    {
        CheckCallback();
        CheckOpen();
        await producer.WaitAsync(token).ConfigureAwait(false);
        try
        {
            CheckOpen();
            await consumer.WaitAsync(token).ConfigureAwait(false);
            try
            {
                ThrowFailure();
                await Drain(int.MaxValue).ConfigureAwait(false);
                file.Flush(toDisk || settings.FlushToDisk);
            }
            catch (Exception ex)
            {
                Fail(ex);
                throw;
            }
            finally
            {
                consumer.Release();
            }
        }
        finally
        {
            producer.Release();
        }
    }

    /// <summary>
    /// 在队列锁内合并待处理信号
    /// </summary>
    private void Signal()
    {
        if (wake.CurrentCount == 0)
            wake.Release();
    }

    /// <summary>
    /// 按最早的凑批或刷新期限唤醒，空闲且未配置定时时不轮询
    /// </summary>
    /// <returns>结束或故障后完成的任务</returns>
    private async Task Pump()
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                int delay = Timeout.Infinite;
                bool due = false;
                lock (queue)
                {
                    if (queue.Count > 0)
                    {
                        delay = Math.Max(
                            0,
                            (int)Math.Ceiling((settings.MaxWait - age.Elapsed).TotalMilliseconds)
                        );
                        due = queue.Count >= Limit || delay == 0;
                    }
                }
                if (settings.FlushInterval != TimeSpan.Zero)
                {
                    int remaining = Math.Max(
                        0,
                        (int)Math.Ceiling((settings.FlushInterval - file.Elapsed).TotalMilliseconds)
                    );
                    delay = delay < 0 ? remaining : Math.Min(delay, remaining);
                }
                if (!due && delay != 0)
                {
                    await wake.WaitAsync(delay).ConfigureAwait(false);
                    continue;
                }
                await consumer.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (stopping.IsCancellationRequested)
                        return;
                    if (due)
                        await Drain(Limit).ConfigureAwait(false);
                    if (
                        settings.FlushInterval != TimeSpan.Zero
                        && file.Elapsed >= settings.FlushInterval
                    )
                    {
                        if (Written != Flushed)
                            file.Flush(settings.FlushToDisk);
                        else
                            file.ResetClock();
                    }
                }
                catch (Exception ex)
                {
                    Fail(ex);
                    return;
                }
                finally
                {
                    consumer.Release();
                }
            }
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>
    /// 顺序提交一批，成功写入后才归还空位
    /// </summary>
    /// <param name="count">本轮最多处理条数</param>
    /// <returns>当前批次的写入结果</returns>
    private async ValueTask Drain(int count)
    {
        while (count-- > 0)
        {
            byte[] row;
            lock (queue)
            {
                if (queue.Count == 0)
                    return;
                row = queue.Dequeue();
            }
            await Append(row).ConfigureAwait(false);
            slots!.Release();
        }
    }

    /// <summary>
    /// 标记轮换回调的同步调用范围
    /// </summary>
    /// <param name="row">已编码记录</param>
    /// <returns>不可中途取消的文件提交</returns>
    private ValueTask Append(byte[] row)
    {
        var previous = callback;
        callback = this;
        try
        {
            return file.Append(row);
        }
        finally
        {
            callback = previous;
        }
    }
    #endregion
}
