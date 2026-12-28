# DataKit

DataKit 为 .NET Framework 4.7.2 和 .NET 8 提供 CSV、JSON、XML 与 Excel 读写。可按格式安装，也可一次引入全部模块。**1.0.0 尚未发布**，当前验证使用本地预发布包，分发许可待确认。

## 选择包

| 安装包 | 适用场景 | 常用入口 |
| --- | --- | --- |
| DataKit.Csv | 逐行导入、批量追加、DataTable | CsvData |
| DataKit.Json | 对象配置、字符串转换、受限历史类型读取 | JsonData |
| DataKit.Xml | 对象、文档、带命名空间的节点 | XmlData |
| DataKit.Excel | xls/xlsx 读、xlsx 写、单表逐行处理、模板另存 | ExcelData、ExcelRows、ExcelTemplate |
| DataKit.Core | 格式包自动引入的保存、编码、映射与异常类型 | FileSaveOptions、ColumnMap、DataKitException |
| DataKit | 同时使用四种格式 | 沿用各格式入口 |

## 第一次运行

在具备 .NET 8 SDK 和运行时、可还原依赖的 Windows 环境中，从仓库根目录运行[控制台示例](samples/Console.Net8)。默认使用源码引用，无需本地包。

```powershell
dotnet run --project samples/Console.Net8 -c Release
```

成功时显示“读写校验通过”、输出目录和已加载模块。若只需要 JSON，按[快速入门](docs/快速入门.md)从本地源安装 `DataKit.Json` 后即可在控制台项目中运行以下代码。

```csharp
using System;
using DataKit.Json;

var text = JsonData.Serialize(new[] { "001", "002" });
var ids = JsonData.Deserialize<string[]>(text);
Console.WriteLine(ids?[0]); // 001
```

文件默认采用安全替换。导出到新文件可显式选择 `CreateNew`。保留工作簿原有公式和样式时用 `ExcelTemplate` 另存，公式不会重算。

## 文档导航

| 目标 | 入口 |
| --- | --- |
| 接入项目 | [快速入门](docs/快速入门.md) · [模块使用与示例](docs/使用指南.md) · [框架兼容性](docs/兼容性.md) |
| 迁移和排错 | [Helper 迁移](docs/迁移指南.md) · [异常与常见问题](docs/异常与常见问题.md) · [性能、并发与释放](docs/性能与资源.md) |
| 理解实现 | [架构设计](docs/架构设计.md) · [公共 API 清单](docs/公共API.md) · [开发规范](docs/开发规范.md) |
| 构建与交付 | [构建、测试与发布](docs/发布.md) · [依赖与许可](docs/依赖与许可.md) · [变更记录](CHANGELOG.md) |
| 查证据与限制 | [1.0.0 发布审查及规划](docs/P13发布审查.md) · [阶段进度](docs/阶段进度.md) · [实施计划](docs/实施计划.md) |

反馈问题时请附包版本、目标框架、最小脱敏输入、预期与实际结果。移除路径、凭据和业务内容。
