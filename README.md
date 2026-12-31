<div align="center">

<img src="docs/brand/ycbox.png" width="96" alt="YCBox">

# YCBox

**免费、开源、没有广告的 Windows 电脑管家**

清 C 盘、管启动项、卸软件、拦流氓软件、转 PDF，Windows 7 SP1 到 Windows 11 都能用。

[![Build](https://github.com/Lewis-Lian/YCBox/actions/workflows/build.yml/badge.svg)](https://github.com/Lewis-Lian/YCBox/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/Lewis-Lian/YCBox?label=%E6%9C%80%E6%96%B0%E7%89%88)](https://github.com/Lewis-Lian/YCBox/releases/latest)
[![License](https://img.shields.io/badge/%E8%AE%B8%E5%8F%AF%E8%AF%81-MIT-blue)](LICENSE)
![Windows](https://img.shields.io/badge/Windows-7%20SP1%20~%2011-0078D4)

[**下载最新版**](https://github.com/Lewis-Lian/YCBox/releases/latest) · [功能](#功能) · [截图](#截图) · [安全原则](#安全原则) · [开发](#开发)

<br>

<img src="docs/screenshots/junk.png" width="780" alt="垃圾清理">

</div>

---

## 为什么用 YCBox

- **干净**：没有弹窗、广告、捆绑安装和付费引导。
- **不误删**：先扫描、再预览，确认后才动手；有风险的项目默认不勾选，大部分改动可以一键还原。
- **规则公开**：清理规则来自社区维护的 Winapp2（4000+ 条），代码和规则都在这个仓库里，随时可查。
- **老电脑也能用**：基于 .NET Framework 4.8，Windows 7 SP1 起步，体积小、不常驻后台。

## 功能

打开后是 **首页**：上面是 **快速优化**，点一下弹出对话框，按顺序带你做完垃圾清理、推荐的系统设置、流氓软件清理、拦截捆绑软件厂商、整理右键菜单和“此电脑”图标，每一步只默认勾选没有风险的项目，动手前会再确认一次；下面列出这台电脑的配置（型号、系统、处理器、内存、显卡、硬盘、显示器），可以一键复制。

| 页面 | 能做什么 |
|---|---|
| 🧹 **垃圾清理** | 用 Winapp2 规则库，同时调用 Windows 自带的磁盘清理，一起扫描系统、浏览器和常用软件的垃圾。规则库可以在线更新 |
| 🧽 **深度清理** | 扫描这台电脑上的所有账户，包括很久没登录的：临时文件、Windows 更新下载缓存、微信 / 企业微信 / QQ / WPS / 钉钉等软件的缓存、日志和旧版本，还有系统组件（WinSxS）的旧版本。聊天图片、文档备份、下载的安装程序和大文件会标“需确认”，默认不勾；删错会出问题的位置只显示大小，不提供删除 |
| ⚙️ **系统优化** | 分“基础优化”和“进阶优化”两级，共近 70 项。基础优化对绝大多数人只有好处：关掉系统广告和推荐、显示文件扩展名、精简任务栏、防误触的粘滞键和筛选键、Edge 不开机自启等；进阶优化各有取舍：遥测服务、错误报告、驱动更新、快速启动、蓝屏不自动重启等。每项都显示当前状态，按 Win7/10/11 只列出适用的项；只改注册表，改之前记下原值，随时可以还原；每项都注明依据（微软文档、系统设置开关或社区整理），鼠标停在上面就能看到 |
| 📊 **空间分析** | 用方块图看清每个文件夹占了多少空间，找出大文件，一层层点进去看 |
| 🚀 **启动项** | 管理开机自启的程序、服务和计划任务，删除已经失效的启动项 |
| 📦 **软件卸载** | 按分类查看已装的软件（最近安装、占用较大、驱动和运行库等），可以勾选几个依次卸载，结束后一起扫描留下的文件夹和注册表项。Win10/11 还能卸载 Windows 自带的应用 |
| 🛡️ **软件拦截** | 把常见流氓软件厂商的签名证书设为“不信任”，阻止它们的软件安装和运行。可以随时撤销 |
| 🚫 **流氓软件** | 扫描并清理流氓软件，处理前先备份，可以在“恢复中心”还原 |
| 🖱️ **右键菜单** | 隐藏或删除多余的右键菜单项，清理“此电脑”里的失效图标和厂商图标 |
| 🖨️ **打印修复** | 按微软公开的设置，修复共享打印机报 0x0000011b、0x00000709、0x00000bcb 的问题。改之前先备份，可以一键还原 |
| 🧰 **常用工具** | 按需下载 Everything、Rufus、Office Tool Plus、HiBit Uninstaller、LibreOffice |
| 📄 **办公应用** | PDF 工具（Word、Excel、PPT、图片转 PDF，PDF 转 Word、图片，合并、拆分、提取文字）、证件照换底色和排版、图片压缩、图片转文字、批量重命名、二维码生成。文件都在本机处理，不上传 |

办公应用里有两项要看电脑环境：Word、Excel、PPT 转 PDF 用电脑上的 Office 或 WPS，PDF 转 Word 用 Word 2013 以上，没有的话可以按需下载 LibreOffice（排版效果差一些）；图片转文字用 Windows 自带的识别功能，需要 Windows 10 以上。

常用工具页的软件都不随 YCBox 分发。点下载时才从开发者的官网或官方 GitHub 获取。放在 GitHub 上的工具默认先走山东大学、南京大学的开源镜像站，连不上就换官方地址。不管从哪里下载，都会检查数字签名。

## 截图

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/home.png" alt="首页"><p align="center">首页：快速优化入口和电脑配置</p></td>
    <td width="50%"><img src="docs/screenshots/space.png" alt="空间分析"><p align="center">空间分析：哪个文件夹占地方一目了然</p></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/deepclean.png" alt="深度清理"><p align="center">深度清理：所有账户的缓存和旧版本一起找</p></td>
    <td><img src="docs/screenshots/apps.png" alt="办公应用"><p align="center">办公应用：PDF、图片小工具，本机处理</p></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/startup.png" alt="启动项"><p align="center">启动项：开机启动、计划任务、服务一起管</p></td>
    <td><img src="docs/screenshots/rogue.png" alt="流氓软件"><p align="center">流氓软件：按风险分级，处理前先备份</p></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/tools.png" alt="常用工具"><p align="center">常用工具：按需下载，检查数字签名</p></td>
    <td><img src="docs/screenshots/printer.png" alt="打印修复"><p align="center">打印修复：按报错代码修共享打印机</p></td>
  </tr>
</table>

<sub>截图里的数据是演示用的示例数据。</sub>

## 下载

在 [Releases](https://github.com/Lewis-Lian/YCBox/releases/latest) 页面选一个下载，两个版本的程序完全一样：

| 文件 | 适合 |
|---|---|
| `YCBox-Setup-版本号.exe` | **安装版**：装到 `Program Files\YCBox`，有开始菜单快捷方式，可以在“应用和功能”里卸载 |
| `YCBox-版本号.zip` | **便携版**：解压到任意文件夹，双击 `YCBox.exe` 就能用，可以放在 U 盘里 |

YCBox 运行时需要管理员权限，所以启动时会弹出 UAC 确认。PDF 工具打开的文件交给一个没有管理员权限的单独进程处理，坏文件不会影响 YCBox。

<details>
<summary><b>数据放在哪里、怎么更新</b></summary>

- **数据都在程序文件夹里**：设置、备份、日志放在 `Data`，下载的工具放在 `Tools`。把整个文件夹拷走，打开后一切照旧。
- 程序文件夹写不进去时（比如放在只读的位置），数据才放到 `%LocalAppData%\YCBox`。0.1.0 留在那里的旧数据，新版第一次打开时会自动搬过来。
- **在线更新**：启动几秒后检查新版本，有新版本会在顶部提示。点“立即更新”会下载并校验 SHA-256，然后覆盖程序文件，出错就还原旧文件。`Data` 和 `Tools` 不会被改动。
- **卸载安装版**时会问是否连 `Data` 和 `Tools` 一起删除，默认保留。

</details>

## 安全原则

- 先扫描、再预览，确认后才删除
- 不跟随符号链接和目录联接，绝不碰系统关键目录
- 正在使用的文件自动跳过
- 有风险的项目（如浏览器密码、Cookie）默认不勾选
- 垃圾清理和深度清理随时可以停止
- 不直接删除系统组件存储（WinSxS），旧组件只交给系统自带的 DISM 清理；安装包缓存（.msi/.msp）和系统文件永远不删
- 流氓软件、右键菜单、软件拦截、打印修复的改动都会先备份，可以还原

## 开发

**环境**：Windows 10/11，Visual Studio 2022（勾选“.NET 桌面开发”），或者 .NET SDK 8 以上。

```powershell
git clone https://github.com/Lewis-Lian/YCBox.git
cd YCBox
dotnet build YCBox.sln
dotnet test YCBox.sln
```

运行：用 Visual Studio 打开 `YCBox.sln`，把 `YCBox.App` 设为启动项目。程序需要管理员权限，请以管理员身份运行 VS。

<details>
<summary><b>目录结构</b></summary>

| 目录 | 说明 |
|---|---|
| `src/YCBox.App` | WPF 界面 |
| `src/YCBox.App/Rules` | 内置的 Winapp2.ini 规则库 |
| `src/YCBox.Core` | 核心逻辑：垃圾清理、深度清理、系统优化、空间分析、启动项、卸载残留、软件拦截、打印修复、常用工具、PDF 和图片处理、更新 |
| `src/YCBox.OfficeWorker` | 以普通权限运行的小程序：调用 Office / WPS 转换、处理 PDF |
| `tests/YCBox.Core.Tests` | 单元测试 |
| `third_party/` | 原样引用的第三方组件：FluentCleaner、RogueCleaner、Malware-Patch |
| `installer/` | Inno Setup 安装包脚本 |
| `docs/` | 设计文档和品牌素材 |

</details>

<details>
<summary><b>发布新版本</b></summary>

1. 修改 `Directory.Build.props` 里的 `<Version>`。这一步可选，发布时以 tag 为准。
2. 打一个带说明的 tag 并推送。说明会成为发布页上的“更新内容”：
   ```bash
   git tag -a v0.3.2 -m "· 新增……"
   git push origin v0.3.2
   ```
3. `Release` 工作流会编译、测试，然后把下面三个文件发到 GitHub Releases：
   - 便携版 `YCBox-版本号.zip`
   - 安装版 `YCBox-Setup-版本号.exe`，用 [Inno Setup](https://jrsoftware.org/isinfo.php) 制作
   - 版本信息 `latest.json`，包括版本号、更新内容和 zip 的 SHA-256

程序检查更新时，读的是最新正式版的 `latest.json`，草稿和预发布版不算。它走 github.com 的下载地址，不受 GitHub API 匿名访问的次数限制。

</details>

## 致谢

YCBox 用到了这些开源项目，感谢它们的作者：

- [FluentCleaner](https://github.com/builtbybel/FluentCleaner)：清理引擎（MIT）
- [Winapp2](https://github.com/MoscaDotTo/Winapp2)：清理规则库（CC BY-SA 4.0）
- [RogueCleaner](https://github.com/aakk007/RogueCleaner)：流氓软件和右键菜单处理（MIT）
- [Malware-Patch](https://github.com/the1812/Malware-Patch)：厂商证书名单（MIT）
- [Bulk Crap Uninstaller](https://github.com/Klocman/Bulk-Crap-Uninstaller)：卸载残留扫描的思路参考（Apache 2.0）

每个组件的完整许可说明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## 许可证

[MIT](LICENSE) © Lewis
