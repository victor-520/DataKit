# DataKit 1.0.0 公共 API 审查清单

[使用指南](使用指南.md)提供可组合的调用示例。P13 复查 `1.0.0-local.p12.1`，两个框架的公开类型和成员数与下表一致，详见[发布评估](P13发布审查.md)。

P8 从 1.0.0-alpha.1 的 Release 程序集提取 33 个公开类型和 276 个公开成员。net472 与 net8.0 的签名清单相同。此快照供 1.0.0 评审，尚未冻结。验证范围及调用约束见[阶段记录](阶段进度.md#p8-聚合包与公共-api-审查)。

| 包 | 类型 | 成员 | 调用入口 |
| --- | ---: | ---: | --- |
| DataKit.Core | 7 | 40 | 列映射、编码和保存策略、错误分类与位置 |
| DataKit.Csv | 7 | 65 | CsvData、ICsvService |
| DataKit.Excel | 10 | 87 | ExcelData、IExcelService、ExcelRows、ExcelTemplate |
| DataKit.Json | 5 | 44 | JsonData、IJsonSerializer、IJsonService |
| DataKit.Xml | 4 | 40 | XmlData、IXmlService |
| DataKit | 0 | 0 | 传递引入四个格式包 |

使用 Roslyn 读取各目标 DLL 的公开声明，按包、类型和签名排序。逐个列出构造函数（含隐式公开无参构造）、重载、转换运算符、枚举值和属性。属性只显示公开访问器并计为一个成员，不重复计算继承成员。以下为签名表示，保留可空标注、参数名、默认参数和泛型约束。配置属性的初始值、异常和流生命周期见[架构设计](架构设计.md)及包内 XML 文档。

## DataKit.Core

~~~csharp
public enum DataKit.Core.DataErrorCode
{
    ColumnMismatch = 2003,
    ConversionFailed = 2004,
    DeserializationFailed = 3002,
    DuplicateColumn = 2002,
    InvalidEncoding = 1003,
    InvalidFormat = 1001,
    InvalidSheet = 4002,
    MissingColumn = 2001,
    ResourceLimitExceeded = 5001,
    SaveFailed = 5002,
    SerializationFailed = 3001,
    SheetNotFound = 4001,
    TypeNotAllowed = 3003,
    Unknown = 0,
    UnsupportedFormat = 1002,
}

public sealed class DataKit.Core.DataErrorLocation
{
    public DataErrorLocation(long? rowNumber = null, int? columnNumber = null, string? columnName = null, string? sheetName = null, string? memberPath = null, long? lineNumber = null);
    public int? ColumnNumber { get; }
    public long? LineNumber { get; }
    public long? RowNumber { get; }
    public string? ColumnName { get; }
    public string? MemberPath { get; }
    public string? SheetName { get; }
}

public sealed class DataKit.Core.DataKitException : System.Exception
{
    public DataKit.Core.DataErrorCode ErrorCode { get; }
    public DataKit.Core.DataErrorLocation? Location { get; }
    public DataKitException(DataKit.Core.DataErrorCode errorCode, string message, System.Exception? innerException = null, string? filePath = null, DataKit.Core.DataErrorLocation? location = null);
    public string? FilePath { get; }
}

public enum DataKit.Core.IO.FileSaveMode
{
    CreateNew = 0,
    Overwrite = 2,
    SafeReplace = 1,
}

public sealed class DataKit.Core.IO.FileSaveOptions
{
    public DataKit.Core.IO.FileSaveMode Mode { get; set; }
    public FileSaveOptions();
}

public sealed class DataKit.Core.Tabular.ColumnMap
{
    public bool AsText { get; }
    public ColumnMap(int index, string memberName, string? header = null, string? format = null, bool asText = false);
    public int Index { get; }
    public string Header { get; }
    public string MemberName { get; }
    public string? Format { get; }
}

public sealed class DataKit.Core.Text.TextEncodingOptions
{
    public bool EmitBom { get; set; }
    public System.Text.Encoding? Encoding { get; set; }
    public TextEncodingOptions();
}

~~~

## DataKit.Csv

~~~csharp
public static class DataKit.Csv.CsvData
{
    public static DataKit.Csv.ICsvService Default { get; }
    public static System.Collections.Generic.IAsyncEnumerable<T> ReadAsync<T>(DataKit.Csv.CsvInput source, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Collections.Generic.IEnumerable<T> Read<T>(DataKit.Csv.CsvInput source, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Data.DataTable ReadTable(DataKit.Csv.CsvInput source, System.Data.DataTable? schema = null, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task AppendAsync<T>(string path, System.Collections.Generic.IAsyncEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task AppendAsync<T>(string path, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task AppendTableAsync(string path, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task WriteAsync<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IAsyncEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task WriteAsync<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task WriteTableAsync(DataKit.Csv.CsvOutput target, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<System.Data.DataTable> ReadTableAsync(DataKit.Csv.CsvInput source, System.Data.DataTable? schema = null, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static void Append<T>(string path, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static void AppendTable(string path, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static void Write<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public static void WriteTable(DataKit.Csv.CsvOutput target, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
}

public sealed class DataKit.Csv.CsvInput
{
    public static implicit operator DataKit.Csv.CsvInput(string value);
    public static implicit operator DataKit.Csv.CsvInput(System.IO.Stream value);
    public static implicit operator DataKit.Csv.CsvInput(System.IO.TextReader value);
}

public sealed class DataKit.Csv.CsvOptions
{
    public bool HasHeader { get; set; }
    public bool ProtectFormulas { get; set; }
    public char Delimiter { get; set; }
    public CsvOptions();
    public DataKit.Core.IO.FileSaveOptions Save { get; set; }
    public DataKit.Core.Text.TextEncodingOptions Encoding { get; set; }
    public string NewLine { get; set; }
    public string? NullToken { get; set; }
    public System.Collections.Generic.ICollection<string> Ignore { get; }
    public System.Collections.Generic.IDictionary<string, DataKit.Csv.ICsvConverter> Converters { get; }
    public System.Collections.Generic.IReadOnlyList<DataKit.Core.Tabular.ColumnMap>? Columns { get; set; }
    public System.Collections.Generic.IReadOnlyList<string>? Headers { get; set; }
    public System.Globalization.CultureInfo Culture { get; set; }
}

public sealed class DataKit.Csv.CsvOutput
{
    public static implicit operator DataKit.Csv.CsvOutput(string value);
    public static implicit operator DataKit.Csv.CsvOutput(System.IO.Stream value);
    public static implicit operator DataKit.Csv.CsvOutput(System.IO.TextWriter value);
}

public sealed class DataKit.Csv.CsvService : DataKit.Csv.ICsvService
{
    public CsvService();
    public System.Collections.Generic.IAsyncEnumerable<T> ReadAsync<T>(DataKit.Csv.CsvInput source, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Collections.Generic.IEnumerable<T> Read<T>(DataKit.Csv.CsvInput source, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Data.DataTable ReadTable(DataKit.Csv.CsvInput source, System.Data.DataTable? schema = null, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task AppendAsync<T>(string path, System.Collections.Generic.IAsyncEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task AppendAsync<T>(string path, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task AppendTableAsync(string path, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteAsync<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IAsyncEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteAsync<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteTableAsync(DataKit.Csv.CsvOutput target, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task<System.Data.DataTable> ReadTableAsync(DataKit.Csv.CsvInput source, System.Data.DataTable? schema = null, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public void Append<T>(string path, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public void AppendTable(string path, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public void Write<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    public void WriteTable(DataKit.Csv.CsvOutput target, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
}

public interface DataKit.Csv.ICsvConverter
{
    object? Parse(string text, System.Type targetType, System.Globalization.CultureInfo culture);
    string Format(object value, System.Globalization.CultureInfo culture);
}

public interface DataKit.Csv.ICsvService
{
    System.Collections.Generic.IAsyncEnumerable<T> ReadAsync<T>(DataKit.Csv.CsvInput source, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Collections.Generic.IEnumerable<T> Read<T>(DataKit.Csv.CsvInput source, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Data.DataTable ReadTable(DataKit.Csv.CsvInput source, System.Data.DataTable? schema = null, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task AppendAsync<T>(string path, System.Collections.Generic.IAsyncEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task AppendAsync<T>(string path, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task AppendTableAsync(string path, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task WriteAsync<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IAsyncEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task WriteAsync<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task WriteTableAsync(DataKit.Csv.CsvOutput target, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task<System.Data.DataTable> ReadTableAsync(DataKit.Csv.CsvInput source, System.Data.DataTable? schema = null, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    void Append<T>(string path, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    void AppendTable(string path, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    void Write<T>(DataKit.Csv.CsvOutput target, System.Collections.Generic.IEnumerable<T> rows, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
    void WriteTable(DataKit.Csv.CsvOutput target, System.Data.DataTable table, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default);
}

~~~

## DataKit.Excel

~~~csharp
public sealed class DataKit.Excel.ExcelCellStyle
{
    public bool? Bold { get; set; }
    public double? FontSize { get; set; }
    public ExcelCellStyle();
    public string? BorderColor { get; set; }
    public string? FillColor { get; set; }
    public string? FontColor { get; set; }
    public string? FontName { get; set; }
    public string? HorizontalAlignment { get; set; }
    public string? NumberFormat { get; set; }
}

public static class DataKit.Excel.ExcelData
{
    public static DataKit.Excel.ExcelWorkbook Create();
    public static DataKit.Excel.ExcelWorkbook Open(string path, System.Threading.CancellationToken token = default);
    public static DataKit.Excel.ExcelWorkbook Open(System.IO.Stream stream, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task SaveAsync(string path, DataKit.Excel.ExcelWorkbook workbook, DataKit.Core.IO.FileSaveOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task SaveAsync(System.IO.Stream stream, DataKit.Excel.ExcelWorkbook workbook, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<DataKit.Excel.ExcelWorkbook> OpenAsync(string path, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<DataKit.Excel.ExcelWorkbook> OpenAsync(System.IO.Stream stream, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    public static void Save(string path, DataKit.Excel.ExcelWorkbook workbook, DataKit.Core.IO.FileSaveOptions? options = null, System.Threading.CancellationToken token = default);
    public static void Save(System.IO.Stream stream, DataKit.Excel.ExcelWorkbook workbook, bool leaveOpen = true, System.Threading.CancellationToken token = default);
}

public sealed class DataKit.Excel.ExcelMapOptions
{
    public bool AllowMissingColumns { get; set; }
    public bool HasHeader { get; set; }
    public bool SkipEmptyRows { get; set; }
    public ExcelMapOptions();
    public int StartColumn { get; set; }
    public int StartRow { get; set; }
    public int? EndColumn { get; set; }
    public int? EndRow { get; set; }
    public System.Collections.Generic.ICollection<string> Ignore { get; }
    public System.Collections.Generic.IDictionary<string, System.Func<object?, object?>> Readers { get; }
    public System.Collections.Generic.IDictionary<string, System.Func<object?, object?>> Writers { get; }
    public System.Collections.Generic.IReadOnlyList<DataKit.Core.Tabular.ColumnMap>? Columns { get; set; }
}

public static class DataKit.Excel.ExcelRows
{
    public static System.Threading.Tasks.Task ReadAsync<T>(string path, string sheet, System.Func<int, T, bool> visit, DataKit.Excel.ExcelMapOptions? options = null, System.Threading.CancellationToken token = default) where T : new();
    public static System.Threading.Tasks.Task WriteAsync<T>(string path, string sheet, System.Collections.Generic.IEnumerable<T> rows, DataKit.Excel.ExcelMapOptions? options = null, System.Threading.CancellationToken token = default);
}

public sealed class DataKit.Excel.ExcelService : DataKit.Excel.IExcelService
{
    public DataKit.Excel.ExcelWorkbook Create();
    public DataKit.Excel.ExcelWorkbook Open(string path, System.Threading.CancellationToken token = default);
    public DataKit.Excel.ExcelWorkbook Open(System.IO.Stream stream, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    public ExcelService();
    public System.Threading.Tasks.Task SaveAsync(string path, DataKit.Excel.ExcelWorkbook workbook, DataKit.Core.IO.FileSaveOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task SaveAsync(System.IO.Stream stream, DataKit.Excel.ExcelWorkbook workbook, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task<DataKit.Excel.ExcelWorkbook> OpenAsync(string path, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task<DataKit.Excel.ExcelWorkbook> OpenAsync(System.IO.Stream stream, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    public void Save(string path, DataKit.Excel.ExcelWorkbook workbook, DataKit.Core.IO.FileSaveOptions? options = null, System.Threading.CancellationToken token = default);
    public void Save(System.IO.Stream stream, DataKit.Excel.ExcelWorkbook workbook, bool leaveOpen = true, System.Threading.CancellationToken token = default);
}

public sealed class DataKit.Excel.ExcelTemplate
{
    public DataKit.Excel.ExcelTemplateSheet GetSheet(int index);
    public DataKit.Excel.ExcelTemplateSheet GetSheet(string name);
    public static System.Threading.Tasks.Task<DataKit.Excel.ExcelTemplate> FromWorkbookAsync(DataKit.Excel.ExcelWorkbook workbook, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<DataKit.Excel.ExcelTemplate> OpenAsync(string path, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task SaveAsAsync(string path, System.Threading.CancellationToken token = default);
}

public sealed class DataKit.Excel.ExcelTemplateSheet
{
    public bool Unmerge(int row, int column);
    public DataKit.Excel.ExcelWorksheet Values { get; }
    public double AutoFitColumn(int column, double maximum = 60);
    public object? GetEffectiveValue(int row, int column);
    public string? GetFormula(int row, int column);
    public string? GetMergedRange(int row, int column);
    public System.Collections.Generic.IReadOnlyList<string> MergedRanges { get; }
    public void FreezePanes(int rows, int columns);
    public void Merge(string reference);
    public void SetAutoFilter(string reference);
    public void SetColumnWidth(int column, double width);
    public void SetRowHeight(int row, double points);
    public void SetStyle(int row, int column, DataKit.Excel.ExcelCellStyle style);
}

public sealed class DataKit.Excel.ExcelWorkbook
{
    public DataKit.Excel.ExcelWorksheet AddSheet(string name);
    public DataKit.Excel.ExcelWorksheet GetSheet(int index);
    public DataKit.Excel.ExcelWorksheet GetSheet(string name);
    public int SheetCount { get; }
    public void RemoveSheet(int index);
    public void RenameSheet(int index, string name);
}

public sealed class DataKit.Excel.ExcelWorksheet
{
    public (int FirstRow, int FirstColumn, int LastRow, int LastColumn)? UsedRange { get; }
    public bool IsCellEmpty(int row, int column);
    public bool IsColumnEmpty(int column);
    public bool IsRowEmpty(int row);
    public object? GetValue(int row, int column);
    public string Name { get; }
    public System.Collections.Generic.List<T> ReadList<T>(DataKit.Excel.ExcelMapOptions? options = null) where T : new();
    public System.Data.DataTable ReadTable(DataKit.Excel.ExcelMapOptions? options = null, System.Data.DataTable? schema = null);
    public T? GetValue<T>(int row, int column);
    public void SetValue(int row, int column, object? value);
    public void WriteRows<T>(System.Collections.Generic.IEnumerable<T> rows, DataKit.Excel.ExcelMapOptions? options = null, bool append = false);
    public void WriteTable(System.Data.DataTable table, DataKit.Excel.ExcelMapOptions? options = null, bool append = false);
}

public interface DataKit.Excel.IExcelService
{
    DataKit.Excel.ExcelWorkbook Create();
    DataKit.Excel.ExcelWorkbook Open(string path, System.Threading.CancellationToken token = default);
    DataKit.Excel.ExcelWorkbook Open(System.IO.Stream stream, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task SaveAsync(string path, DataKit.Excel.ExcelWorkbook workbook, DataKit.Core.IO.FileSaveOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task SaveAsync(System.IO.Stream stream, DataKit.Excel.ExcelWorkbook workbook, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task<DataKit.Excel.ExcelWorkbook> OpenAsync(string path, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task<DataKit.Excel.ExcelWorkbook> OpenAsync(System.IO.Stream stream, bool leaveOpen = true, System.Threading.CancellationToken token = default);
    void Save(string path, DataKit.Excel.ExcelWorkbook workbook, DataKit.Core.IO.FileSaveOptions? options = null, System.Threading.CancellationToken token = default);
    void Save(System.IO.Stream stream, DataKit.Excel.ExcelWorkbook workbook, bool leaveOpen = true, System.Threading.CancellationToken token = default);
}

~~~

## DataKit.Json

~~~csharp
public interface DataKit.Json.IJsonSerializer
{
    string Serialize<T>(T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    T? Deserialize<T>(string json, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
}

public interface DataKit.Json.IJsonService : DataKit.Json.IJsonSerializer
{
    System.Threading.Tasks.Task WriteAsync<T>(string path, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task WriteAsync<T>(System.IO.Stream stream, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task<T?> ReadAsync<T>(string path, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task<T?> ReadAsync<T>(System.IO.Stream stream, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    T? Read<T>(string path, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    T? Read<T>(System.IO.Stream stream, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    void Write<T>(string path, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    void Write<T>(System.IO.Stream stream, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
}

public static class DataKit.Json.JsonData
{
    public static string Serialize<T>(T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task WriteAsync<T>(string path, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task WriteAsync<T>(System.IO.Stream stream, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<T?> ReadAsync<T>(string path, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<T?> ReadAsync<T>(System.IO.Stream stream, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static T? Deserialize<T>(string json, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static T? Read<T>(string path, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static T? Read<T>(System.IO.Stream stream, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static void Write<T>(string path, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public static void Write<T>(System.IO.Stream stream, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
}

public sealed class DataKit.Json.JsonOptions
{
    public bool CamelCase { get; set; }
    public bool EnumAsString { get; set; }
    public bool FloatAsDecimal { get; set; }
    public bool IgnoreNulls { get; set; }
    public bool Indented { get; set; }
    public bool RejectUnknownProperties { get; set; }
    public DataKit.Core.IO.FileSaveOptions Save { get; set; }
    public DataKit.Core.Text.TextEncodingOptions Encoding { get; set; }
    public int MaxDepth { get; set; }
    public JsonOptions();
    public string? DateFormat { get; set; }
    public void AddStringConverter<T>(System.Func<T, string> format, System.Func<string, T> parse);
    public void AllowLegacyType<T>(string name);
}

public sealed class DataKit.Json.JsonService : DataKit.Json.IJsonService, DataKit.Json.IJsonSerializer
{
    public JsonService();
    public string Serialize<T>(T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteAsync<T>(string path, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteAsync<T>(System.IO.Stream stream, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task<T?> ReadAsync<T>(string path, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task<T?> ReadAsync<T>(System.IO.Stream stream, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public T? Deserialize<T>(string json, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public T? Read<T>(string path, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public T? Read<T>(System.IO.Stream stream, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public void Write<T>(string path, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
    public void Write<T>(System.IO.Stream stream, T value, DataKit.Json.JsonOptions? options = null, System.Threading.CancellationToken token = default);
}

~~~

## DataKit.Xml

~~~csharp
public interface DataKit.Xml.IXmlService
{
    string Serialize<T>(T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task WriteAsync<T>(string path, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task WriteAsync<T>(System.IO.Stream stream, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task<T?> ReadAsync<T>(string path, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    System.Threading.Tasks.Task<T?> ReadAsync<T>(System.IO.Stream stream, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    T? Deserialize<T>(string xml, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    T? Read<T>(string path, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    T? Read<T>(System.IO.Stream stream, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    void Write<T>(string path, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    void Write<T>(System.IO.Stream stream, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
}

public static class DataKit.Xml.XmlData
{
    public static string Serialize<T>(T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task WriteAsync<T>(string path, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task WriteAsync<T>(System.IO.Stream stream, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<T?> ReadAsync<T>(string path, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<T?> ReadAsync<T>(System.IO.Stream stream, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static T? Deserialize<T>(string xml, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static T? Read<T>(string path, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static T? Read<T>(System.IO.Stream stream, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static void Write<T>(string path, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static void Write<T>(System.IO.Stream stream, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
}

public sealed class DataKit.Xml.XmlOptions
{
    public bool Indent { get; set; }
    public bool OmitXmlDeclaration { get; set; }
    public DataKit.Core.IO.FileSaveOptions? Save { get; set; }
    public DataKit.Core.Text.TextEncodingOptions? Encoding { get; set; }
    public int MaxCharacters { get; set; }
    public int MaxDepth { get; set; }
    public string? DefaultNamespace { get; set; }
    public System.Xml.Serialization.XmlSerializerNamespaces? Namespaces { get; set; }
    public XmlOptions();
}

public sealed class DataKit.Xml.XmlService : DataKit.Xml.IXmlService
{
    public string Serialize<T>(T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteAsync<T>(string path, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteAsync<T>(System.IO.Stream stream, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task<T?> ReadAsync<T>(string path, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task<T?> ReadAsync<T>(System.IO.Stream stream, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public T? Deserialize<T>(string xml, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public T? Read<T>(string path, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public T? Read<T>(System.IO.Stream stream, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public void Write<T>(string path, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public void Write<T>(System.IO.Stream stream, T value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public XmlService();
}

~~~
