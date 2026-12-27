using System;
using System.IO;
using DataKit.Core.Tabular;
using DataKit.Csv;
using DataKit.Excel;
using DataKit.Json;
using DataKit.Xml;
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

    /// <summary>
    /// 通过 CSV 和 Excel 共享列配置，再经 JSON 和 XML 往返验证编号与精度
    /// </summary>
    [Fact]
    public void SharedColumns()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv");
        try
        {
            var maps = new[] { new ColumnMap(1, "Pitch", "导程"), new ColumnMap(0, "Id", "编号") };
            var csv = new CsvOptions { Columns = maps };
            CsvData.Write(
                path,
                new[]
                {
                    new AxisRow { Id = "0001", Pitch = 1.2345678901234567 },
                },
                csv
            );
            var book = ExcelData.Create();
            var options = new ExcelMapOptions { Columns = maps };
            book.AddSheet("轴").WriteRows(CsvData.Read<AxisRow>(path, csv), options);
            using var stream = new MemoryStream();
            ExcelData.Save(stream, book);
            stream.Position = 0;
            var sheet = ExcelData.Open(stream).GetSheet("轴");
            Assert.Equal("编号", sheet.GetValue(1, 1));
            options.HasHeader = false;
            options.StartRow = 2;
            var axis = Assert.Single(sheet.ReadList<AxisRow>(options));
            var json = new JsonService().Deserialize<AxisRow>(JsonData.Serialize(axis));
            Assert.NotNull(json);
            axis = XmlData.Deserialize<AxisRow>(new XmlService().Serialize(json));
            Assert.NotNull(axis);
            Assert.Equal("0001", axis.Id);
            Assert.Equal(1.2345678901234567, axis.Pitch);
        }
        finally
        {
            File.Delete(path);
        }
    }
    #endregion

    #region 嵌套类型
    /// <summary>
    /// 用于验证跨格式精度的独立记录
    /// </summary>
    public sealed class AxisRow
    {
        #region Prop
        /// <summary>
        /// 导程
        /// </summary>
        public double Pitch { get; set; }

        /// <summary>
        /// 文本编号
        /// </summary>
        public string? Id { get; set; }
        #endregion
    }
    #endregion
}
