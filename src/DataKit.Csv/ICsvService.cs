using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;

namespace DataKit.Csv;

/// <summary>
/// CSV 流式读写服务，格式、列和转换错误抛出 DataKitException，取消与 I/O 异常原样传播
/// </summary>
public interface ICsvService
{
    #region 记录与表格读写
    /// <summary>
    /// 延迟逐行读取对象或一维数组，提前结束须释放枚举器
    /// </summary>
    /// <typeparam name="T">记录类型，读取对象需公共无参构造函数</typeparam>
    /// <param name="source">路径、流或文本输入，外部对象保持打开</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>不含表头的记录序列</returns>
    IEnumerable<T> Read<T>(
        CsvInput source,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步逐行读取对象或一维数组，提前结束须释放枚举器
    /// </summary>
    /// <typeparam name="T">记录类型，读取对象需公共无参构造函数</typeparam>
    /// <param name="source">路径、流或文本输入，外部对象保持打开</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>不含表头的异步记录序列</returns>
    IAsyncEnumerable<T> ReadAsync<T>(
        CsvInput source,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 读取新表，默认使用字符串列
    /// </summary>
    /// <param name="source">路径、流或文本输入，外部对象保持打开</param>
    /// <param name="schema">可选列架构，仅克隆结构</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>独立数据表</returns>
    DataTable ReadTable(
        CsvInput source,
        DataTable? schema = null,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步读取新表，默认使用字符串列
    /// </summary>
    /// <param name="source">路径、流或文本输入，外部对象保持打开</param>
    /// <param name="schema">可选列架构，仅克隆结构</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>读取完成后得到的独立数据表</returns>
    Task<DataTable> ReadTableAsync(
        CsvInput source,
        DataTable? schema = null,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 写入记录序列，逐条消费输入
    /// </summary>
    /// <typeparam name="T">记录类型，读取对象需公共无参构造函数</typeparam>
    /// <param name="target">路径、流或文本输出，外部对象保持打开</param>
    /// <param name="rows">记录序列，允许空集合，不能为 null</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    void Write<T>(
        CsvOutput target,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步写入记录序列，逐条消费输入
    /// </summary>
    /// <typeparam name="T">记录类型，读取对象需公共无参构造函数</typeparam>
    /// <param name="target">路径、流或文本输出，外部对象保持打开</param>
    /// <param name="rows">记录序列，允许空集合，不能为 null</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>写入完成任务</returns>
    Task WriteAsync<T>(
        CsvOutput target,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 逐条消费异步输入并写入目标
    /// </summary>
    /// <typeparam name="T">记录类型，读取对象需公共无参构造函数</typeparam>
    /// <param name="target">路径、流或文本输出，外部对象保持打开</param>
    /// <param name="rows">记录序列，允许空集合，不能为 null</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>写入完成任务</returns>
    Task WriteAsync<T>(
        CsvOutput target,
        IAsyncEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 写入数据表，保留调用方表对象
    /// </summary>
    /// <param name="target">路径、流或文本输出，外部对象保持打开</param>
    /// <param name="table">源数据表</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    void WriteTable(
        CsvOutput target,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步写入数据表，保留调用方表对象
    /// </summary>
    /// <param name="target">路径、流或文本输出，外部对象保持打开</param>
    /// <param name="table">源数据表</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>写入完成任务</returns>
    Task WriteTableAsync(
        CsvOutput target,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 校验原文件后追加记录序列，逐条消费输入
    /// </summary>
    /// <typeparam name="T">记录类型，读取对象需公共无参构造函数</typeparam>
    /// <param name="path">需追加的文件路径</param>
    /// <param name="rows">记录序列，允许空集合，不能为 null</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    void Append<T>(
        string path,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步校验原文件后追加记录序列，逐条消费输入
    /// </summary>
    /// <typeparam name="T">记录类型，读取对象需公共无参构造函数</typeparam>
    /// <param name="path">需追加的文件路径</param>
    /// <param name="rows">记录序列，允许空集合，不能为 null</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>写入完成任务</returns>
    Task AppendAsync<T>(
        string path,
        IEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 逐条消费异步输入并追加文件
    /// </summary>
    /// <typeparam name="T">记录类型，读取对象需公共无参构造函数</typeparam>
    /// <param name="path">需追加的文件路径</param>
    /// <param name="rows">记录序列，允许空集合，不能为 null</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>写入完成任务</returns>
    Task AppendAsync<T>(
        string path,
        IAsyncEnumerable<T> rows,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 校验原文件后追加数据表，保留调用方表对象
    /// </summary>
    /// <param name="path">需追加的文件路径</param>
    /// <param name="table">源数据表</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    void AppendTable(
        string path,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 异步校验原文件后追加数据表，保留调用方表对象
    /// </summary>
    /// <param name="path">需追加的文件路径</param>
    /// <param name="table">源数据表</param>
    /// <param name="options">格式与映射约定，缺省使用默认值</param>
    /// <param name="token">操作或枚举期间的取消令牌</param>
    /// <returns>写入完成任务</returns>
    Task AppendTableAsync(
        string path,
        DataTable table,
        CsvOptions? options = null,
        CancellationToken token = default
    );
    #endregion
}
