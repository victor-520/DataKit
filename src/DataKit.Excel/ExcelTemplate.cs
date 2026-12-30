using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using DataKit.Core;
using DataKit.Core.IO;

namespace DataKit.Excel;

/// <summary>
/// 标准 xlsx 的内存副本，按需加载编辑的工作表。请勿并发访问
/// </summary>
public sealed class ExcelTemplate
{
    #region Field
    /// <summary>
    /// 过渡版工作表命名空间
    /// </summary>
    internal static readonly XNamespace X =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// 关系类型及工作表引用的命名空间
    /// </summary>
    private static readonly XNamespace Relations =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>
    /// 跟踪命名区域变更，未修改时仍复制原工作簿部件
    /// </summary>
    private readonly XElement workbook;

    /// <summary>
    /// 仅在占位符引用共享字符串时检查富文本分段
    /// </summary>
    private readonly Lazy<HashSet<int>> richStrings;

    /// <summary>
    /// 仅允许本次明确注册的一维区域作为列表来源
    /// </summary>
    private readonly HashSet<string> listNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 未编辑部件的原始来源
    /// </summary>
    private readonly byte[] source;

    /// <summary>
    /// 与原包来自同一次读取的单元格数据
    /// </summary>
    private readonly ExcelWorkbook book;

    /// <summary>
    /// 表名到实际包路径的映射
    /// </summary>
    private readonly Dictionary<string, string> paths = new();

    /// <summary>
    /// 复用表编辑器及其坐标索引
    /// </summary>
    private readonly Dictionary<string, ExcelTemplateSheet> editors = new();

    /// <summary>
    /// 仅序列化已发生变化的部件
    /// </summary>
    private readonly Dictionary<string, XElement> changes = new();

    /// <summary>
    /// 使用工作簿指定的样式表
    /// </summary>
    private readonly Lazy<TemplateStyles> styles;
    #endregion
    #region Prop
    /// <summary>
    /// 工作簿是否使用 1904 日期系统
    /// </summary>
    internal bool Date1904 { get; }

    /// <summary>
    /// 仅在设置格式时加载样式
    /// </summary>
    internal TemplateStyles Styles => styles.Value;
    #endregion
    #region Ctor
    /// <summary>
    /// 解析表关系，不假设表序号与文件名一致
    /// </summary>
    /// <param name="source">原始压缩包</param>
    /// <param name="book">数据快照</param>
    private ExcelTemplate(byte[] source, ExcelWorkbook book)
    {
        this.source = source;
        this.book = book;
        using var zip = new ZipArchive(new MemoryStream(source, false), ZipArchiveMode.Read);
        if (
            zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != zip.Entries.Count
            || zip.Entries.Any(e =>
                e.FullName.StartsWith("_xmlsignatures/", StringComparison.OrdinalIgnoreCase)
            )
        )
            throw new InvalidDataException("不支持重复部件或已签名工作簿。");
        var types = ReadPart(zip, "[Content_Types].xml", "Types");
        if (
            types
                .Elements()
                .Any(e =>
                    ((string?)e.Attribute("ContentType") ?? "").IndexOf(
                        "macroEnabled",
                        StringComparison.OrdinalIgnoreCase
                    ) >= 0
                    || ((string?)e.Attribute("ContentType") ?? "").IndexOf(
                        "vbaProject",
                        StringComparison.OrdinalIgnoreCase
                    ) >= 0
                )
        )
            throw new InvalidDataException("不支持编辑宏工作簿。");
        var root = workbook = Load("xl/workbook.xml", "workbook");
        Date1904 = (bool?)root.Element(X + "workbookPr")?.Attribute("date1904") ?? false;
        var rels = ReadPart(zip, "xl/_rels/workbook.xml.rels", "Relationships")
            .Elements()
            .Where(e => (string?)e.Attribute("TargetMode") != "External")
            .ToDictionary(e => (string)e.Attribute("Id")!);
        foreach (var sheet in root.Element(X + "sheets")!.Elements(X + "sheet"))
        {
            var rel = rels[(string)sheet.Attribute(Relations + "id")!];
            if ((string?)rel.Attribute("Type") != Relations.NamespaceName + "/worksheet")
                throw new InvalidDataException("仅支持普通工作表。");
            var path = Target(rel);
            if (zip.GetEntry(path) == null || paths.ContainsValue(path))
                throw new InvalidDataException("工作表关系无效。");
            paths.Add((string)sheet.Attribute("name")!, path);
        }
        if (paths.Count != book.SheetCount || book.Sheets.Any(s => !paths.ContainsKey(s.Name)))
            throw new InvalidDataException("工作表清单不匹配。");
        richStrings = new Lazy<HashSet<int>>(() =>
        {
            var link = rels.Values.Single(e =>
                (string?)e.Attribute("Type") == Relations.NamespaceName + "/sharedStrings"
            );
            var strings = Load(Target(link), "sst").Elements(X + "si");
            return new HashSet<int>(
                strings
                    .Select((entry, index) => (entry, index))
                    .Where(p => p.entry.Element(X + "r") != null)
                    .Select(p => p.index)
            );
        });
        var style = rels.Values.SingleOrDefault(e =>
            (string?)e.Attribute("Type") == Relations.NamespaceName + "/styles"
        );
        styles = new Lazy<TemplateStyles>(() =>
            new TemplateStyles(
                Load(
                    style == null ? throw new InvalidDataException("缺少样式表。") : Target(style),
                    "styleSheet"
                )
            )
        );
    }
    #endregion
    #region 模板读写
    /// <summary>
    /// 将新建的数据工作簿导出到内存后添加布局。不恢复数据快照已丢失的样式或公式
    /// </summary>
    /// <param name="workbook">已准备好工作表的数据工作簿</param>
    /// <param name="token">取消令牌</param>
    /// <returns>独立的可编辑副本</returns>
    public static async Task<ExcelTemplate> FromWorkbookAsync(
        ExcelWorkbook workbook,
        CancellationToken token = default
    )
    {
        using var data = new MemoryStream();
        await ExcelData.SaveAsync(data, workbook, true, token).ConfigureAwait(false);
        data.Position = 0;
        return new ExcelTemplate(
            data.ToArray(),
            await ExcelData.OpenAsync(data, true, token).ConfigureAwait(false)
        );
    }

    /// <summary>
    /// 读取 xlsx 后释放源文件，只接受普通工作表
    /// </summary>
    /// <param name="path">现有模板路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>可按表填充的副本</returns>
    public static async Task<ExcelTemplate> OpenAsync(
        string path,
        CancellationToken token = default
    )
    {
        ExcelCodec.IsBinary(path, true);
        ExcelTemplate? template = null;
        await DataFile
            .ReadAsync(
                path,
                async (stream, t) =>
                {
                    byte[]? bytes = null;
                    var snapshot = await ExcelCodec
                        .ReadAsync(stream, path, false, t, b => bytes = b)
                        .ConfigureAwait(false);
                    template = new ExcelTemplate(bytes!, snapshot);
                },
                token
            )
            .ConfigureAwait(false);
        return template!;
    }

    /// <summary>
    /// 注册工作簿级绝对区域，拒绝与全局或局部名称冲突
    /// </summary>
    /// <param name="name">区域名称</param>
    /// <param name="sheetName">来源工作表名</param>
    /// <param name="reference">包含首尾的 A1 区域</param>
    public void DefineRange(string name, string sheetName, string reference)
    {
        if (
            name == null
            || !System.Text.RegularExpressions.Regex.IsMatch(
                name,
                @"\A[\p{L}_][\p{L}0-9_]{0,254}\z"
            )
            || System.Text.RegularExpressions.Regex.IsMatch(
                name,
                @"\A(?:[A-Za-z]{1,3}[0-9]+|[Rr][0-9]*[Cc][0-9]*|[RrCc]|[Tt][Rr][Uu][Ee]|[Ff][Aa][Ll][Ss][Ee])\z"
            )
            || name.StartsWith("_xl", StringComparison.OrdinalIgnoreCase)
        )
            throw new ArgumentException("名称无效或可能与引用混淆。", nameof(name));
        var sheet = book.GetSheet(sheetName).Name;
        var area = ExcelTemplateSheet.Range(reference);
        var names = workbook.Element(X + "definedNames");
        if (
            names
                ?.Elements(X + "definedName")
                .Any(e =>
                    string.Equals(
                        (string?)e.Attribute("name"),
                        name,
                        StringComparison.OrdinalIgnoreCase
                    )
                ) == true
        )
            throw new ArgumentException("已存在同名区域。", nameof(name));
        if ((bool?)workbook.Element(X + "workbookProtection")?.Attribute("lockStructure") == true)
            throw new InvalidOperationException("工作簿结构已锁定。");
        if (names == null)
        {
            names = new XElement(X + "definedNames");
            var previous = workbook
                .Elements()
                .Last(e =>
                    e.Name == X + "sheets"
                    || e.Name == X + "functionGroups"
                    || e.Name == X + "externalReferences"
                );
            previous.AddAfterSelf(names);
        }
        names.Add(
            new XElement(
                X + "definedName",
                new XAttribute("name", name),
                "'" + sheet.Replace("'", "''") + "'!" + ExcelTemplateSheet.Absolute(reference)
            )
        );
        if (area.Top == area.Bottom || area.Left == area.Right)
            listNames.Add(name);
    }

    /// <summary>
    /// 阻止模板内未审查的公式名称进入新增验证表达式
    /// </summary>
    /// <param name="name">区域名称</param>
    /// <returns>已注册的名称</returns>
    internal string ListName(string name) =>
        listNames.Contains(name)
            ? name
            : throw new ArgumentException("需先注册一维命名区域。", nameof(name));

    /// <summary>
    /// 按工作表顺序打开编辑器
    /// </summary>
    /// <param name="index">从 1 开始的表序号</param>
    /// <returns>对应表的编辑器</returns>
    public ExcelTemplateSheet GetSheet(int index) => GetSheet(book.GetSheet(index).Name);

    /// <summary>
    /// 按名称打开编辑器，首次选择时解析该表的 XML
    /// </summary>
    /// <param name="name">工作表名称，忽略大小写</param>
    /// <returns>对应表的编辑器</returns>
    public ExcelTemplateSheet GetSheet(string name)
    {
        var sheet = book.GetSheet(name);
        if (!editors.TryGetValue(sheet.Name, out var editor))
        {
            editor = new ExcelTemplateSheet(this, sheet, Load(paths[sheet.Name], "worksheet"));
            editors.Add(sheet.Name, editor);
        }
        return editor;
    }

    /// <summary>
    /// 校验输出包后另存为新文件，拒绝覆盖任何已有路径
    /// </summary>
    /// <param name="path">新 xlsx 路径</param>
    /// <param name="token">取消令牌</param>
    /// <returns>另存任务</returns>
    public Task SaveAsAsync(string path, CancellationToken token = default)
    {
        ExcelCodec.IsBinary(path, true);
        return DataFile.SaveAsync(
            path,
            async (stream, t) =>
            {
                long remaining = ExcelCodec.MaxCells;
                foreach (var sheet in book.Sheets)
                {
                    t.ThrowIfCancellationRequested();
                    var bounds = editors.ContainsKey(sheet.Name) ? null : sheet.UsedRange;
                    long area = editors.TryGetValue(sheet.Name, out var editor)
                        ? editor.Area
                        : (long)(bounds?.LastRow ?? 0) * (bounds?.LastColumn ?? 0);
                    ExcelCodec.CheckLimit(area, remaining);
                    remaining -= area;
                }
                using var data = new MemoryStream();
                using (
                    var input = new ZipArchive(new MemoryStream(source, false), ZipArchiveMode.Read)
                )
                using (var output = new ZipArchive(data, ZipArchiveMode.Create, true))
                {
                    foreach (var entry in input.Entries)
                    {
                        t.ThrowIfCancellationRequested();
                        var part = output.CreateEntry(entry.FullName);
                        using var dst = part.Open();
                        if (changes.TryGetValue(entry.FullName, out var xml))
                        {
                            using var writer = XmlWriter.Create(
                                dst,
                                new XmlWriterSettings { NewLineHandling = NewLineHandling.Entitize }
                            );
                            xml.Save(writer);
                        }
                        else
                        {
                            using var src = entry.Open();
                            await src.CopyToAsync(dst, 81920, t).ConfigureAwait(false);
                        }
                    }
                }
                ExcelCodec.CheckLimit(data.Length, ExcelCodec.MaxBytes);
                data.Position = 0;
                ExcelCodec.ValidateArchive(data, new byte[81920], t);
                using (var saved = new ZipArchive(data, ZipArchiveMode.Read, true))
                    foreach (var name in changes.Keys)
                        ExcelCodec.CheckLimit(saved.GetEntry(name)!.Length, 32L * 1024 * 1024);
                data.Position = 0;
                await data.CopyToAsync(stream, 81920, t).ConfigureAwait(false);
            },
            new FileSaveOptions { Mode = FileSaveMode.CreateNew },
            token
        );
    }
    #endregion
    #region 部件定位
    /// <summary>
    /// 判断占位符是否带有无法逐段保留的字符样式
    /// </summary>
    /// <param name="cell">待检查的单元格节点</param>
    /// <returns>是否含富文本分段</returns>
    internal bool IsRichText(XElement cell) =>
        cell.Descendants(X + "r").Any()
        || (
            (string?)cell.Attribute("t") == "s"
            && richStrings.Value.Contains((int)cell.Element(X + "v")!)
        );

    /// <summary>
    /// 解析工作簿内相对或绝对关系
    /// </summary>
    /// <param name="rel">包内关系</param>
    /// <returns>压缩条目名称</returns>
    private static string Target(XElement rel)
    {
        var uri = new Uri(
            new Uri("https://package/xl/workbook.xml"),
            (string)rel.Attribute("Target")!
        );
        if (uri.Host != "package" || !uri.AbsolutePath.StartsWith("/xl/", StringComparison.Ordinal))
            throw new InvalidDataException("不支持该部件路径。");
        return uri.AbsolutePath.Substring(1);
    }

    /// <summary>
    /// 只标记实际写入的部件
    /// </summary>
    /// <param name="path">条目路径</param>
    /// <param name="kind">根元素名</param>
    /// <returns>可修改的根节点</returns>
    private XElement Load(string path, string kind)
    {
        using var zip = new ZipArchive(new MemoryStream(source, false), ZipArchiveMode.Read);
        var root = ReadPart(zip, path, kind);
        root.Changed += (_, _) => changes[path] = root;
        return root;
    }

    /// <summary>
    /// 禁止 DTD 和外部解析并限制单个 XML 的大小
    /// </summary>
    /// <param name="zip">已校验的包</param>
    /// <param name="path">部件路径</param>
    /// <param name="kind">期望的根名</param>
    /// <returns>保留空白的根元素</returns>
    private static XElement ReadPart(ZipArchive zip, string path, string kind)
    {
        var entry = zip.GetEntry(path) ?? throw new InvalidDataException("缺少工作簿部件。");
        ExcelCodec.CheckLimit(entry.Length, 32L * 1024 * 1024);
        using var stream = entry.Open();
        using var reader = XmlReader.Create(
            stream,
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 32L * 1024 * 1024,
            }
        );
        var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        if (
            root.Name.LocalName != kind
            || (kind is not ("Relationships" or "Types") && root.Name.Namespace != X)
        )
            throw new InvalidDataException("不支持该工作簿部件。");
        return root;
    }
    #endregion
}
