# 第三方组件声明

YCBox 本身以 MIT 许可证发布（见 [LICENSE](LICENSE)）。以下第三方内容遵循各自的许可证。

## FluentCleaner.Core

- 位置：`third_party/FluentCleaner/FluentCleaner.Core`（原样复制，未修改）
- 来源：https://github.com/builtbybel/FluentCleaner
- 许可证：MIT，Copyright (c) 2026 A Belim app creation，全文见 [third_party/FluentCleaner/LICENSE](third_party/FluentCleaner/LICENSE)
- 用途：Winapp2 规则解析、软件检测、垃圾扫描与清理、调用 Windows 磁盘清理处理程序

## Winapp2.ini 清理规则库

- 位置：`src/YCBox.App/Rules/Winapp2.ini`，在线更新后保存在程序文件夹的 `Data\Rules\Winapp2.ini`
- 来源：[Winapp2 项目](https://github.com/MoscaDotTo/Winapp2)，使用 [FluentCleaner](https://github.com/builtbybel/FluentCleaner) 维护的版本
- 许可证：[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)，许可说明见 https://github.com/MoscaDotTo/Winapp2/blob/master/License.md
- 本项目原样分发该文件，未做修改。如需修改该文件并再分发，修改后的文件必须同样以 CC BY-SA 4.0 发布，并注明出处。

## Bulk Crap Uninstaller（思路参考）

- 位置：`src/YCBox.Core/Uninstall/`（软件卸载与残留扫描）
- 来源：https://github.com/Klocman/Bulk-Crap-Uninstaller
- 许可证：Apache License 2.0，Copyright (c) Marcin Szeniak，全文见 https://www.apache.org/licenses/LICENSE-2.0
- 说明：YCBox 的残留扫描参考了它的做法：按软件名、厂商名在常见位置找同名文件夹和注册表键，每条线索加减分，分数够高才默认勾选；以及公共文件夹 / 注册表键的排除名单。代码是 YCBox 自己重新编写的，没有复制它的源代码。

## Malware-Patch 厂商证书名单

- 位置：`third_party/Malware-Patch`（原样复制，未修改），随程序发布在 `CertBlock` 文件夹
- 来源：https://github.com/the1812/Malware-Patch
- 许可证：MIT，Copyright (c) 2020 Grant Howard，全文见 [third_party/Malware-Patch/LICENSE](third_party/Malware-Patch/LICENSE)
- 用途：“软件拦截”页的厂商名单（`certificate-map.json`、`display-names.json`）和厂商公开的代码签名证书（`Certificates/*.cer`，只有公钥）。拦截的做法（把证书加入本地计算机的“不信任的证书”）也来自这个项目；YCBox 的代码是自己写的，没有复制它的程序代码。证书归各自厂商所有。

## 流氓软件克星（RogueCleaner）

- 用途：“流氓软件”页的扫描、备份处理和恢复，以及“右键菜单”页的读取和修改
- 位置：`third_party/RogueCleaner`（源码原样复制，未修改），编译成 `RogueCleaner.Core.dll` 随程序发布
- 来源：https://github.com/aakk007/RogueCleaner
- 许可证：MIT，Copyright (c) 2026 aakk007，全文见 [third_party/RogueCleaner/LICENSE](third_party/RogueCleaner/LICENSE)

## GitHub Octicons（mark-github 图标）

- 用途：左侧导航底部指向 YCBox GitHub 主页的小图标（只用了 `mark-github` 的路径数据）
- 来源：https://github.com/primer/octicons
- 许可证：MIT，Copyright (c) 2023 GitHub Inc.。GitHub 标志是 GitHub, Inc. 的商标，这里只用来链接到 YCBox 在 GitHub 上的主页。

## HiBit Uninstaller（不随 YCBox 分发）

- 出品：HiBitSoft，https://www.hibitsoft.ir/Uninstaller.html
- 许可：闭源免费软件，版权归 HiBitSoft 所有
- 说明：YCBox 不包含、也不分发它的任何文件。用户在“常用工具”页点“下载”并确认后，YCBox 才从官网（只接受 `https://www.hibitsoft.ir`）下载最新的便携版 zip，解压出 `HiBitUninstaller-Portable.exe` 到 YCBox 程序文件夹的 `Tools\HiBitUninstaller`。YCBox 和 HiBitSoft 没有关联。

## 常用工具页按需下载的工具（不随 YCBox 分发）

YCBox 不包含、也不分发下面这些工具的任何文件。用户在“常用工具”页点“下载”并确认后，YCBox 才从开发者的官网或官方 GitHub 发布页（或同步了它的山东大学、南京大学开源镜像站，文件相同）下载最新版到 YCBox 程序文件夹的 `Tools\名字`，并检查主程序的数字签名（签名者不对就不用）。YCBox 和这些开发者都没有关联。

| 工具 | 出品 | 许可 | 下载自 | 签名者 |
|---|---|---|---|---|
| Everything | voidtools，https://www.voidtools.com | 免费软件 | `https://www.voidtools.com/downloads/` 的便携版 zip | voidtools PTY LTD |
| Rufus | Pete Batard / Akeo Consulting，https://rufus.ie | GPL-3.0 | https://github.com/pbatard/rufus/releases （Win7 用 3.22） | Akeo Consulting |
| Office Tool Plus | Yerong，https://otp.landian.vip | 免费软件 | https://github.com/YerongAI/Office-Tool/releases （带运行库的版本） | Yerong Lai |
| HiBit Uninstaller | 见上一节 | 闭源免费软件 | 见上一节 | 没有签名 |

## PDF 工具用到的组件（办公应用 → PDF 工具）

- **PDFsharp**（NuGet 包 `PDFsharp-GDI`）：合并、拆分、图片转 PDF、生成扫描型 PDF。来源 https://github.com/empira/PDFsharp ，许可证 MIT，Copyright (c) 2005-2026 empira Software GmbH，全文见 https://github.com/empira/PDFsharp/blob/master/LICENSE.md 。它依赖的 Microsoft.Extensions.Logging.Abstractions、System.Security.Cryptography.Pkcs 都是 MIT。
- **PdfiumViewer**（NuGet 包 `PdfiumViewer`）：调用 PDFium 读取页数、把页面画成图片、提取文字。来源 https://github.com/pvginkel/PdfiumViewer ，许可证 Apache License 2.0，Copyright (c) Pieter van Ginkel，全文见 https://www.apache.org/licenses/LICENSE-2.0 。
- **PDFium**（`x64\pdfium.dll`、`x86\pdfium.dll`，来自 NuGet 包 `PdfiumViewer.Native.x86_64.no_v8-no_xfa` / `PdfiumViewer.Native.x86.no_v8-no_xfa`，2018 年构建，Win7 可用）：Google Chrome 使用的 PDF 引擎。来源 https://pdfium.googlesource.com/pdfium/ ，许可证 BSD 3-Clause 与 Apache License 2.0，Copyright 2014 The PDFium Authors，全文见 https://pdfium.googlesource.com/pdfium/+/main/LICENSE 。
- Word、Excel、PPT 相关的转换不带任何 Office 组件：借用用户电脑上已经安装的 Microsoft Office 或 WPS Office（通过它们公开的自动化接口），YCBox 和微软、金山都没有关联。

## 其它小工具用到的组件（办公应用）

- **QRCoder**（NuGet 包 `QRCoder`）：二维码生成。来源 https://github.com/codebude/QRCoder ，许可证 MIT，Copyright (c) 2013-2018 Raffael Herrmann，全文见 https://github.com/codebude/QRCoder/blob/master/LICENSE.txt 。
- **图片转文字**调用 Windows 10 / 11 自带的文字识别（Windows.Media.Ocr），不带任何识别引擎或语言模型。编译时引用的 `Microsoft.Windows.SDK.Contracts` 只是接口声明，不随 YCBox 分发。
- 图片压缩、证件照只用 .NET 自带的 GDI+。

## NuGet 依赖

| 包 | 许可证 |
|---|---|
| System.Text.Json | MIT |
| IndexRange | MIT |
| Microsoft.Win32.Registry | MIT |
