using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core.IO;

namespace DataKit.Excel;

/// <summary>
/// 管理工作簿读写期间的流所有权
/// </summary>
public sealed class ExcelService : IExcelService
{
    #region Override IExcelService
    /// <inheritdoc cref="IExcelService.Create()" />
    public ExcelWorkbook Create() => new ExcelWorkbook();

    /// <inheritdoc cref="IExcelService.Open(string,CancellationToken)" />
    public ExcelWorkbook Open(string path, CancellationToken token = default) =>
        OpenAsync(path, token).GetAwaiter().GetResult();

    /// <inheritdoc cref="IExcelService.OpenAsync(string,CancellationToken)" />
    public Task<ExcelWorkbook> OpenAsync(string path, CancellationToken token = default) =>
        ExcelCodec.OpenAsync(path, token);

    /// <inheritdoc cref="IExcelService.Open(Stream,bool,CancellationToken)" />
    public ExcelWorkbook Open(
        Stream stream,
        bool leaveOpen = true,
        CancellationToken token = default
    ) => OpenAsync(stream, leaveOpen, token).GetAwaiter().GetResult();

    /// <inheritdoc cref="IExcelService.OpenAsync(Stream,bool,CancellationToken)" />
    public Task<ExcelWorkbook> OpenAsync(
        Stream stream,
        bool leaveOpen = true,
        CancellationToken token = default
    ) => ExcelCodec.OpenAsync(stream, leaveOpen, token);

    /// <inheritdoc cref="IExcelService.Save(string,ExcelWorkbook,FileSaveOptions,CancellationToken)" />
    public void Save(
        string path,
        ExcelWorkbook workbook,
        FileSaveOptions? options = null,
        CancellationToken token = default
    ) => SaveAsync(path, workbook, options, token).GetAwaiter().GetResult();

    /// <inheritdoc cref="IExcelService.SaveAsync(string,ExcelWorkbook,FileSaveOptions,CancellationToken)" />
    public Task SaveAsync(
        string path,
        ExcelWorkbook workbook,
        FileSaveOptions? options = null,
        CancellationToken token = default
    ) => ExcelCodec.SaveAsync(path, workbook, options, token);

    /// <inheritdoc cref="IExcelService.Save(Stream,ExcelWorkbook,bool,CancellationToken)" />
    public void Save(
        Stream stream,
        ExcelWorkbook workbook,
        bool leaveOpen = true,
        CancellationToken token = default
    ) => SaveAsync(stream, workbook, leaveOpen, token).GetAwaiter().GetResult();

    /// <inheritdoc cref="IExcelService.SaveAsync(Stream,ExcelWorkbook,bool,CancellationToken)" />
    public Task SaveAsync(
        Stream stream,
        ExcelWorkbook workbook,
        bool leaveOpen = true,
        CancellationToken token = default
    ) =>
        StreamGuard.UseAsync(
            stream,
            FileAccess.Write,
            (s, t) => ExcelCodec.WriteAsync(s, workbook, t),
            token,
            leaveOpen
        );
    #endregion
}
