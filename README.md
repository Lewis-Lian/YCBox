# YCBox

[![Build](https://github.com/Lewis-Lian/YCBox/actions/workflows/build.yml/badge.svg)](https://github.com/Lewis-Lian/YCBox/actions/workflows/build.yml)

免费、开源、安全的 Windows 电脑管家，支持 **Windows 7 SP1 ~ Windows 11**。作者：**Lewis**。

第一次打开会进入 **快速开始**：一步一步带你做完垃圾清理、流氓软件清理、拦截捆绑软件厂商、整理右键菜单和“此电脑”图标，每一步只默认勾选没有风险的项目，动手前会再确认一次。

**常用工具** 页可以按需下载 Everything、Rufus、Office Tool Plus、HiBit Uninstaller（YCBox 不附带它们，点下载才从开发者的官网或官方 GitHub 下载，放在 GitHub 上的默认先走山东大学、南京大学开源镜像站，不管从哪下载都检查数字签名），下载的文件放在程序文件夹的 `Tools` 里。**打印修复** 页按微软公开的设置修复共享打印机常见的 0x0000011b、0x00000709、0x00000bcb 报错，按“在哪台电脑上做”分组，改前备份、可一键还原。

## 下载：安装版和便携版

每个版本在 [Releases](https://github.com/Lewis-Lian/YCBox/releases) 发两个文件，程序完全一样，选一个就行：

| 文件 | 说明 |
|---|---|
| `YCBox-Setup-版本号.exe` | 安装版：装到 `Program Files\YCBox`，有开始菜单快捷方式，可以在“应用和功能”里卸载 |
| `YCBox-版本号.zip` | 便携版：解压到任意文件夹，双击 `YCBox.exe` 就能用，可以放在 U 盘里 |

两个版本都把数据放在程序文件夹里：设置、备份、日志在 `Data`，下载的工具在 `Tools`。整个文件夹拷走，打开后一切照旧。
程序文件夹写不进去时（比如放在只读的位置），数据才退回 `%LocalAppData%\YCBox`。0.1.0 放在 `%LocalAppData%\YCBox` 的数据，新版第一次打开时会自动搬过来。

在线更新对两个版本是同一套：下载 zip、校验、覆盖程序文件，`Data` 和 `Tools` 不会动。安装版更新后，“应用和功能”里的版本号也会跟着改。
卸载安装版时会问要不要连 `Data` 和 `Tools` 一起删，默认保留。

当前版本聚焦 **C 盘垃圾清理**：
- 使用社区维护的 **Winapp2 规则库**（4000+ 条规则，覆盖 Windows、浏览器和大量常用软件），支持一键在线更新；
- 调用 **Windows 自带的磁盘清理**处理程序，清理更新残留、旧系统等系统级垃圾；
- 清理引擎来自开源项目 [FluentCleaner](https://github.com/builtbybel/FluentCleaner)。

## 安全原则
- 先扫描、再预览，确认后才删除
- 不跟随符号链接 / 目录联接，绝不触碰系统关键目录
- 正在使用的文件自动跳过
- 有风险的项目（如浏览器密码、Cookie）默认不勾选
- 额外保护：系统组件存储、安装包缓存（.msi/.msp）和系统文件永远不删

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
| `third_party/FluentCleaner` | 清理引擎 FluentCleaner.Core（MIT，原样引用） |
| `src/YCBox.Core` | 连接层：加载规则、中文显示名、安全排除、规则库更新 |
| `src/YCBox.App` | WPF 界面 |
| `src/YCBox.App/Rules` | 规则库 Winapp2.ini |
| `tests/YCBox.Core.Tests` | 单元测试 |
| `docs/design.md` | 设计文档与路线图 |

### 发布新版本

1. 改 `Directory.Build.props` 里的 `<Version>`（可选，发布时以 tag 为准）。
2. 打带说明的 tag 并推送，说明会成为发布页上的“更新内容”：
   ```bash
   git tag -a v0.2.0 -m "· 新增检测更新"
   git push origin v0.2.0
   ```
3. `Release` 工作流会编译、测试，把程序打包成便携版 `YCBox-0.2.0.zip`，用 [Inno Setup](https://jrsoftware.org/isinfo.php) 做成安装版 `YCBox-Setup-0.2.0.exe`（脚本在 `installer/`），连同版本信息 `latest.json`（版本号、更新内容、zip 的 SHA-256）一起发到 GitHub Releases。

程序启动几秒后会读最新正式版（草稿和预发布版不算）的 `latest.json`，有新版本时在顶部提示。
它走 github.com 的下载地址，不受 GitHub API 不登录时每个 IP 每小时 60 次的限制；以前的发布没有这个文件，读不到时才退回 API。
“立即更新”会下载 zip，用 SHA-256 校验，然后关闭 YCBox、覆盖程序目录里的文件（出错就还原旧文件），再自动重新打开。

## 许可证

YCBox 以 [MIT](LICENSE) 许可证发布。第三方组件和规则库的许可证见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
