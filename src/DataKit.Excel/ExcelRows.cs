using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Core.IO;

namespace DataKit.Excel;

/// <summary>
/// 按行处理单张工作表，不创建工作簿快照。文件和解压预算沿用基础接口
/// </summary>
public static class ExcelRows
{
    #region 逐行读取
    /// <summary>
    /// 在文件打开期间逐行回调，返回假可提前结束，回调不可异步延迟取值
    /// </summary>
    /// <typeparam name="T">可构造的记录类型</typeparam>
    /// <param name="path">xls 或 xlsx 路径</param>
    /// <param name="sheet">工作表名称</param>
    /// <param name="visit">接收实际行号与独立对象</param>
    /// <param name="options">首行、首列及映射规则</param>
    /// <param name="token">逐行检查的取消令牌</param>
    /// <returns>回调及文件释放完成的任务</returns>
    public static Task ReadAsync<T>(
        string path,
        string sheet,
        Func<int, T, bool> visit,
        ExcelMapOptions? options = null,
        CancellationToken token = default
    )
        where T : new()
    {
        if (visit == null)
            throw new ArgumentNullException(nameof(visit));
        return Scan(path, sheet, visit, options ?? new(), null, token);
    }

    /// <summary>
    /// 严格读取和校验共用单遍读取与表头绑定
    /// </summary>
    /// <typeparam name="T">记录类型</typeparam>
    /// <param name="path">文件路径</param>
    /// <param name="sheet">工作表名</param>
    /// <param name="visit">严格模式访问器</param>
    /// <param name="options">工作表读取约定</param>
    /// <param name="run">可选校验状态</param>
    /// <param name="token">取消令牌</param>
    /// <returns>读取并释放文件的任务</returns>
    private static Task Scan<T>(
        string path,
        string sheet,
        Func<int, T, bool>? visit,
        ExcelMapOptions options,
        ImportRun<T>? run,
        CancellationToken token
    )
        where T : new()
    {
        options.Validate();
        return ExcelCodec.VisitAsync(
            path,
            sheet,
            reader =>
            {
                ExcelLayout? layout = null;
                Func<int, object?> get = col =>
                    col <= reader.FieldCount ? reader.GetValue(col - 1) : null;
                int row = 0;
                while (row < (options.EndRow ?? 1048576))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (!reader.Read())
                            break;
                    }
                    catch (Exception ex)
                        when (ex
                                is not (
                                    OperationCanceledException
                                    or OutOfMemoryException
                                    or DataKitException
                                )
                        )
                    {
                        throw new DataKitException(
                            DataErrorCode.InvalidFormat,
                            "无法解析工作表记录。",
                            ex,
                            path,
                            new DataErrorLocation(row + 1, sheetName: reader.Name)
                        );
                    }
                    if (++row < options.StartRow)
                        continue;
                    if (layout == null)
                    {
                        layout = new ExcelLayout(
                            typeof(T),
                            options,
                            reader.Name,
                            path,
                            header: get,
                            last: options.EndColumn
                                ?? (options.HasHeader ? reader.FieldCount : 16384)
                        );
                        if (options.HasHeader)
                            continue;
                    }
                    var item = layout.Read(row, get, () => new T()!, run);
                    if (item == null)
                        continue;
                    if (run != null)
                    {
                        run.End((T)item);
                        if (run.Stopped)
                            break;
                    }
                    else if (!visit!(row, (T)item))
                        break;
                }
                if (run != null && layout == null && options.HasHeader)
                    throw new DataKitException(
                        DataErrorCode.MissingColumn,
                        "未找到工作表表头。",
                        filePath: path,
                        location: new(options.StartRow, sheetName: reader.Name)
                    );
            },
            token,
            run != null
        );
    }
    #endregion

    #region 导入校验
    /// <summary>
    /// 单遍验证指定表，未提供映射设置时包含空行，取消时抛出异常
    /// </summary>
    /// <typeparam name="T">记录类型</typeparam>
    /// <param name="path">文件路径</param>
    /// <param name="sheet">工作表名</param>
    /// <param name="rules">导入规则</param>
    /// <param name="validation">收集和保留策略</param>
    /// <param name="options">输入与映射约定</param>
    /// <param name="token">取消令牌</param>
    /// <returns>统计、错误及按需保留的有效记录</returns>
    public static async Task<ImportResult<T>> ValidateAsync<T>(
        string path,
        string sheet,
        ImportRules<T>? rules = null,
        ImportOptions? validation = null,
        ExcelMapOptions? options = null,
        CancellationToken token = default
    )
        where T : new()
    {
        var run = new ImportRun<T>(rules, validation, path, sheet, token);
        var operation = await DataResult
            .RunAsync(
                () =>
                    Scan(path, sheet, null, options ?? new() { SkipEmptyRows = false }, run, token),
                path
            )
            .ConfigureAwait(false);
        return run.Finish(operation);
    }

    /// <summary>
    /// 新建单表 xlsx 报告，所有列按文本写入，目标存在时失败
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="errors">错误记录</param>
    /// <param name="format">自定义说明生成器</param>
    /// <param name="token">取消令牌</param>
    /// <returns>报告写入任务</returns>
    public static Task WriteErrorsAsync(
        string path,
        IEnumerable<ImportError> errors,
        Func<ImportError, string>? format = null,
        CancellationToken token = default
    )
    {
        if (errors == null)
            throw new ArgumentNullException(nameof(errors));
        var headers = ImportError.Headers;
        IEnumerable<Dictionary<string, object?>> Generate()
        {
            int count = 0;
            foreach (var fields in errors.Select(error => error.Fields(format)).Prepend(headers))
            {
                token.ThrowIfCancellationRequested();
                ExcelCodec.CheckLimit(++count, 1048576);
                var cells = new Dictionary<string, object?>();
                for (int i = 0; i < fields.Length; i++)
                {
                    ExcelWorksheet.ValidateValue(fields[i]);
                    cells.Add(headers[i], fields[i]);
                }
                yield return cells;
            }
        }
        return ExcelCodec.SaveRowsAsync(
            path,
            "Errors",
            Generate(),
            token,
            new() { Mode = FileSaveMode.CreateNew }
        );
    }
    #endregion


    #region 逐行写入
    /// <summary>
    /// 从记录序列生成单表 xlsx，压缩成品在内存校验后安全替换目标
    /// </summary>
    /// <typeparam name="T">具有公开可读属性的记录类型</typeparam>
    /// <param name="path">目标路径</param>
    /// <param name="sheet">工作表名称</param>
    /// <param name="rows">按行生成的记录</param>
    /// <param name="options">范围和列配置</param>
    /// <param name="token">取消令牌</param>
    /// <returns>文件提交任务</returns>
    public static Task WriteAsync<T>(
        string path,
        string sheet,
        IEnumerable<T> rows,
        ExcelMapOptions? options = null,
        CancellationToken token = default
    )
    {
        if (rows == null)
            throw new ArgumentNullException(nameof(rows));
        ExcelData.Create().AddSheet(sheet);
        options ??= new();
        var layout = new ExcelLayout(typeof(T), options, sheet, path);
        var keys = Enumerable
            .Range(1, options.StartColumn - 1 + layout.Maps.Length)
            .Select(i => "C" + i)
            .ToArray();
        Dictionary<string, object?> Project(object?[]? values)
        {
            var result = new Dictionary<string, object?>(keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                int index = i - options.StartColumn + 1;
                result.Add(
                    keys[i],
                    index < 0 || values == null ? null : ExcelWorksheet.ExportValue(values[index])
                );
            }
            return result;
        }
        IEnumerable<Dictionary<string, object?>> Generate()
        {
            int row = 1;
            void CheckRow()
            {
                token.ThrowIfCancellationRequested();
                if (row > (options.EndRow ?? 1048576))
                    throw new ArgumentOutOfRangeException(nameof(options), "写入行超出目标范围。");
                if ((long)row * keys.Length > 5000000)
                    throw new DataKitException(
                        DataErrorCode.ResourceLimitExceeded,
                        "逐行写入超出五百万格预算。",
                        filePath: path
                    );
            }
            while (row < options.StartRow)
            {
                CheckRow();
                yield return Project(null);
                row++;
            }
            if (options.HasHeader)
            {
                CheckRow();
                yield return Project(layout.Maps.Select(m => m.Header).ToArray());
                row++;
            }
            foreach (var item in rows)
            {
                CheckRow();
                yield return Project(
                    layout.Write(
                        row++,
                        item ?? throw new ArgumentException("记录不能为空。", nameof(rows))
                    )
                );
            }
        }
        return ExcelCodec.SaveRowsAsync(path, sheet, Generate(), token);
    }
    #endregion
}
