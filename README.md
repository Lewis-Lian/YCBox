# YCBox 电脑管家

[![Build](https://github.com/Lewis-Lian/YCBox/actions/workflows/build.yml/badge.svg)](https://github.com/Lewis-Lian/YCBox/actions/workflows/build.yml)

免费、开源、安全的 Windows 电脑管家，支持 **Windows 7 SP1 ~ Windows 11**。

当前版本聚焦 **C 盘垃圾清理**：系统临时文件、Windows 更新缓存、错误报告、崩溃转储、缩略图缓存、浏览器缓存等。

## 安全原则
- 先扫描、再预览，确认后才删除
- 不跟随符号链接 / 目录联接，绝不触碰系统关键目录
- 正在使用的文件自动跳过
- 有风险的项目默认不勾选

## 开发

**环境**：Visual Studio 2022（勾选“.NET 桌面开发”）或 .NET SDK 8+，Windows 10/11。

```powershell
git clone https://github.com/Lewis-Lian/YCBox.git
cd YCBox
dotnet build YCBox.sln
dotnet test YCBox.sln
```

运行：用 Visual Studio 打开 `YCBox.sln`，将 `YCBox.App` 设为启动项目（程序需要管理员权限，请以管理员身份运行 VS）。

| 目录 | 说明 |
|---|---|
| `src/YCBox.Core` | 扫描、清理引擎和规则（不依赖界面） |
| `src/YCBox.Core/Rules/builtin-rules.json` | 内置清理规则 |
| `src/YCBox.App` | WPF 界面 |
| `tests/YCBox.Core.Tests` | 单元测试 |
| `docs/design.md` | 设计文档与路线图 |

## 许可证

[MIT](LICENSE)
