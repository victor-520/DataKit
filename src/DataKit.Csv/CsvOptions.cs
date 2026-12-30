using System;
using System.Collections.Generic;
using System.Globalization;
using DataKit.Core.IO;
using DataKit.Core.Tabular;
using DataKit.Core.Text;

namespace DataKit.Csv;

/// <summary>
/// 单次读写的 CSV 约定，操作和枚举期间请勿修改
/// </summary>
public sealed class CsvOptions
{
    #region Prop
    /// <summary>
    /// 按序写在绑定表头之前的说明或分组标题。读取按数量跳过，追加逐字段核对
    /// </summary>
    public IReadOnlyList<string[]> LeadingRows { get; set; } = Array.Empty<string[]>();

    /// <summary>
    /// 仅读取时在所有标题之前额外跳过的逻辑记录数
    /// </summary>
    public int SkipRows { get; set; }

    /// <summary>
    /// 仅读取时首条数据的一基逻辑行号，默认紧随标题
    /// </summary>
    public int? DataStartRow { get; set; }

    /// <summary>
    /// 按序号忽略标题大小写，不改变对象属性名称
    /// </summary>
    public bool IgnoreHeaderCase { get; set; }

    /// <summary>
    /// 匹配时去掉标题两端空白，不改变字段内容
    /// </summary>
    public bool TrimHeaders { get; set; }

    /// <summary>
    /// 允许输入重复标题，按名称取首次出现的位置。默认拒绝
    /// </summary>
    public bool UseFirstDuplicate { get; set; }

    /// <summary>
    /// 仅对显式对象导出启用点分属性路径，默认关闭，最大八段
    /// </summary>
    public bool Flatten { get; set; }

    /// <summary>
    /// 绑定表头所在的一基逻辑行，无标题时表示最早数据行
    /// </summary>
    internal int HeaderRow => checked(SkipRows + LeadingRows.Count + 1);

    /// <summary>
    /// 单字符分隔符，默认逗号
    /// </summary>
    public char Delimiter { get; set; } = ',';

    /// <summary>
    /// 前置记录之后是否有绑定表头，关闭后按位置映射
    /// </summary>
    public bool HasHeader { get; set; } = true;

    /// <summary>
    /// 新记录使用的行尾，允许 CRLF、LF 或 CR
    /// </summary>
    public string NewLine { get; set; } = "\r\n";

    /// <summary>
    /// 文件和字节流编码，默认严格 UTF-8 无 BOM
    /// </summary>
    public TextEncodingOptions Encoding { get; set; } = new();

    /// <summary>
    /// 文件覆盖策略，追加和外部输出不使用此选项
    /// </summary>
    public FileSaveOptions Save { get; set; } = new();

    /// <summary>
    /// 对象与表格的列白名单，索引从零连续，未列出的成员忽略
    /// </summary>
    public IReadOnlyList<ColumnMap>? Columns { get; set; }

    /// <summary>
    /// 数组各位置的标题，带表头写数组时必填
    /// </summary>
    public IReadOnlyList<string>? Headers { get; set; }

    /// <summary>
    /// 自动映射时排除的属性或数据列名，区分大小写
    /// </summary>
    public ICollection<string> Ignore { get; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// 按成员名注册的转换器，优先于默认标量转换
    /// </summary>
    public IDictionary<string, ICsvConverter> Converters { get; } =
        new Dictionary<string, ICsvConverter>(StringComparer.Ordinal);

    /// <summary>
    /// 数值和时间转换使用的区域
    /// </summary>
    public CultureInfo Culture { get; set; } = CultureInfo.InvariantCulture;

    /// <summary>
    /// 非空的空值标记，同名文本和转义前缀会转义。默认空值写为空字段
    /// </summary>
    public string? NullToken { get; set; }

    /// <summary>
    /// 导出时为可能触发公式的文本和标题添加单引号，读取不会自动移除
    /// </summary>
    public bool ProtectFormulas { get; set; }
    #endregion

    #region 参数校验
    /// <summary>
    /// 在打开文件前拒绝无法可靠往返的设置
    /// </summary>
    internal void Validate()
    {
        if (Delimiter is '\r' or '\n' or '"' or '\0' || Delimiter > 127)
            throw new ArgumentException("分隔符须为有效的 ASCII 单字符。");
        if (NewLine is not ("\r\n" or "\n" or "\r"))
            throw new ArgumentException("无效行尾。");
        if (NullToken == "" || Encoding == null || Save == null || Culture == null)
            throw new ArgumentException("编码、保存策略、区域和空值标记配置无效。");
        if (
            LeadingRows == null
            || SkipRows < 0
            || DataStartRow < checked(HeaderRow + (HasHeader ? 1 : 0))
        )
            throw new ArgumentException("起始行与标题范围冲突。");
        if (Columns != null && Ignore.Count != 0)
            throw new ArgumentException("显式列已限定成员，不能同时指定忽略项。");
    }
    #endregion
}

/// <summary>
/// 自定义非空字段转换，抛出的转换异常由模块补充列位置
/// </summary>
public interface ICsvConverter
{
    #region 字段转换
    /// <summary>
    /// 将文本解析为成员值
    /// </summary>
    /// <param name="text">已还原转义的字段</param>
    /// <param name="targetType">目标成员类型</param>
    /// <param name="culture">当前区域</param>
    /// <returns>可赋给目标成员的值</returns>
    object? Parse(string text, Type targetType, CultureInfo culture);

    /// <summary>
    /// 将成员值转换为未转义文本
    /// </summary>
    /// <param name="value">非空成员值</param>
    /// <param name="culture">当前区域</param>
    /// <returns>字段文本</returns>
    string Format(object value, CultureInfo culture);
    #endregion
}
