using System.IO;
using DataKit.Excel;
using Xunit;

namespace DataKit.IntegrationTests;

/// <summary>
/// 验证聚合引用的运行时绑定
/// </summary>
public sealed class ExcelBindingTests
{
    #region 聚合读写
    /// <summary>
    /// 聚合包同时加载两个 Excel 引擎后仍保留文本编号
    /// </summary>
    [Fact]
    public void RoundTrip()
    {
        var book = ExcelData.Create();
        book.AddSheet("编号").SetValue(1, 1, "001");
        using var stream = new MemoryStream();
        ExcelData.Save(stream, book);
        stream.Position = 0;
        Assert.Equal("001", ExcelData.Open(stream).GetSheet(1).GetValue(1, 1));
    }
    #endregion
}
