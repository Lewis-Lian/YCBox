---
version: 1
slug: "src-ycbox-app-mainwindow-xaml"
primary_target: "src/YCBox.App/MainWindow.xaml"
related_targets: []
---

# C 盘清理主界面（MainWindow）

Mode: Operate。用户偶尔打开、C 盘告急时使用；小白要一键，懂行的人要能看清每项。
任务：扫描 → 看清可释放多少、来自哪里 → 勾选 → 清理 → 看到结果。
状态：未扫描（空）、扫描中（进度）、扫描结果、清理中、清理完成、规则库更新中/失败、无可清理项。
约束：WPF / .NET 4.8，Win7–Win11，微软雅黑，最小窗口 1366×768 屏可用，管理员运行。

## Direction contract

THESIS: 把 C 盘当成一个账户来对账：每项垃圾是一笔可“存入”的空间，清理就是入账，余额（可用空间）上涨并盖章确认。拒绝电脑管家惯用的蓝色渐变+大圆圈评分+大绿按钮。

OWN-WORLD: 存折浅绿灰底 #E8EFEA，深银行绿 #1F5A44 作账户头与主操作，墨色 #1C2622 正文，印章红 #C8322B 只用于清理完成的印章，琥珀 #8A5A12 标注“注意”。面板以 1px 细线分隔，不用卡片阴影。金额一律 Segoe UI 等宽数字右对齐成一列。层级靠字重和颜色，正文不小于 14px。

STORY: 用户一眼看到 C 盘余额和“清理后约多少”，知道钱从哪几类来，放心勾选，按右下角唯一的清理按钮，看到印章和新余额。

FIRST VIEWPORT: 顶部深绿账户头：左侧“C 盘账户”、大号可用余额与“清理后约”，下方一根容量条（已用 / 本次可释放 / 可用）；右侧重新扫描与更新规则库。左栏分类账目（名称、金额、按大小成比例的细条）；右侧对账清单（勾选、名称+说明、注意标签、金额列）。底部白色结算栏：已选合计，右端隔开的“一键清理”。

FORM: 银行存折／对账单，grounded 列表第 4 位；raises：控制台的危险操作隔离、数据阵列的等宽金额列、说明书的成比例分类条、歌单卡的容量预算、时刻表的字重定层级。seed:9bce2fc3c4b3d5fa

FINISH: unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance
