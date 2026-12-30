using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using DataKit.Core.Tabular;

namespace DataKit.Core;

/// <summary>
/// 单次扫描的状态，仅暂存当前行来源及显式要求的结果
/// </summary>
/// <typeparam name="T">导入记录类型</typeparam>
internal sealed class ImportRun<T>
{
    #region Field
    /// <summary>
    /// 已隔离状态的规则序列
    /// </summary>
    private readonly ImportRules<T>.Rule[] rules;

    /// <summary>
    /// 可恢复错误停止阈值
    /// </summary>
    private readonly int limit;

    /// <summary>
    /// 采集和反馈设置
    /// </summary>
    private readonly ImportOptions options;

    /// <summary>
    /// 输入来源
    /// </summary>
    private readonly string? path;

    /// <summary>
    /// 工作表来源
    /// </summary>
    private readonly string? sheet;

    /// <summary>
    /// 每条记录和规则间的取消点
    /// </summary>
    private readonly CancellationToken token;

    /// <summary>
    /// 通过校验并要求保留的记录
    /// </summary>
    private readonly List<T> valid = new();

    /// <summary>
    /// 有界诊断
    /// </summary>
    private readonly List<ImportError> errors = new();

    /// <summary>
    /// 当前成员对应的源字段与物理列
    /// </summary>
    private readonly Dictionary<string, (int? Column, string Name, object? Raw)> cells = new();

    /// <summary>
    /// 防止对转换失败的默认值再次校验
    /// </summary>
    private readonly HashSet<string> failed = new();

    /// <summary>
    /// 当前逻辑行
    /// </summary>
    private long row;

    /// <summary>
    /// 文本起始行
    /// </summary>
    private long? line;

    /// <summary>
    /// 当前行开始前的累计错误数
    /// </summary>
    private int before;

    /// <summary>
    /// 本次结果
    /// </summary>
    private readonly ImportResult<T> result;
    #endregion


    #region Prop
    /// <summary>
    /// 达到错误阈值后不得再读取或调用转换器
    /// </summary>
    internal bool Stopped => result.IsPartial;
    #endregion


    #region Ctor
    /// <summary>
    /// 固定本次规则与错误预算
    /// </summary>
    /// <param name="source">规则配置</param>
    /// <param name="settings">本次校验选项</param>
    /// <param name="path">文件路径</param>
    /// <param name="sheet">工作表名</param>
    /// <param name="token">取消令牌</param>
    internal ImportRun(
        ImportRules<T>? source,
        ImportOptions? settings,
        string? path,
        string? sheet,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        options = settings ?? new();
        if (options.MaxErrors < 1 || options.MaxRawLength < 0)
            throw new ArgumentOutOfRangeException(nameof(settings));
        limit = options.CollectErrors ? options.MaxErrors : 1;
        this.path = path;
        this.sheet = sheet;
        this.token = token;
        rules = (source ?? new()).Factories.Select(create => create()).ToArray();
        result = new(valid, errors);
    }
    #endregion


    #region 记录校验
    /// <summary>
    /// 开始一条数据记录，清除前一行的来源
    /// </summary>
    /// <param name="number">源记录号</param>
    /// <param name="start">实际文本起始行</param>
    internal void Begin(long number, long? start = null)
    {
        token.ThrowIfCancellationRequested();
        row = number;
        line = start;
        before = errors.Count;
        cells.Clear();
        failed.Clear();
        result.TotalRows++;
    }

    /// <summary>
    /// 记录映射前的原始值，列号从一开始
    /// </summary>
    /// <param name="map">当前列绑定</param>
    /// <param name="column">从一开始的列号</param>
    /// <param name="raw">源字段值</param>
    /// <param name="title">实际表头</param>
    internal void Cell(ColumnMap map, int? column, object? raw, string? title = null)
    {
        token.ThrowIfCancellationRequested();
        cells[map.MemberName] = (column, title ?? map.Header, raw);
    }

    /// <summary>
    /// 仅在校验模式下把可恢复的转换失败记为字段错误
    /// </summary>
    /// <param name="map">当前列绑定</param>
    /// <param name="target">映射目标类型</param>
    /// <param name="error">当前错误</param>
    internal void Conversion(ColumnMap map, Type target, Exception error)
    {
        for (Exception? e = error; e != null; e = e.InnerException)
        {
            if (e is OperationCanceledException or OutOfMemoryException or AccessViolationException)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e).Throw();
        }
        failed.Add(map.MemberName);
        Report(DataErrorCode.ConversionFailed, "字段转换失败。", map.MemberName, target);
    }

    /// <summary>
    /// 列数错误时无法安全绑定该行
    /// </summary>
    /// <param name="error">当前错误</param>
    internal void Width(DataKitException error)
    {
        Add(
            new(
                error.ErrorCode,
                path,
                new(row, error.Location?.ColumnNumber, sheetName: sheet, lineNumber: line),
                null,
                null,
                error.Message
            )
        );
        Progress();
    }

    /// <summary>
    /// 运行可用规则，拒绝整行错误或部分转换结果
    /// </summary>
    /// <param name="item">正在校验的对象</param>
    internal void End(T item)
    {
        if (Stopped)
        {
            Progress();
            return;
        }
        if (item == null)
            Report(DataErrorCode.ValidationFailed, "记录不能为空。", null, null);
        else
            foreach (var rule in rules)
            {
                if (Stopped)
                    break;
                token.ThrowIfCancellationRequested();
                if (
                    failed.Count != 0
                    && (
                        rule.Member == null
                        || rule.Code == DataErrorCode.DuplicateValue
                        || failed.Contains(rule.Member)
                    )
                )
                    continue;
                object? value = null;
                var message = rule.Message;
                var code = rule.Code;
                try
                {
                    value = rule.Select(item);
                    if (rule.Test(value))
                        continue;
                    if (code == DataErrorCode.ConversionFailed)
                        failed.Add(rule.Member!);
                }
                catch (RegexMatchTimeoutException)
                {
                    message = "正则表达式匹配超时。";
                    code = DataErrorCode.ValidationTimeout;
                }
                catch (Exception ex)
                    when (ex
                            is not (
                                OperationCanceledException
                                or OutOfMemoryException
                                or AccessViolationException
                            )
                    )
                {
                    message = "自定义校验执行失败。";
                    code = DataErrorCode.RuleFailed;
                }
                Report(
                    code,
                    message,
                    rule.Member,
                    rule.Target,
                    rule.Member == null ? null : value,
                    item
                );
            }
        if (errors.Count == before)
        {
            result.ValidCount++;
            if (options.KeepValidRows)
                valid.Add(item);
        }
        Progress();
    }

    /// <summary>
    /// 同步回调后再次检查取消
    /// </summary>
    private void Progress()
    {
        options.Progress?.Report(result.TotalRows);
        token.ThrowIfCancellationRequested();
    }
    #endregion


    #region 诊断收集
    /// <summary>
    /// 优先使用映射来源，集合则使用选择器值
    /// </summary>
    /// <param name="code">错误分类</param>
    /// <param name="message">不含敏感数据的错误说明</param>
    /// <param name="member">对象成员路径</param>
    /// <param name="type">目标类型</param>
    /// <param name="raw">源字段值</param>
    /// <param name="item">正在校验的对象</param>
    private void Report(
        DataErrorCode code,
        string message,
        string? member,
        Type? type,
        object? raw = null,
        object? item = null
    )
    {
        int? column = null;
        string? title = null;
        if (member != null && cells.TryGetValue(member, out var cell))
            (column, title, raw) = cell;
        else if (member != null && item is DataRow data && data.Table.Columns.Contains(member))
        {
            column = data.Table.Columns[member]!.Ordinal + 1;
            title = member;
        }
        string? text = null;
        if (raw is not (null or DBNull) && options.MaxRawLength > 0)
        {
            text = options.FormatRawValue?.Invoke(raw);
            if (text != null && text.Length > options.MaxRawLength)
            {
                int take = options.MaxRawLength;
                if (char.IsHighSurrogate(text[take - 1]))
                    take--;
                text = text.Substring(0, take);
            }
        }
        Add(new(code, path, new(row, column, title, sheet, member, line), text, type, message));
    }

    /// <summary>
    /// 达限立即标记前缀结果
    /// </summary>
    /// <param name="error">当前错误</param>
    private void Add(ImportError error)
    {
        errors.Add(error);
        result.IsPartial = errors.Count >= limit;
        options.OnError?.Invoke(error);
        token.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// 将文件级错误并入同一报告，原始异常留在操作结果
    /// </summary>
    /// <param name="operation">输入操作结果</param>
    /// <returns>完成或提前停止的导入结果</returns>
    internal ImportResult<T> Finish(DataResult operation)
    {
        token.ThrowIfCancellationRequested();
        result.Operation = operation;
        if (!operation.IsSuccess)
        {
            if (!Stopped)
            {
                var l = operation.Location;
                Add(
                    new(
                        operation.ErrorCode!.Value,
                        operation.FilePath ?? path,
                        new(
                            l?.RowNumber,
                            l?.ColumnNumber,
                            l?.ColumnName,
                            l?.SheetName ?? sheet,
                            l?.MemberPath,
                            l?.LineNumber
                        ),
                        null,
                        null,
                        operation.Exception is DataKitException
                            ? operation.Message
                            : $"输入读取失败（{operation.ErrorCode}）。"
                    )
                );
            }
            result.IsPartial = true;
        }
        return result;
    }
    #endregion
}
