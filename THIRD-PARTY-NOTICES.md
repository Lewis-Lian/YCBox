# 第三方组件声明

YCBox 本身以 MIT 许可证发布（见 [LICENSE](LICENSE)）。以下第三方内容遵循各自的许可证。

## FluentCleaner.Core

- 位置：`third_party/FluentCleaner/FluentCleaner.Core`（原样复制，未修改）
- 来源：https://github.com/builtbybel/FluentCleaner
- 许可证：MIT，Copyright (c) 2026 A Belim app creation，全文见 [third_party/FluentCleaner/LICENSE](third_party/FluentCleaner/LICENSE)
- 用途：Winapp2 规则解析、软件检测、垃圾扫描与清理、调用 Windows 磁盘清理处理程序

## Winapp2.ini 清理规则库

- 位置：`src/YCBox.App/Rules/Winapp2.ini`，在线更新后保存在 `%LOCALAPPDATA%\YCBox\Rules\Winapp2.ini`
- 来源：[Winapp2 项目](https://github.com/MoscaDotTo/Winapp2)，使用 [FluentCleaner](https://github.com/builtbybel/FluentCleaner) 维护的版本
- 许可证：[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)，许可说明见 https://github.com/MoscaDotTo/Winapp2/blob/master/License.md
- 本项目原样分发该文件，未做修改。如需修改该文件并再分发，修改后的文件必须同样以 CC BY-SA 4.0 发布，并注明出处。

## Winsys.ini

- 位置：`src/YCBox.App/Rules/Winsys.ini`
- 来源：https://github.com/builtbybel/FluentCleaner
- 许可证：MIT（同 FluentCleaner）

## NuGet 依赖

| 包 | 许可证 |
|---|---|
| System.Text.Json | MIT |
| IndexRange | MIT |
| Microsoft.Win32.Registry | MIT |
