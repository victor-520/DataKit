# 变更记录

## 未发布（目标 1.0.0）

当前为本地预发布验证阶段。工程默认版本为 `1.0.0-alpha.1`，P12 验证批次为 `1.0.0-local.p12.1`。正式版放行条件见[发布审查](docs/P13发布审查.md)。

### 交付与文档

- JSON 新增输入字符上限和显式历史类型写回，默认继续输出普通 JSON。XML 支持 DOM 根元素与文档、按指定类型映射和在副本中替换模块。见[迁移示例](docs/迁移指南.md#p15-历史配置互读)。

- 提供传统与 SDK 风格 WinForms、Console、WPF 示例，支持源码、单格式包和聚合包消费。
- 五个程序集包包含双框架 DLL、XML 和 README，另有独立符号包。聚合包只传递四个格式包。
- 补充[入门与安装](docs/快速入门.md)、[模块示例](docs/使用指南.md)、[Helper 迁移](docs/迁移指南.md)、框架兼容性、异常处理、依赖许可与本地发布流程。

### 性能

- 降低 CSV 和 Excel 逐行读取的托管分配。实测环境、样本和适用范围见[P10 报告](docs/P10验证报告.md)。

### 修复

- JSON 校验通过后，目标类型读取失败返回 `DeserializationFailed`。修正数组元素类型不匹配时可能指向前一项的路径。语法错误仍返回 `InvalidFormat`。
- 修复 net472 上 CSV 同步读取取消时可能丢失调用方令牌的问题。调用方可通过 `OperationCanceledException.CancellationToken` 识别本次取消。
- CSV 记录序列为 null、JSON 深度或 XML 限额非正时，文件写入在打开目标前拒绝请求，避免直接覆盖时截断原件。

### 新增能力

- DataKit.Core 增加 [DataResult 与 DataResult<T>](docs/公共API.md#选择调用方式)，可通过 Run 和 RunAsync 获取操作结果。新增 FileNotFound、FileInUse、AccessDenied 和 IoFailed 四个错误码。原接口继续抛出异常，取消仍沿用 .NET 语义。P12 留存包不含此功能。

- DataKit.Excel 新增 ExcelTemplate，支持 xlsx 模板填充与保留公式、原样式及其他工作表的副本另存，提供合并区域、行列尺寸、基础样式、日期数值格式、冻结及筛选。只保留现有公式缓存，不重算。ExcelData 仍用于数据重建。
- DataKit.Excel 支持对象列表与 DataTable 分表读写、自定义列与转换、范围更新、追加及带字段坐标的错误定位。新增 ExcelRows 单表逐行读写，可提前结束读取，导出仍缓冲压缩结果。
- DataKit.Excel 新增 xls、xlsx 数据读取与 xlsx 安全保存，支持按名称或序号选表、单元格类型转换及空白范围判断。仅导出数据，公式只读取已有缓存，不重算。
- DataKit.Xml 新增对象、XDocument 和 XElement 的字符串转换、文件及流读写，支持命名空间、编码、声明、缩进、异步 I/O、取消和安全替换。默认禁用 DTD 与外部解析，限制文档长度和元素层数。
- DataKit.Json 新增独立的字符串转换及文件、流读写接口，支持格式选项、自定义文本转换、异步 I/O、取消与安全保存。默认拒绝历史类型信息，可显式登记受信任的读取映射。
- DataKit.Csv 新增对象、二维记录和 DataTable 的同步及异步读写、文件追加、列映射、编码策略、错误定位和可选公式防护。追加与覆盖共享 Core 路径锁。
- DataKit.Core 新增数据异常与位置、保存模式、编码选项和列映射。默认安全保存，支持取消并保留原始异常。
- 建立面向 net472 和 net8.0 的六个产品项目及六个 xUnit 测试工程，统一管理版本、依赖和构建输出。
- 记录首版架构、历史兼容需求、开发规范和分阶段验收计划。
