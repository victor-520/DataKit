# DataKit 1.0.0 公共 API 审查清单

P19 增加 5 个公开类型、45 个成员，双框架各 **44 个类型、418 个成员**。原严格读取和服务接口保留。详见[导入校验示例](使用指南.md#p19-导入校验与错误报告)和[提前停止与错误分类](异常与常见问题.md#p19-导入错误)。P12 旧包不包含 P19。

P18 为 Excel 增加 1 个公开类型和 22 个成员，按 P17 清单累计 **39 个类型、373 个成员**。见[区域、验证和填充示例](使用指南.md#p18-excel-区域验证和填充)。见[编码和映射示例](使用指南.md#p17-编码与探测)及[持续写入示例与提交边界](P16验证报告.md)。原服务接口签名保留。P12 旧包不含 P14 至 P18 新入口。见[阶段验证](阶段进度.md#p15-历史配置兼容性)及[调用示例](迁移指南.md#p15-历史配置互读)。

## 选择调用方式

原调用继续抛出异常。需要按错误码分支时，在操作外围使用 `DataResult.Run` 或 `RunAsync`。两者都接受静态方法或已注入的服务。下例假定已导入 `System`、`DataKit.Core` 和 `DataKit.Json`，并准备好路径和取消令牌。

~~~csharp
// 原调用。由调用层捕获文件异常或 DataKitException。
var value = await JsonData.ReadAsync<int>(path, token: token);
~~~

~~~csharp
// 可选结果模式。注入 IJsonService 时把 JsonData 换成服务变量即可。
var result = await DataResult.RunAsync(() => JsonData.ReadAsync<int>(path, token: token), path);
if (result.IsSuccess)
    Console.WriteLine(result.Value); // 0 也是成功
else
    Console.WriteLine(result.ErrorCode);
~~~

### 常用操作

下表各行独立使用，省略格式命名空间、对象模型和输入准备。集合示例需导入 System.Linq。路径写入沿用原保存策略。

| 场景 | 调用 |
| --- | --- |
| CSV 对象集合 | `DataResult.Run(() => CsvData.Write(path, rows), path)` 和 `DataResult.Run(() => CsvData.Read<Row>(path).ToList(), path)` |
| CSV 追加 | `DataResult.Run(() => CsvData.Append(path, rows), path)` 或 `await DataResult.RunAsync(() => CsvData.AppendAsync(path, rows, token: token), path)` |
| CSV DataTable | `DataResult.Run(() => CsvData.ReadTable(path), path)` 和 `DataResult.Run(() => CsvData.WriteTable(path, table), path)` |
| JSON、XML 配置 | `DataResult.Run(() => JsonData.Write(path, config), path)` 和 `DataResult.Run(() => JsonData.Read<Config>(path), path)`，XML 换用 XmlData |
| 纯文本转换 | `DataResult.Run(() => JsonData.Serialize(config))` 和 `DataResult.Run(() => XmlData.Deserialize<Config>(xml))` |
| Excel 表格 | `DataResult.Run(() => ExcelData.Open(path).GetSheet(1).ReadTable(), path)`。写入时先用 `ExcelData.Create()` 创建 book，再用 `DataResult.Run(() => { book.AddSheet("明细").WriteTable(table); ExcelData.Save(path, book); }, path)` |

CSV 的 Read 和 ReadAsync 延迟读取。只返回枚举器时，成功仅代表创建了序列。小文件可在委托内收集完整列表，大文件在委托内逐行处理，已产生的业务副作用不会回滚。

~~~csharp
// csv 为 ICsvService，Row 为调用方模型。
var imported = await DataResult.RunAsync(async () =>
{
    var rows = new System.Collections.Generic.List<Row>();
    await foreach (var row in csv.ReadAsync<Row>(path, token: token))
        rows.Add(row);
    return rows;
}, path);
~~~

### 结果与兼容性

- 成功时 IsSuccess 为 true，Message 为空字符串，ErrorCode、Exception、FilePath 和 Location 为空。Value 保留合法 null、默认值或空集合。失败时 Value 为 default，必须先判断 IsSuccess。无返回值的操作只提供 DataResult。
- 失败保留捕获到的异常对象、消息和异常链。位置来自 DataKitException。路径优先取数据异常路径或 FileNotFoundException.FileName，再取可选 filePath。路径参数只用于诊断。错误分类见[异常处理](异常与常见问题.md)。
- 令牌直接传给原操作。取消仍抛出 OperationCanceledException。Run 用于同步调用，拒绝声明为 Task 的返回类型。异步调用请传入返回 Task 的委托，避免 async void。
- 旧接口、重载、参数名、默认值和枚举值均保留。穷举 DataErrorCode 的调用方应补齐文件类分支或设置默认分支。使用新增类型时须引用包含 P14 的 Core，注意同名类型的命名空间冲突。

## 包与签名

| 包 | 类型 | 成员 | 调用入口 |
| --- | ---: | ---: | --- |
| DataKit.Core | 14 | 109 | 导入规则与结果、列映射、编码和保存策略、错误分类、位置与操作结果 |
| DataKit.Csv | 9 | 107 | CsvData、ICsvService、CsvWriteSession |
| DataKit.Excel | 11 | 111 | ExcelData、IExcelService、ExcelRows、ExcelTemplate |
| DataKit.Json | 5 | 46 | JsonData、IJsonSerializer、IJsonService |
| DataKit.Xml | 5 | 45 | XmlData、IXmlService、XmlNodes |
| DataKit | 0 | 0 | 传递引入四个格式包 |

原清单使用 Roslyn 读取各目标 DLL 的公开声明。P17 和 P19 按源码补充签名，并通过双框架 Release 程序集元数据核对各模块数量。逐个列出构造函数（含隐式公开无参构造）、重载、转换运算符、枚举值和属性。属性只显示公开访问器并计为一个成员，不重复计算继承成员。以下为签名表示，保留可空标注、参数名、默认参数和泛型约束。配置属性的初始值、异常和流生命周期见[架构设计](架构设计.md)及包内 XML 文档。

## DataKit.Core

~~~csharp
public enum DataKit.Core.DataErrorCode
{
    AccessDenied = 6003,
    ColumnMismatch = 2003,
    ConversionFailed = 2004,
    DeserializationFailed = 3002,
    DuplicateColumn = 2002,
    DuplicateValue = 7002,
    FileInUse = 6002,
    FileNotFound = 6001,
    InvalidEncoding = 1003,
    InvalidFormat = 1001,
    InvalidSheet = 4002,
    IoFailed = 6004,
    MissingColumn = 2001,
    ResourceLimitExceeded = 5001,
    RuleFailed = 7004,
    SaveFailed = 5002,
    SerializationFailed = 3001,
    SheetNotFound = 4001,
    TypeNotAllowed = 3003,
    Unknown = 0,
    UnsupportedFormat = 1002,
    ValidationFailed = 7001,
    ValidationTimeout = 7003,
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

public class DataKit.Core.DataResult
{
    public DataKit.Core.DataErrorCode? ErrorCode { get; }
    public System.Exception? Exception { get; }
    public string? FilePath { get; }
    public bool IsSuccess { get; }
    public DataKit.Core.DataErrorLocation? Location { get; }
    public string Message { get; }
    public static DataKit.Core.DataResult Run(System.Action operation, string? filePath = null);
    public static DataKit.Core.DataResult<T> Run<T>(System.Func<T> operation, string? filePath = null);
    public static System.Threading.Tasks.Task<DataKit.Core.DataResult> RunAsync(System.Func<System.Threading.Tasks.Task> operation, string? filePath = null);
    public static System.Threading.Tasks.Task<DataKit.Core.DataResult<T>> RunAsync<T>(System.Func<System.Threading.Tasks.Task<T>> operation, string? filePath = null);
}

public sealed class DataKit.Core.DataResult<T> : DataKit.Core.DataResult
{
    public T? Value { get; }
}

public static class DataKit.Core.ImportChecks
{
    public static bool Required(object? value);
    public static bool NotEmpty(string? value);
    public static System.Func<string?, bool> Length(int min, int max);
    public static System.Func<V, bool> Range<V>(V min, V max) where V : System.IComparable<V>;
    public static bool Defined<V>(V value) where V : struct, System.Enum;
    public static System.Func<V, bool> OneOf<V>(System.Collections.Generic.IEnumerable<V> values, System.Collections.Generic.IEqualityComparer<V>? comparer = null);
    public static System.Func<string?, bool> Matches(string pattern, System.TimeSpan? timeout = null);
    public static DataKit.Core.ImportResult<System.Data.DataRow> ValidateTable(System.Data.DataTable table, DataKit.Core.ImportRules<System.Data.DataRow> rules, DataKit.Core.ImportOptions? options = null, System.Threading.CancellationToken token = default);
}

public sealed class DataKit.Core.ImportError
{
    public DataKit.Core.DataErrorCode ErrorCode { get; }
    public string? FilePath { get; }
    public DataKit.Core.DataErrorLocation Location { get; }
    public string? RawValue { get; }
    public System.Type? TargetType { get; }
    public string Message { get; }
}

public sealed class DataKit.Core.ImportOptions
{
    public ImportOptions();
    public bool CollectErrors { get; set; }
    public bool KeepValidRows { get; set; }
    public int MaxErrors { get; set; }
    public System.Func<object, string?>? FormatRawValue { get; set; }
    public int MaxRawLength { get; set; }
    public System.Action<DataKit.Core.ImportError>? OnError { get; set; }
    public System.IProgress<long>? Progress { get; set; }
}

public sealed class DataKit.Core.ImportResult<T>
{
    public DataKit.Core.DataResult Operation { get; }
    public long TotalRows { get; }
    public long ValidCount { get; }
    public long InvalidCount { get; }
    public int ErrorCount { get; }
    public bool IsPartial { get; }
    public bool IsValid { get; }
    public System.Collections.Generic.IReadOnlyList<T> ValidRows { get; }
    public System.Collections.Generic.IReadOnlyList<DataKit.Core.ImportError> Errors { get; }
}

public sealed class DataKit.Core.ImportRules<T>
{
    public ImportRules();
    public DataKit.Core.ImportRules<T> Field<V>(string member, System.Func<T, V> select, System.Func<V, bool> test, string message);
    public DataKit.Core.ImportRules<T> Convertible<V>(string member, System.Func<T, object?> select, string? format = null);
    public DataKit.Core.ImportRules<T> Row(System.Func<T, bool> test, string message);
    public DataKit.Core.ImportRules<T> Unique<K>(System.Func<T, K> key, string? member = null, System.Collections.Generic.IEqualityComparer<K>? comparer = null);
    public DataKit.Core.ImportResult<T> Validate(System.Collections.Generic.IEnumerable<T> rows, DataKit.Core.ImportOptions? options = null, string? filePath = null, System.Threading.CancellationToken token = default);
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
    public System.Collections.Generic.IReadOnlyList<string> Aliases { get; }
    public int? SourceIndex { get; }
    public bool Required { get; }
    public string? MissingValue { get; }
    public DataKit.Core.Tabular.ColumnMap WithInput(System.Collections.Generic.IEnumerable<string>? aliases = null, int? sourceIndex = null, bool required = true, string? missingValue = null);
    public bool AsText { get; }
    public ColumnMap(int index, string memberName, string? header = null, string? format = null, bool asText = false);
    public int Index { get; }
    public string Header { get; }
    public string MemberName { get; }
    public string? Format { get; }
}

public sealed class DataKit.Core.Text.TextEncodingOptions
{
    public static DataKit.Core.Text.TextEncodingOptions Utf8 { get; }
    public static DataKit.Core.Text.TextEncodingOptions Utf8Bom { get; }
    public static DataKit.Core.Text.TextEncodingOptions Utf16Le { get; }
    public static DataKit.Core.Text.TextEncodingOptions Utf16Be { get; }
    public static DataKit.Core.Text.TextEncodingOptions Gb2312 { get; }
    public static DataKit.Core.Text.TextEncodingOptions Gbk { get; }
    public static DataKit.Core.Text.TextEncodingOptions Gb18030 { get; }
    public static (System.Text.Encoding? Suggested, bool HasBom, System.Collections.Generic.IReadOnlyList<int> Matches, int? Utf16Hint) Detect(byte[] bytes, System.Collections.Generic.IEnumerable<System.Text.Encoding> candidates, System.Text.Encoding? fallback = null);
    public bool EmitBom { get; set; }
    public System.Text.Encoding? Encoding { get; set; }
    public TextEncodingOptions();
}

~~~

## DataKit.Csv

~~~csharp
public static class DataKit.Csv.CsvData
{
    public static System.Threading.Tasks.Task<DataKit.Core.ImportResult<T>> ValidateAsync<T>(DataKit.Csv.CsvInput source, DataKit.Core.ImportRules<T>? rules = null, DataKit.Core.ImportOptions? validation = null, DataKit.Csv.CsvOptions? options = null, System.Threading.CancellationToken token = default) where T : new();
    public static System.Threading.Tasks.Task WriteErrorsAsync(string path, System.Collections.Generic.IEnumerable<DataKit.Core.ImportError> errors, System.Func<DataKit.Core.ImportError, string>? format = null, System.Threading.CancellationToken token = default);
    public static DataKit.Csv.ICsvService Default { get; }
    public static DataKit.Csv.CsvWriteSession<System.Data.DataRow> OpenTableWriter(string path, System.Data.DataTable schema, DataKit.Csv.CsvSessionOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<DataKit.Csv.CsvWriteSession<System.Data.DataRow>> OpenTableWriterAsync(string path, System.Data.DataTable schema, DataKit.Csv.CsvSessionOptions? options = null, System.Threading.CancellationToken token = default);
    public static DataKit.Csv.CsvWriteSession<T> OpenWriter<T>(string path, DataKit.Csv.CsvSessionOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Threading.Tasks.Task<DataKit.Csv.CsvWriteSession<T>> OpenWriterAsync<T>(string path, DataKit.Csv.CsvSessionOptions? options = null, System.Threading.CancellationToken token = default);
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
    public System.Collections.Generic.IReadOnlyList<string[]> LeadingRows { get; set; }
    public int SkipRows { get; set; }
    public int? DataStartRow { get; set; }
    public bool TrimHeaders { get; set; }
    public bool IgnoreHeaderCase { get; set; }
    public bool UseFirstDuplicate { get; set; }
    public bool Flatten { get; set; }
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

public sealed class DataKit.Csv.CsvSessionOptions
{
    public CsvSessionOptions();
    public int BatchSize { get; set; }
    public int Capacity { get; set; }
    public int FlushEvery { get; set; }
    public System.TimeSpan FlushInterval { get; set; }
    public bool FlushToDisk { get; set; }
    public DataKit.Csv.CsvOptions Format { get; set; }
    public long MaxBytes { get; set; }
    public System.TimeSpan MaxWait { get; set; }
    public bool RotateDaily { get; set; }
    public System.Func<string, System.DateTime, int, string>? RotationPath { get; set; }
}

public sealed class DataKit.Csv.CsvWriteSession<T> : System.IDisposable, System.IAsyncDisposable
{
    public long Accepted { get; }
    public long DiskSynced { get; }
    public System.Exception? Failure { get; }
    public long Flushed { get; }
    public long Pending { get; }
    public long ValidatedRows { get; }
    public long Written { get; }
    public System.Threading.Tasks.Task CompleteAsync();
    public void Dispose();
    public System.Threading.Tasks.ValueTask DisposeAsync();
    public void Flush(bool toDisk = false, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task FlushAsync(bool toDisk = false, System.Threading.CancellationToken token = default);
    public bool TryWrite(T item);
    public void Write(T item, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.ValueTask WriteAsync(T item, System.Threading.CancellationToken token = default);
    public void WriteBatch(System.Collections.Generic.IEnumerable<T> rows, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteBatchAsync(System.Collections.Generic.IEnumerable<T> rows, System.Threading.CancellationToken token = default);
    public System.Threading.Tasks.Task WriteBatchAsync(System.Collections.Generic.IAsyncEnumerable<T> rows, System.Threading.CancellationToken token = default);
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
    public string? VerticalAlignment { get; set; }
    public bool? WrapText { get; set; }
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
    public static System.Threading.Tasks.Task<DataKit.Core.ImportResult<T>> ValidateAsync<T>(string path, string sheet, DataKit.Core.ImportRules<T>? rules = null, DataKit.Core.ImportOptions? validation = null, DataKit.Excel.ExcelMapOptions? options = null, System.Threading.CancellationToken token = default) where T : new();
    public static System.Threading.Tasks.Task WriteErrorsAsync(string path, System.Collections.Generic.IEnumerable<DataKit.Core.ImportError> errors, System.Func<DataKit.Core.ImportError, string>? format = null, System.Threading.CancellationToken token = default);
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
    public void DefineRange(string name, string sheetName, string reference);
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
    public void AddList(string target, System.Collections.Generic.IEnumerable<string> items, DataKit.Excel.ExcelValidationOptions? options = null);
    public void AddRangeList(string target, string source, DataKit.Excel.ExcelValidationOptions? options = null);
    public void AddNamedList(string target, string name, DataKit.Excel.ExcelValidationOptions? options = null);
    public void AddDependentList(string target, int parentColumn, string match, string whenMatched, string otherwise, DataKit.Excel.ExcelValidationOptions? options = null);
    public void AddInteger(string target, int min, int max, DataKit.Excel.ExcelValidationOptions? options = null);
    public void AddDecimal(string target, decimal min, decimal max, DataKit.Excel.ExcelValidationOptions? options = null);
    public void AddDate(string target, System.DateTime min, System.DateTime max, DataKit.Excel.ExcelValidationOptions? options = null);
    public void AddTextLength(string target, int min, int max, DataKit.Excel.ExcelValidationOptions? options = null);
    public void Fill(object model, System.Threading.CancellationToken token = default);
    public void SetStyle(string reference, DataKit.Excel.ExcelCellStyle style);
    public void FreezePanes(int rows, int columns);
    public void Merge(string reference);
    public void SetAutoFilter(string reference);
    public void SetColumnWidth(int column, double width);
    public void SetRowHeight(int row, double points);
    public void SetStyle(int row, int column, DataKit.Excel.ExcelCellStyle style);
}

public sealed class DataKit.Excel.ExcelValidationOptions
{
    public ExcelValidationOptions();
    public bool AllowBlank { get; set; }
    public string? Prompt { get; set; }
    public string? Error { get; set; }
}

public sealed class DataKit.Excel.ExcelWorkbook
{
    public DataKit.Excel.ExcelWorksheet AddSheet(string name);
    public DataKit.Excel.ExcelWorksheet CopySheet(int index, string name);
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
    public object? GetValue(string address);
    public void SetValue(string address, object? value);
    public object?[,] ReadRange(string reference);
    public void WriteRange(string start, object?[,] values);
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
    public bool WriteLegacyTypes { get; set; }
    public int? MaxCharacters { get; set; }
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

public static class DataKit.Xml.XmlNodes
{
    public static T? FromNode<T>(object node, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static object? FromNode(object node, System.Type type, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Xml.XmlElement ToElement(object value, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
    public static System.Xml.XmlElement? FindChild(System.Xml.XmlElement parent, System.Xml.Linq.XName name);
    public static System.Xml.XmlDocument ReplaceChild(System.Xml.XmlDocument document, System.Xml.XmlElement replacement, DataKit.Xml.XmlOptions? options = null, System.Threading.CancellationToken token = default);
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
