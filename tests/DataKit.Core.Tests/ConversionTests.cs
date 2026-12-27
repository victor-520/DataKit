using System;
using System.Globalization;
using System.Linq;
using System.Text;
using DataKit.Core.IO;
using DataKit.Core.Tabular;
using DataKit.Core.Text;
using Xunit;

namespace DataKit.Core.Tests;

/// <summary>
/// 验证双框架的字节、字段和诊断契约
/// </summary>
public sealed class ConversionTests
{
    #region Field
    /// <summary>
    /// 索引与诊断列号不同的示例列
    /// </summary>
    private static readonly ColumnMap Column = new(2, "Price", "价格");
    #endregion


    #region 文本编码
    /// <summary>
    /// 验证默认编码和字节序标记往返
    /// </summary>
    /// <param name="codePage">Unicode 代码页</param>
    /// <param name="length">标记字节数</param>
    [Theory]
    [InlineData(65001, 3)]
    [InlineData(1200, 2)]
    [InlineData(1201, 2)]
    public void BomRoundTrip(int codePage, int length)
    {
        var options = new TextEncodingOptions
        {
            Encoding = Encoding.GetEncoding(codePage),
            EmitBom = true,
        };
        var encoding = EncodingResolver.ResolveWrite(options);
        Assert.Equal(length, encoding.GetPreamble().Length);
        var bytes = encoding.GetPreamble().Concat(encoding.GetBytes("中文A")).ToArray();
        Assert.Equal("中文A", EncodingResolver.Decode(bytes));
        Assert.Equal("中文A", EncodingResolver.Decode(bytes, options));
        Assert.Empty(EncodingResolver.ResolveWrite().GetPreamble());
        Assert.Equal(65001, EncodingResolver.ResolveWrite().CodePage);
        Assert.Equal("", EncodingResolver.Decode(Array.Empty<byte>()));
    }

    /// <summary>
    /// 验证冲突、截断和无效字符不会静默替换
    /// </summary>
    [Fact]
    public void InvalidEncoding()
    {
        var error = Assert.Throws<DataKitException>(() =>
            EncodingResolver.Decode(new byte[] { 0xef, 0xbb }, filePath: "a")
        );
        Assert.Equal(DataErrorCode.InvalidEncoding, error.ErrorCode);
        Assert.Equal("a", error.FilePath);
        Assert.IsType<DecoderFallbackException>(error.InnerException);
        Assert.Throws<DataKitException>(() =>
            EncodingResolver.Decode(
                Encoding.Unicode.GetPreamble(),
                new TextEncodingOptions { Encoding = Encoding.UTF8 }
            )
        );
        Assert.Throws<DataKitException>(() =>
            EncodingResolver.Decode(new byte[] { 0xff, 0xfe, 0, 0 })
        );
        Assert.Throws<EncoderFallbackException>(() =>
            EncodingResolver.ResolveWrite().GetBytes("\ud800")
        );
    }

    /// <summary>
    /// 使用宿主提供的中文代码页，不注册全局提供程序
    /// </summary>
    [Fact]
    public void LegacyEncoding()
    {
#if NETFRAMEWORK
        var encoding = Encoding.GetEncoding(936);
#else
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(936)!;
#endif
        var options = new TextEncodingOptions { Encoding = encoding };
        Assert.Equal(
            "中文",
            EncodingResolver.Decode(new byte[] { 0xd6, 0xd0, 0xce, 0xc4 }, options)
        );
        options.EmitBom = true;
        Assert.Throws<DataKitException>(() => EncodingResolver.ResolveWrite(options));
    }
    #endregion


    #region 列转换
    /// <summary>
    /// 验证常用标量往返及浮点精度
    /// </summary>
    [Fact]
    public void ScalarRoundTrip()
    {
        foreach (
            var value in new object[]
            {
                1.2345678901234567,
                1.2345678f,
                1234567890.123456789012345678m,
                true,
                false,
                Guid.NewGuid(),
                DateTime.UtcNow,
                DateTimeOffset.Now,
                TimeSpan.FromTicks(123456),
                FileSaveMode.SafeReplace,
                "001",
                " ",
                "",
            }
        )
        {
            var text = Assert.IsType<string>(
                ValueConverter.ConvertTo(value, typeof(string), Column)
            );
            Assert.Equal(value, ValueConverter.ConvertTo(text, value.GetType(), Column));
        }
    }

    /// <summary>
    /// 验证显式区域性、日期格式和默认固定区域性
    /// </summary>
    [Fact]
    public void CultureAndFormat()
    {
        var french = CultureInfo.GetCultureInfo("fr-FR");
        Assert.Equal(
            1.5m,
            ValueConverter.ConvertTo("1,5", typeof(decimal), Column, culture: french)
        );
        Assert.Equal("1.5", ValueConverter.ConvertTo(1.5m, typeof(string), Column));
        Assert.Throws<DataKitException>(() =>
            ValueConverter.ConvertTo("1,5", typeof(decimal), Column)
        );
        Assert.Equal(
            new DateTime(2024, 2, 29),
            ValueConverter.ConvertTo(
                "20240229",
                typeof(DateTime),
                new ColumnMap(0, "Date", format: "yyyyMMdd")
            )
        );
    }

    /// <summary>
    /// 验证空值、空字符串和零的区别
    /// </summary>
    [Fact]
    public void NullSemantics()
    {
        Assert.Null(ValueConverter.ConvertTo(null, typeof(string), Column));
        Assert.Null(ValueConverter.ConvertTo(DBNull.Value, typeof(int?), Column));
        Assert.Null(ValueConverter.ConvertTo("", typeof(int?), Column));
        Assert.Equal(0, ValueConverter.ConvertTo("0", typeof(int), Column));
        Assert.Throws<DataKitException>(() => ValueConverter.ConvertTo("", typeof(int), Column));
        Assert.Throws<DataKitException>(() => ValueConverter.ConvertTo(null, typeof(int), Column));
        Assert.Throws<DataKitException>(() =>
            ValueConverter.ConvertTo("1", typeof(FileSaveMode), Column)
        );
        Assert.Throws<DataKitException>(() =>
            ValueConverter.ConvertTo("1E400", typeof(double), Column)
        );
    }

    /// <summary>
    /// 验证转换异常保留原始原因和位置且外层消息不含字段值
    /// </summary>
    [Fact]
    public void FailureContext()
    {
        var error = Assert.Throws<DataKitException>(() =>
            ValueConverter.ConvertTo("sensitive", typeof(int), Column, 128, "source")
        );
        Assert.IsType<FormatException>(error.InnerException);
        Assert.Equal(DataErrorCode.ConversionFailed, error.ErrorCode);
        Assert.Equal(2004, (int)error.ErrorCode);
        Assert.Equal("source", error.FilePath);
        Assert.Equal(128, error.Location!.RowNumber);
        Assert.Equal(3, error.Location.ColumnNumber);
        Assert.Equal("价格", error.Location.ColumnName);
        Assert.Equal("Price", error.Location.MemberPath);
        Assert.DoesNotContain("sensitive", error.Message);
    }

    /// <summary>
    /// 验证列索引和诊断编号边界
    /// </summary>
    [Fact]
    public void PositionValidation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ColumnMap(-1, "x"));
        Assert.Throws<ArgumentException>(() => new ColumnMap(0, " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DataErrorLocation(columnNumber: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DataErrorLocation(rowNumber: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DataErrorLocation(lineNumber: 0));
        Assert.Equal(7, new DataErrorLocation(3, lineNumber: 7).LineNumber);
    }
    #endregion
}
