# DataKit

DataKit 提供 CSV、JSON、XML 和 Excel 文件读写，支持 .NET Framework 4.7.2 和 .NET 8。

## 选择安装包

在消费项目的 NuGet 源中配置本地包目录和可用的第三方依赖源。启用预发布版本，选择同一批次的包。

| 包名 | 用途 |
| --- | --- |
| DataKit.Csv | CSV 表格读写 |
| DataKit.Json | JSON 对象读写 |
| DataKit.Xml | XML 对象与节点读写 |
| DataKit.Excel | Excel 工作表读写和 xlsx 模板编辑 |
| DataKit.Core | 文件、流、编码和表格映射基础组件，由格式包自动引入 |
| DataKit | 一次安装四个格式包，通过各模块的命名空间调用 API |

只处理一种格式时，直接安装对应格式包。单独安装 CSV 或 JSON 无需 Excel 引擎。

## 使用限制

Excel 模板编辑不计算公式。请保留原件并使用副本验证输出。本地预发布包用于集成验证，分发许可待确认。
