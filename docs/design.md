# YCBox 设计文档

## 1. 产品定位
YCBox 是面向普通用户的 Windows 电脑管家，免费公开发布。
第一阶段聚焦 **C 盘垃圾清理与空间整理**，之后再扩展启动项优化、软件卸载等功能。

## 2. 运行环境
- 系统：Windows 7 SP1 ~ Windows 11（x86 / x64）
- 运行时：.NET Framework 4.8（Win10 1903+ 自带；Win7/8.1 由安装包补装）
- 权限：管理员（清理系统目录需要）
- 界面语言：简体中文（文案集中管理，后续可扩展多语言）

## 3. 技术栈
| 层 | 选型 |
|---|---|
| 语言 | C#（LangVersion latest） |
| UI | WPF（.NET Framework 4.8），MVVM |
| 清理引擎 | FluentCleaner.Core（MIT，netstandard2.0） |
| 规则 | Winapp2.ini（支持在线更新）+ 本机 Windows 磁盘清理项目 |
| 测试 | xUnit |
| CI | GitHub Actions（windows-latest） |
| 安装包 | Inno Setup 6（支持 Win7） |

不选 Electron / Tauri / .NET 8 / WinUI 3 / Qt 6 的原因：均已不支持 Windows 7。

## 4. 目录结构
```
third_party/FluentCleaner   清理引擎 FluentCleaner.Core（MIT，原样引用，见 UPSTREAM.md）
src/YCBox.Core              连接层：加载规则、中文显示名、安全排除、规则库更新
src/YCBox.App               WPF 界面
src/YCBox.App/Rules         Winapp2.ini（CC BY-SA 4.0）
tests/YCBox.Core.Tests
docs/                       设计文档
```

## 5. 清理方案：Winapp2 规则库 + FluentCleaner 引擎
2026-12-14 决定：不再自己维护清理规则，改用社区规则库，做法参考图吧工具箱（tubatools）。
图吧工具箱是 GPL，所以代码不从它复制，而是直接使用它的 MIT 上游 FluentCleaner。

- **规则库**：FluentCleaner 维护的 Winapp2.ini（基于 Winapp2 项目，4000+ 条），
  在线更新地址 `https://raw.githubusercontent.com/builtbybel/FluentCleaner/master/Winapp2.ini`，
  下载后先校验（至少 1000 条规则）再替换，保存到 `%LOCALAPPDATA%\YCBox\Rules\`。
- **系统级垃圾**：读取本机注册的全部 Windows 磁盘清理处理程序（`HKLM\...\Explorer\VolumeCaches`），
  通过 `IEmptyVolumeCache` 由系统自己统计大小和清理（FluentCleaner 的 `WinSysCleaner`），
  例如传递优化文件、缩略图、Windows 更新清理、Windows.old。需要管理员权限。
  已知项目有中文名和安全等级（`WindowsDiskCleanup.cs`）；不认识的用 Windows 自己的名称、默认不勾选；
  会删用户文件的项目（“下载”文件夹）直接不显示。
- **流程**：点“扫描”后，Winapp2 规则和 Windows 磁盘清理**同时**扫描 → 两边重复的项目（回收站、临时文件等）
  只保留 Winapp2 那份 → 简洁视图只显示要清理的汇总，一键清理安全项目；“高级”视图逐项勾选。
- **默认勾选**：规则没有标 `Default=False`、且没有风险提示的项目才默认勾选。
- **不修改第三方代码**：YCBox 需要的行为通过 `ICleanerHost` 实现，方便跟进上游更新。
- **Win7 兼容**：FluentCleaner.Core 是 netstandard2.0，可被 .NET Framework 4.8 引用；
  Cookie 精细清理依赖 Win10 才有的 `winsqlite3.dll`，YCBox 不启用该功能。

## 6. 安全原则（最高优先级）
1. **先扫描、再预览、用户确认后才删除**。
2. 规则库自带的排除规则（ExcludeKey）+ YCBox 额外的安全排除（`YCBoxCleanerHost.SafetyExclusions`）：
   `WinSxS`、`servicing` 整个目录，`Installer` 下的 .msi/.msp/.mst，`System32`/`SysWOW64` 下的 .sys/.dll/.exe 永远不删。
3. 不跟随符号链接 / 目录联接；被占用的文件在分析阶段剔除。
4. 有风险提示的项目默认不勾选，清理前再次列出提示。
5. 多条规则命中同一文件时只统计一次。

## 7. 路线图
### v0.1 — C 盘清理（当前）
- [x] 项目骨架、CI
- [x] 改用 Winapp2 规则库 + FluentCleaner 引擎（含回收站、浏览器、常用软件缓存）
- [x] Windows 磁盘清理处理程序（更新清理、Windows.old 等）
- [x] 规则库在线更新
- [x] 主界面：扫描 → 分类展示 → 勾选 → 清理 → 结果（待真机验证）
- [ ] 安装包

### v0.2 — 空间整理（AppData 第 3 层）
- AppData 大文件夹分析，标注所属软件
- 搬家到其他盘（目录联接），失败回滚、一键搬回
- 大文件 / 大文件夹分析
- 休眠文件、系统内存转储 MEMORY.DMP
- 微信 / QQ / 钉钉等聊天软件缓存

### v0.3 — 卸载残留（AppData 第 4 层）
- 对比注册表已安装软件，找出疑似残留，用户逐个确认，删除到回收站

### 之后
- 启动项管理、软件卸载、系统优化项

## 8. 参考项目（GPL 项目仅参考思路，不复制代码）
- FluentCleaner（MIT）— 已作为清理引擎使用
- Winapp2（CC BY-SA 4.0）— 已作为规则库使用，原样分发并注明出处
- 图吧工具箱 tubatools（GPL-3.0）— 参考了整体做法（规则库驱动、风险分级、Windows 磁盘清理）
- RogueCleaner（MIT）— 以后做启动项和流氓软件清理时参考
- BleachBit（GPL-3.0）、Optimizer（GPL-3.0）、WinDirStat（GPL-3.0）
- Bulk Crap Uninstaller（Apache-2.0）
