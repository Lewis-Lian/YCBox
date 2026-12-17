# 流氓软件克星（RogueCleaner）

- 上游：https://github.com/aakk007/RogueCleaner
- 版本：v2.0.16，commit `683fe9c`（2026-08-13）
- 许可证：MIT，Copyright (c) 2026 aakk007，见同目录 `LICENSE`
- 内容（原样复制，**未做修改**）：
  - `src/*.cs`：上游 `src/v2/` 下的全部源码
  - `assets/*.ico`：上游 `src/v2/assets/` 下的作者主页图标（源码里作为嵌入资源引用）

`RogueCleaner.Core.csproj` 是 YCBox 加的，用来把这些源码编成库（上游用 `Build-Exe.ps1` 直接编成 exe）。
上游的 WinForms 窗体一起编译但 YCBox 不使用；YCBox 的“流氓软件”“右键菜单”两个页面是用 WPF 重做的界面，
调用上游的 `ScannerEngine`、`CleanerEngine`、`ContextMenuDiscoveryService`、`ContextMenuMutationService`、
`SpecialMenuInventoryService`、`AdvancedMenuInventoryService` 等。

数据（清理备份、恢复记录、日志）放在 `%LocalAppData%\YCBox\流氓软件克星数据`，结构和上游一致。

上游说明：右键菜单管理参考了 ContextMenuManager 的功能划分，代码是独立实现（见上游关于页）。

## 规则在线更新
厂商识别规则（`RuleCatalog.Vendors`）在上游是写死在源码里的。YCBox 的“更新规则”从上游 main 分支最新提交下载
`src/v2/RogueCleanerV2.cs`，只把规则表当作数据读出来（`src/YCBox.Core/Rogue/RogueRuleParser.cs`，不执行下载的代码），
用反射换掉规则表；换之前跑上游的 `RunIdentitySelfTests` 和 YCBox 的正规软件误判检查，不通过就退回。
规则存到 `%LocalAppData%\YCBox\RogueRules`（rules.json、LICENSE、source.txt）。上游 LICENSE 不再是 MIT 就拒绝更新。

## 更新方法
1. 用上游最新的 `src/v2/*.cs` 和 `src/v2/assets/*.ico` 替换本目录 `src/`、`assets/` 下的文件；
2. 修改本文件中的版本和 commit，以及 `src/YCBox.Core/Rogue/RogueRules.cs` 里的 `BundledCommit`、`BundledVersion`、`BundledDate`；
3. 运行 `dotnet build YCBox.sln` 和 `dotnet test YCBox.sln`。
