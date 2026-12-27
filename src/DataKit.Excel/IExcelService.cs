using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core.IO;

namespace DataKit.Excel;

/// <summary>
/// 统一工作簿读写，文件系统异常和取消沿用框架行为
/// </summary>
public interface IExcelService
{
    #region 工作簿读写
    /// <summary>
    /// 创建没有工作表的工作簿
    /// </summary>
    /// <returns>空工作簿</returns>
    ExcelWorkbook Create();

    /// <summary>
    /// 读取 xls 或 xlsx 的数据快照
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>不持有外部资源的工作簿</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、工作表或资源限额错误</exception>
    ExcelWorkbook Open(string path, CancellationToken token = default);

    /// <summary>
    /// 读取 xls 或 xlsx 的数据快照
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>读取完成后得到的工作簿快照，不持有文件句柄</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、工作表或资源限额错误</exception>
    Task<ExcelWorkbook> OpenAsync(string path, CancellationToken token = default);

    /// <summary>
    /// 读取 xls 或 xlsx 的数据快照
    /// </summary>
    /// <param name="stream">从当前位置访问的流</param>
    /// <param name="leaveOpen">默认保持打开，传 false 时即使失败也关闭</param>
    /// <param name="token">取消令牌</param>
    /// <returns>不持有外部资源的工作簿</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、工作表或资源限额错误</exception>
    ExcelWorkbook Open(Stream stream, bool leaveOpen = true, CancellationToken token = default);

    /// <summary>
    /// 读取 xls 或 xlsx 的数据快照
    /// </summary>
    /// <param name="stream">从当前位置访问的流</param>
    /// <param name="leaveOpen">默认保持打开，传 false 时即使失败也关闭</param>
    /// <param name="token">取消令牌</param>
    /// <returns>读取完成后得到的工作簿快照，不依赖输入流</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、工作表或资源限额错误</exception>
    Task<ExcelWorkbook> OpenAsync(
        Stream stream,
        bool leaveOpen = true,
        CancellationToken token = default
    );

    /// <summary>
    /// 写出 xlsx 数据快照，公式只保留缓存值
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="workbook">至少包含一张表的工作簿</param>
    /// <param name="options">默认安全替换</param>
    /// <param name="token">取消令牌</param>
    /// <exception cref="DataKit.Core.DataKitException">格式、工作表或资源限额错误</exception>
    void Save(
        string path,
        ExcelWorkbook workbook,
        FileSaveOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 写出 xlsx 数据快照，公式只保留缓存值
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="workbook">至少包含一张表的工作簿</param>
    /// <param name="options">默认安全替换</param>
    /// <param name="token">取消令牌</param>
    /// <returns>写入任务</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、工作表或资源限额错误</exception>
    Task SaveAsync(
        string path,
        ExcelWorkbook workbook,
        FileSaveOptions? options = null,
        CancellationToken token = default
    );

    /// <summary>
    /// 写出 xlsx 数据快照，公式只保留缓存值
    /// </summary>
    /// <param name="stream">从当前位置访问的流，可定位时截断旧尾部</param>
    /// <param name="workbook">至少包含一张表的工作簿</param>
    /// <param name="leaveOpen">默认保持打开，传 false 时即使失败也关闭</param>
    /// <param name="token">取消令牌</param>
    /// <exception cref="DataKit.Core.DataKitException">格式、工作表或资源限额错误</exception>
    void Save(
        Stream stream,
        ExcelWorkbook workbook,
        bool leaveOpen = true,
        CancellationToken token = default
    );

    /// <summary>
    /// 写出 xlsx 数据快照，公式只保留缓存值
    /// </summary>
    /// <param name="stream">从当前位置访问的流，可定位时截断旧尾部</param>
    /// <param name="workbook">至少包含一张表的工作簿</param>
    /// <param name="leaveOpen">默认保持打开，传 false 时即使失败也关闭</param>
    /// <param name="token">取消令牌</param>
    /// <returns>写入任务</returns>
    /// <exception cref="DataKit.Core.DataKitException">格式、工作表或资源限额错误</exception>
    Task SaveAsync(
        Stream stream,
        ExcelWorkbook workbook,
        bool leaveOpen = true,
        CancellationToken token = default
    );
    #endregion
}
