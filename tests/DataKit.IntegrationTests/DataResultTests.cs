using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DataKit.Core;
using DataKit.Csv;
using DataKit.Excel;
using DataKit.Json;
using DataKit.Xml;
using Xunit;

namespace DataKit.IntegrationTests;

/// <summary>
/// 通过聚合引用验证静态入口和注入服务的操作结果
/// </summary>
public sealed class DataResultTests : IDisposable
{
    #region Field
    /// <summary>
    /// 每个用例独占的临时文件路径
    /// </summary>
    private readonly string path = Path.Combine(
        Path.GetTempPath(),
        Guid.NewGuid().ToString("N") + ".xlsx"
    );
    #endregion


    #region Override IDisposable
    /// <inheritdoc />
    public void Dispose() => File.Delete(path);
    #endregion


    #region 返回值与诊断
    /// <summary>
    /// 两个框架共享同一组调用签名、只读属性和文件错误码
    /// </summary>
    [Fact]
    public void PublicContract()
    {
        Func<Action, string?, DataResult> write = DataResult.Run;
        Func<Func<int>, string?, DataResult<int>> read = DataResult.Run<int>;
        Func<Func<Task>, string?, Task<DataResult>> writeAsync = DataResult.RunAsync;
        Func<Func<Task<int>>, string?, Task<DataResult<int>>> readAsync = DataResult.RunAsync<int>;
        foreach (var entry in new Delegate[] { write, read, writeAsync, readAsync })
        {
            var parameters = entry.Method.GetParameters();
            Assert.Equal("operation", parameters[0].Name);
            Assert.Equal("filePath", parameters[1].Name);
            Assert.True(parameters[1].HasDefaultValue);
            Assert.Null(parameters[1].DefaultValue);
        }

        Assert.Empty(typeof(DataResult).GetConstructors());
        Assert.Empty(typeof(DataResult<int>).GetConstructors());
        var properties = typeof(DataResult<int>).GetProperties();
        Assert.All(properties, property => Assert.False(property.CanWrite));
        Assert.Equal(
            new[]
            {
                "ErrorCode",
                "Exception",
                "FilePath",
                "IsSuccess",
                "Location",
                "Message",
                "Value",
            },
            properties
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
        );
        Assert.Equal(6001, (int)DataErrorCode.FileNotFound);
        Assert.Equal(6002, (int)DataErrorCode.FileInUse);
        Assert.Equal(6003, (int)DataErrorCode.AccessDenied);
        Assert.Equal(6004, (int)DataErrorCode.IoFailed);
    }

    /// <summary>
    /// 合法空值、零和空集合都能成功返回
    /// </summary>
    [Fact]
    public async Task SuccessfulDefaults()
    {
        var empty = DataResult.Run(() => JsonData.Deserialize<string>("null"));
        Assert.True(empty.IsSuccess);
        Assert.Null(empty.Value);
        Assert.Null(empty.Exception);
        Assert.Null(empty.ErrorCode);
        Assert.Null(empty.FilePath);
        Assert.Null(empty.Location);
        Assert.Empty(empty.Message);

        IJsonService service = new JsonService();
        Assert.True((await DataResult.RunAsync(() => service.WriteAsync(path, 0), path)).IsSuccess);
        var zero = await DataResult.RunAsync(() => service.ReadAsync<int>(path), path);
        Assert.True(zero.IsSuccess);
        Assert.Equal(0, zero.Value);
        Assert.Null(zero.FilePath);
        Assert.Empty(
            DataResult.Run(() => CsvData.Read<string[]>(new StringReader("")).ToList()).Value!
        );
    }

    /// <summary>
    /// 已分类的数据异常保留整条异常链和位置引用
    /// </summary>
    [Fact]
    public async Task PreservesDiagnostics()
    {
        var location = new DataErrorLocation(3, 2, "编号", "明细");
        var inner = new FormatException();
        foreach (DataErrorCode code in Enum.GetValues(typeof(DataErrorCode)))
        {
            var error = new DataKitException(code, "读取失败", inner, path, location);
            var result = await DataResult.RunAsync(
                () => Task.FromException<int>(error),
                "fallback"
            );
            Assert.False(result.IsSuccess);
            Assert.Equal(0, result.Value);
            Assert.Equal(code, result.ErrorCode);
            Assert.Same(error, result.Exception);
            Assert.Same(inner, result.Exception!.InnerException);
            Assert.Same(location, result.Location);
            Assert.Equal(path, result.FilePath);
            Assert.Equal(error.Message, result.Message);
        }
    }

    /// <summary>
    /// 文件和编码错误在同步及异步操作中采用相同分类
    /// </summary>
    [Fact]
    public async Task FileErrors()
    {
        Assert.Throws<FileNotFoundException>(() => JsonData.Read<int>(path));
        var missing = DataResult.Run(() => JsonData.Read<int>(path));
        Assert.Equal(DataErrorCode.FileNotFound, missing.ErrorCode);
        Assert.Equal(path, missing.FilePath);
        Assert.IsType<FileNotFoundException>(missing.Exception);

        using var handle = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var locked = await DataResult.RunAsync(() => XmlData.ReadAsync<int>(path), path);
        Assert.Equal(DataErrorCode.FileInUse, locked.ErrorCode);
        Assert.Equal(path, locked.FilePath);
        Assert.IsAssignableFrom<IOException>(locked.Exception);

        foreach (
            var pair in new Dictionary<Exception, DataErrorCode>
            {
                [new DirectoryNotFoundException()] = DataErrorCode.FileNotFound,
                [new UnauthorizedAccessException()] = DataErrorCode.AccessDenied,
                [new IOException()] = DataErrorCode.IoFailed,
                [new DecoderFallbackException()] = DataErrorCode.InvalidEncoding,
                [new EncoderFallbackException()] = DataErrorCode.InvalidEncoding,
            }
        )
        {
            var sync = DataResult.Run(
                () =>
                {
                    throw pair.Key;
                },
                path
            );
            var asyncResult = await DataResult.RunAsync(() => Task.FromException(pair.Key), path);
            Assert.Equal(pair.Value, sync.ErrorCode);
            Assert.Equal(sync.ErrorCode, asyncResult.ErrorCode);
            Assert.Same(pair.Key, asyncResult.Exception);
            Assert.Equal(path, sync.FilePath);
        }
    }
    #endregion


    #region 格式读写
    /// <summary>
    /// 对象集合往返并区分缺列和字段转换错误
    /// </summary>
    [Fact]
    public void ObjectMapping()
    {
        var rows = new[]
        {
            new ExcelBindingTests.AxisRow { Id = "001", Pitch = 1.25 },
        };
        Assert.True(DataResult.Run(() => CsvData.Write(path, rows), path).IsSuccess);
        var read = DataResult.Run(
            () => CsvData.Read<ExcelBindingTests.AxisRow>(path).ToList(),
            path
        );
        Assert.Equal("001", Assert.Single(read.Value!).Id);

        File.WriteAllText(path, "Id\n001");
        Assert.Equal(
            DataErrorCode.MissingColumn,
            DataResult.Run(() => CsvData.Read<ExcelBindingTests.AxisRow>(path).ToList()).ErrorCode
        );
        File.WriteAllText(path, "Id,Pitch\n001,bad");
        var bad = DataResult.Run(() => CsvData.Read<ExcelBindingTests.AxisRow>(path).ToList());
        Assert.Equal(DataErrorCode.ConversionFailed, bad.ErrorCode);
        Assert.Equal("Pitch", bad.Location!.MemberPath);
        Assert.IsType<FormatException>(bad.Exception!.InnerException);
    }

    /// <summary>
    /// 在枚举完成后判断 CSV 成败，避免返回部分数据
    /// </summary>
    [Fact]
    public async Task CsvEnumeration()
    {
        ICsvService service = CsvData.Default;
        var options = new CsvOptions { Headers = new[] { "a" } };
        var rows = new[] { new[] { "001" } };
        Assert.True(DataResult.Run(() => service.Write(path, rows, options), path).IsSuccess);
        Assert.True(
            (
                await DataResult.RunAsync(() => service.AppendAsync(path, rows, options), path)
            ).IsSuccess
        );
        Assert.Equal(2, DataResult.Run(() => service.Read<string[]>(path).ToList()).Value!.Count);
        File.WriteAllText(path, "a\n1\n2,3");
        var sync = DataResult.Run(() => service.Read<string[]>(path).ToList());
        var asyncResult = await DataResult.RunAsync(async () =>
        {
            var list = new List<string[]>();
            await foreach (var row in service.ReadAsync<string[]>(path))
                list.Add(row);
            return list;
        });
        Assert.Equal(DataErrorCode.ColumnMismatch, sync.ErrorCode);
        Assert.Equal(sync.ErrorCode, asyncResult.ErrorCode);
        Assert.Null(asyncResult.Value);
        Assert.Equal(3L, asyncResult.Location!.RowNumber);
        Assert.Equal(path, asyncResult.FilePath);
    }

    /// <summary>
    /// 数据表在 CSV 与 Excel 间往返，配置文件和字符串保留原有格式语义
    /// </summary>
    [Fact]
    public async Task TablesAndConfiguration()
    {
        File.WriteAllText(path, "Id\n001");
        var table = DataResult.Run(() => CsvData.ReadTable(path)).Value!;
        Assert.True(DataResult.Run(() => CsvData.WriteTable(path, table)).IsSuccess);
        var book = ExcelData.Create();
        book.AddSheet("明细").WriteTable(table);
        Assert.True(DataResult.Run(() => ExcelData.Save(path, book)).IsSuccess);
        Assert.Equal(
            "001",
            DataResult.Run(() => ExcelData.Open(path).GetSheet(1).ReadTable()).Value!.Rows[0][0]
        );
        Assert.True(DataResult.Run(() => XmlData.Write(path, 7)).IsSuccess);
        Assert.Equal(7, (await DataResult.RunAsync(() => XmlData.ReadAsync<int>(path))).Value);
        Assert.Equal(
            DataErrorCode.InvalidFormat,
            DataResult.Run(() => JsonData.Deserialize<int>("{")).ErrorCode
        );
        Assert.Equal(
            DataErrorCode.DeserializationFailed,
            DataResult.Run(() => JsonData.Deserialize<int>("{}")).ErrorCode
        );
        var loop = new List<object>();
        loop.Add(loop);
        Assert.Equal(
            DataErrorCode.SerializationFailed,
            DataResult.Run(() => JsonData.Serialize(loop)).ErrorCode
        );
    }
    #endregion


    #region 异常传播
    /// <summary>
    /// 取消保留原令牌，参数错误、程序错误和严重异常继续抛出
    /// </summary>
    [Fact]
    public async Task Propagation()
    {
        var token = new CancellationToken(true);
        Assert.Equal(
            token,
            Assert
                .ThrowsAny<OperationCanceledException>(() =>
                    DataResult.Run(() => JsonData.Read<int>(path, token: token))
                )
                .CancellationToken
        );
        var task = DataResult.RunAsync(() => JsonData.ReadAsync<int>(path, token: token));
        Assert.Equal(
            token,
            (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task)).CancellationToken
        );
        Assert.True(task.IsCanceled);
        var wrapped = new DataKitException(
            DataErrorCode.SerializationFailed,
            "取消",
            new OperationCanceledException(token)
        );
        Assert.Equal(
            token,
            Assert
                .ThrowsAny<OperationCanceledException>(() =>
                    DataResult.Run<int>(() => throw wrapped)
                )
                .CancellationToken
        );
        Assert.Throws<ArgumentException>(() => DataResult.Run(() => Task.CompletedTask));
        Assert.Throws<ArgumentNullException>(() => DataResult.Run((Action)null!));
        Assert.Throws<ArgumentException>(() => DataResult.Run(() => JsonData.Read<int>("")));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DataResult.RunAsync(() => Task.FromException(new InvalidOperationException()))
        );
        Assert.Throws<OutOfMemoryException>(() =>
            DataResult.Run<int>(() => throw new OutOfMemoryException())
        );
        var fatal = new DataKitException(
            DataErrorCode.ConversionFailed,
            "失败",
            new OutOfMemoryException()
        );
        Assert.Same(
            fatal,
            Assert.Throws<DataKitException>(() => DataResult.Run<int>(() => throw fatal))
        );
        Assert.Throws<DataKitException>(() => JsonData.Deserialize<int>("{"));
    }
    #endregion
}
