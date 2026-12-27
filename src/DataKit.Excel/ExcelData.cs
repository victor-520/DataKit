using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core.IO;

namespace DataKit.Excel;

/// <summary>
/// 通过无状态共享服务读写工作簿
/// </summary>
public static class ExcelData
{
    #region Field
    /// <summary>
    /// 复用无状态服务
    /// </summary>
    private static readonly ExcelService Service = new();
    #endregion
    #region 工作簿读写
    /// <inheritdoc cref="IExcelService.Create()" />
    public static ExcelWorkbook Create() => Service.Create();

    /// <inheritdoc cref="IExcelService.Open(string,CancellationToken)" />
    public static ExcelWorkbook Open(string path, CancellationToken token = default) =>
        Service.Open(path, token);

    /// <inheritdoc cref="IExcelService.OpenAsync(string,CancellationToken)" />
    public static Task<ExcelWorkbook> OpenAsync(string path, CancellationToken token = default) =>
        Service.OpenAsync(path, token);

    /// <inheritdoc cref="IExcelService.Open(Stream,bool,CancellationToken)" />
    public static ExcelWorkbook Open(
        Stream stream,
        bool leaveOpen = true,
        CancellationToken token = default
    ) => Service.Open(stream, leaveOpen, token);

    /// <inheritdoc cref="IExcelService.OpenAsync(Stream,bool,CancellationToken)" />
    public static Task<ExcelWorkbook> OpenAsync(
        Stream stream,
        bool leaveOpen = true,
        CancellationToken token = default
    ) => Service.OpenAsync(stream, leaveOpen, token);

    /// <inheritdoc cref="IExcelService.Save(string,ExcelWorkbook,FileSaveOptions,CancellationToken)" />
    public static void Save(
        string path,
        ExcelWorkbook workbook,
        FileSaveOptions? options = null,
        CancellationToken token = default
    ) => Service.Save(path, workbook, options, token);

    /// <inheritdoc cref="IExcelService.SaveAsync(string,ExcelWorkbook,FileSaveOptions,CancellationToken)" />
    public static Task SaveAsync(
        string path,
        ExcelWorkbook workbook,
        FileSaveOptions? options = null,
        CancellationToken token = default
    ) => Service.SaveAsync(path, workbook, options, token);

    /// <inheritdoc cref="IExcelService.Save(Stream,ExcelWorkbook,bool,CancellationToken)" />
    public static void Save(
        Stream stream,
        ExcelWorkbook workbook,
        bool leaveOpen = true,
        CancellationToken token = default
    ) => Service.Save(stream, workbook, leaveOpen, token);

    /// <inheritdoc cref="IExcelService.SaveAsync(Stream,ExcelWorkbook,bool,CancellationToken)" />
    public static Task SaveAsync(
        Stream stream,
        ExcelWorkbook workbook,
        bool leaveOpen = true,
        CancellationToken token = default
    ) => Service.SaveAsync(stream, workbook, leaveOpen, token);
    #endregion
}
