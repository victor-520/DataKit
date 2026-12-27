using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;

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
        options ??= new();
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
                    var item = layout.Read(row, get, () => new T()!);
                    if (item != null && !visit(row, (T)item))
                        break;
                }
            },
            token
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
