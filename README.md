# DataKit

DataKit 是面向 .NET Framework 4.7.2 和 .NET 8 的独立数据读写组件。当前处于 P2 工程骨架阶段，尚无可调用的读写 API、测试用例或已发布包。

## 本地构建

在 Windows 上准备支持 C# 12 和 .NET 8 的 SDK、.NET Framework 4.7.2 引用程序集及可访问的 NuGet 源。在解决方案根目录执行以下命令。

```powershell
dotnet restore DataKit.sln
dotnet build DataKit.sln -c Debug --no-restore
dotnet build DataKit.sln -c Release --no-restore
```

成功后可在 `artifacts/bin/DataKit.Core/Debug/net472/` 和 `net8.0/` 查看 DLL 与 XML 文档。构建不会自动打包。还原失败时先检查源可用性和 [集中版本表](Directory.Packages.props)，保留 P1 版本以便定位差异。

## 项目导航

- `src` 包含 Core、四个格式模块和聚合包。计划支持按格式单独安装，依赖方向见[架构设计](docs/架构设计.md)。
- `tests` 包含五个 xUnit 模块测试项目和一个集成测试项目。`samples` 预留给后续示例。
- [开发规范](docs/开发规范.md)说明工程配置、验证与分发约束。[实施计划](docs/实施计划.md)列出各阶段验收条件。
- 继续开发前先读[阶段进度](docs/阶段进度.md)。对外交付变化见[变更记录](CHANGELOG.md)。

作者、许可证、仓库地址和发布源均待确认。
