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
| 规则 | JSON，内嵌资源；后续支持导入 Winapp2.ini |
| 测试 | xUnit |
| CI | GitHub Actions（windows-latest） |
| 安装包 | Inno Setup 6（支持 Win7） |

不选 Electron / Tauri / .NET 8 / WinUI 3 / Qt 6 的原因：均已不支持 Windows 7。

## 4. 目录结构
```
src/YCBox.Core        扫描引擎、规则模型、清理执行（不依赖 UI，可单测）
src/YCBox.App         WPF 界面
tests/YCBox.Core.Tests
docs/                 设计文档
installer/            安装包脚本（后续）
```

## 5. 清理规则模型
每条规则描述“一类垃圾”，由若干个目标（Target）组成：

```json
{
  "id": "win-temp",
  "name": "Windows 临时文件",
  "category": "系统垃圾",
  "description": "系统和程序运行时留下的临时文件",
  "risk": "Safe",
  "processes": ["xxx.exe"],
  "targets": [
    { "path": "%WINDIR%\\Temp", "pattern": "*", "recursive": true, "minAgeHours": 24,
      "minAgeDays": 0, "excludes": ["Msg", "*.db"] }
  ]
}
```
- `path` 支持环境变量和目录通配符（如 `User Data\\*\\Cache`，匹配多个浏览器配置）。
- `risk`：`Safe`（默认勾选）/ `Caution`（默认不勾选，需提示）。
- `minAgeHours` / `minAgeDays`：只清理超过该时长未修改的文件（两者相加），避免删掉正在使用的临时文件；聊天图片等用“半年前”。
- `processes`：相关软件进程，清理前若在运行会提示用户先关闭。
- `excludes`：相对目标目录排除的子路径，支持 `*` `?`。
- 路径变量：系统环境变量，以及自定义的 `%DOCUMENTS%`（真实“文档”位置）、`%LOCALLOW%`。
- 规则按分类拆成多个文件：`src/YCBox.Core/Rules/10-system.json`、`20-browsers`、`30-chat`、`40-apps`、`50-gpu`、`60-dev`，按文件名顺序加载。
- 界面只显示本机检测到的项目（没装的软件不显示）。

## 6. 安全原则（最高优先级）
1. **先扫描、再预览、用户确认后才删除**。
2. **不跟随符号链接 / 目录联接（reparse point）**，防止删到 C 盘以外或系统关键目录。
3. 正在使用、无权限的文件直接跳过，不强删。
4. 内置路径黑名单：绝不删除 `Windows\System32`、`Program Files` 根目录、用户文档等。
5. 风险项默认不勾选，并给出明确说明。
6. 每次清理写本地日志（`%LOCALAPPDATA%\YCBox\logs`），便于排查。

## 7. 路线图
### v0.1 — C 盘清理（当前）
- [x] 项目骨架、CI
- [ ] 规则引擎：扫描 / 清理 / 安全检查
- [x] 内置规则：系统临时文件、更新缓存、错误报告、崩溃转储、缩略图缓存、浏览器缓存、日志
- [x] AppData 第 1 层：常见软件缓存规则（聊天软件、常用软件、显卡缓存、开发工具，共 44 条）
- [ ] AppData 第 2 层：通用识别 Electron / Chromium 软件缓存
- [ ] 回收站
- [ ] 主界面：扫描 → 分类展示 → 勾选 → 清理 → 结果
- [ ] 安装包

### v0.2 — 空间整理（AppData 第 3 层）
- AppData 大文件夹分析，标注所属软件
- 搬家到其他盘（目录联接），失败回滚、一键搬回
- 大文件 / 大文件夹分析
- 休眠文件、系统内存转储 MEMORY.DMP、WinSxS 组件清理（DISM）、Windows.old
- 微信 / QQ / 钉钉等聊天软件缓存

### v0.3 — 卸载残留（AppData 第 4 层）
- 对比注册表已安装软件，找出疑似残留，用户逐个确认，删除到回收站

### 之后
- 启动项管理、软件卸载、系统优化项

## 8. 参考项目（仅参考思路，不复制 GPL 代码）
- Winapp2（CC BY-SA 4.0）— 清理规则数据，导入时需保留署名
- BleachBit（GPL-3.0）、Optimizer（GPL-3.0）、WinDirStat（GPL-3.0）
- Bulk Crap Uninstaller（Apache-2.0）
