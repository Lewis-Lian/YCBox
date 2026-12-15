# 清理规则库

| 文件 | 来源 | 许可证 |
|---|---|---|
| `Winapp2.ini` | [FluentCleaner](https://github.com/builtbybel/FluentCleaner) 维护的 Winapp2 规则库，基于 [Winapp2](https://github.com/MoscaDotTo/Winapp2) 项目 | CC BY-SA 4.0 |

Windows 自带“磁盘清理”的项目不再用规则文件，而是扫描时读取本机注册的全部磁盘清理处理程序（见 `src/YCBox.Core/WindowsDiskCleanup.cs`）。

这个文件原样随程序发布，请勿手动修改。程序内的“更新规则库”会把最新版下载到
`%LOCALAPPDATA%\YCBox\Rules\`，并优先使用下载的版本。
