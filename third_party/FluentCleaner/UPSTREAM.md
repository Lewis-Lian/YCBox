# FluentCleaner.Core（第三方代码）

- 上游：https://github.com/builtbybel/FluentCleaner
- 版本：commit `c87c7d6`（2026-12-13）
- 许可证：MIT，见同目录 `LICENSE`
- 内容：`FluentCleaner.Core` 目录原样复制，**未做修改**。

YCBox 使用它的 Winapp2 规则引擎（规则解析、软件检测、扫描与清理）和
Windows 磁盘清理处理程序调用（`WinSysCleaner`）。

## 更新方法
1. 用上游最新版的 `FluentCleaner.Core` 目录整体替换本目录下的 `FluentCleaner.Core`；
2. 修改本文件中的 commit；
3. 运行 `dotnet test YCBox.sln`，确认测试通过。

请不要直接修改这里的代码；需要调整的行为放在 `src/YCBox.Core` 里，通过
`ICleanerHost` 等接口实现，方便以后跟进上游更新。
