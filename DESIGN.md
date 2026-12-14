---
name: YCBox 电脑管家
description: 把 C 盘当成一个账户来对账的 Windows 清理工具（WPF / .NET 4.8，Win7–Win11）
colors:
  bank-green: "#1F5A44"
  bank-green-deep: "#174636"
  bank-green-pressed: "#103427"
  bank-tint: "#DCE9E2"
  passbook-ground: "#E8EFEA"
  statement-paper: "#F7FAF8"
  settlement-white: "#FFFFFF"
  row-hover: "#EEF4F0"
  ink: "#1C2622"
  ink-soft: "#4F5F57"
  rule: "#C9D8CF"
  rule-soft: "#E1EAE4"
  on-bank: "#F2F7F4"
  on-bank-soft: "#C6DACF"
  bar-track: "#2C6D55"
  bar-used: "#9FB8AC"
  bar-reclaim: "#F2C14E"
  seal-red: "#C8322B"
  warn-amber: "#8A5A12"
  warn-back: "#FFF4E0"
  warn-line: "#E2BE84"
typography:
  display:
    fontFamily: "Segoe UI, Microsoft YaHei UI"
    fontSize: "34px"
    fontWeight: 700
  headline:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "22px"
    fontWeight: 700
  title:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "16px"
    fontWeight: 700
  body:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "14px"
    fontWeight: 400
    lineHeight: "22px"
  amount:
    fontFamily: "Segoe UI, Microsoft YaHei UI"
    fontSize: "15px"
    fontWeight: 400
  group-label:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "13px"
    fontWeight: 700
  label:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "12px"
    fontWeight: 400
rounded:
  bar: "2px"
  box: "3px"
  button: "4px"
  seal: "56px"
spacing:
  hair: "4px"
  sm: "8px"
  md: "16px"
  lg: "24px"
  gutter: "28px"
  isolate: "48px"
components:
  button-primary:
    backgroundColor: "{colors.bank-green}"
    textColor: "{colors.settlement-white}"
    typography: "{typography.title}"
    rounded: "{rounded.button}"
    padding: "0 30px"
    height: "40px"
  button-primary-hover:
    backgroundColor: "{colors.bank-green-deep}"
  button-primary-pressed:
    backgroundColor: "{colors.bank-green-pressed}"
  button-header:
    backgroundColor: "{colors.on-bank}"
    textColor: "{colors.bank-green}"
    rounded: "{rounded.button}"
    padding: "0 20px"
    height: "34px"
    width: "120px"
  button-header-hover:
    backgroundColor: "{colors.settlement-white}"
  button-header-outline:
    backgroundColor: "{colors.bank-green}"
    textColor: "{colors.on-bank}"
    rounded: "{rounded.button}"
    padding: "0 20px"
    height: "34px"
  button-header-outline-hover:
    backgroundColor: "{colors.bar-track}"
  button-link:
    textColor: "{colors.bank-green}"
    rounded: "{rounded.box}"
    padding: "4px 8px"
  button-link-hover:
    backgroundColor: "{colors.bank-tint}"
  checkbox:
    backgroundColor: "{colors.settlement-white}"
    rounded: "{rounded.box}"
    size: "18px"
  checkbox-checked:
    backgroundColor: "{colors.bank-green}"
    textColor: "{colors.settlement-white}"
  account-header:
    backgroundColor: "{colors.bank-green}"
    textColor: "{colors.on-bank}"
    padding: "18px 28px 16px 28px"
  capacity-bar:
    backgroundColor: "{colors.bar-track}"
    rounded: "{rounded.bar}"
    height: "12px"
  category-item:
    textColor: "{colors.ink}"
    padding: "10px 18px 10px 20px"
  category-item-selected:
    backgroundColor: "{colors.statement-paper}"
  statement-row:
    textColor: "{colors.ink}"
    padding: "9px 24px 9px 16px"
  statement-row-hover:
    backgroundColor: "{colors.row-hover}"
  tag-warn:
    backgroundColor: "{colors.warn-back}"
    textColor: "{colors.warn-amber}"
    typography: "{typography.label}"
    rounded: "{rounded.bar}"
    padding: "0 5px"
  notice-bar:
    backgroundColor: "{colors.warn-back}"
    textColor: "{colors.warn-amber}"
    padding: "10px 24px"
  settlement-bar:
    backgroundColor: "{colors.settlement-white}"
    textColor: "{colors.ink}"
    padding: "10px 24px 10px 28px"
  seal-stamp:
    textColor: "{colors.seal-red}"
    rounded: "{rounded.seal}"
    size: "112px"
  progress-bar:
    backgroundColor: "{colors.rule}"
    rounded: "{rounded.bar}"
    height: "4px"
---

# Design System: YCBox 电脑管家

## Overview

**Creative North Star: "存折对账单"**

C 盘是一个账户，可用空间是余额，每一项可清理的垃圾是一笔待入账的金额。界面照着银行存折和对账单来组织：顶部深银行绿的账户头报余额，左栏是按分类汇总的账目，右侧是逐笔列出的对账清单，金额在右侧对齐成一列；底部白色结算栏给出合计，最右端是唯一的清理操作。清理完成时，对账单右下角盖一枚红色印章确认入账。

整体是平的、安静的、偏纸面的：浅绿灰底、1px 细线分隔、没有卡片和阴影，层级只靠字重、字号和颜色。它刻意不像常见电脑管家：没有蓝色渐变、没有大圆圈评分、没有满屏大绿按钮。信息密度中等，面向小白和懂行的人同一套界面：一个数字（余额）和一个按钮（一键清理）给小白，逐行金额和说明给懂行的人。

所有控件模板都是自绘的，不依赖系统主题，Win7 与 Win11 上看起来一致。

**Key Characteristics:**
- 深银行绿账户头 + 浅绿灰纸面，1px 细线分隔，零阴影
- 所有金额用 Segoe UI 数字，右对齐成一列
- 唯一的危险操作（一键清理）在右下角，与其他按钮隔开
- 印章红只出现一次：清理完成的印章
- 琥珀色只表示“注意”，从不当装饰

## Colors

银行绿与墨色主导、浅绿灰作纸面，红和琥珀各自只承担一个含义。

### Primary
- **银行绿 Bank Green**（bank-green）：账户头底色、主按钮、勾选框选中态、分类比例条、分组标题、结算栏合计金额、焦点环。是界面的“账户色”。
- **深银行绿 / 按下绿**（bank-green-deep、bank-green-pressed）：仅用于主按钮的悬停与按下。
- **银行绿浅染**（bank-tint）：文字按钮的悬停底。

### Secondary
- **账户头上的浅色**（on-bank、on-bank-soft）：深绿底上的正文与次要文字；on-bank 同时是容量条“可用”段和头部实底按钮的底色。
- **容量条三色**（bar-track、bar-used、bar-reclaim）：轨道、已用、本次可释放。黄色 bar-reclaim 只在容量条和它的图例里出现，表示“这次能收回的部分”。

### Tertiary
- **印章红 Seal Red**（seal-red）：只用于清理完成的印章。
- **琥珀 Warn Amber**（warn-amber，配 warn-back 底、warn-line 线）：风险项的“注意”标签与说明文字、顶部问题提示条。

### Neutral
- **存折底 Passbook Ground**（passbook-ground）：窗口底色、左侧分类栏。
- **对账单纸 Statement Paper**（statement-paper）：右侧清单区；也是分类栏选中行的底，让选中行“接”到清单上。
- **结算白**（settlement-white）：底部结算栏、勾选框未选底。
- **墨色 / 次墨**（ink、ink-soft）：正文 / 说明、计数、栏目标题、分类金额。
- **分隔线**（rule、rule-soft）：面板之间、栏目标题下的线用 rule；清单行之间用更淡的 rule-soft。
- **行悬停**（row-hover）：清单行和分类行的悬停底。

### Named Rules
**The One Seal Rule.** 印章红一个界面只出现一次，且只为“已经完成”盖章。不用于错误、警告、删除按钮或强调。
**The Amber Means Caution Rule.** 琥珀只表示“这一项有风险，请先读说明”。出错和网络失败也走琥珀提示条，不用红色。
**The Flat Ledger Rule.** 分区只靠底色切换（存折底 / 对账单纸 / 结算白）和 1px 细线，不加卡片和阴影。

## Typography

**正文字体：** Microsoft YaHei UI（回退 Microsoft YaHei、Segoe UI）
**数字字体：** Segoe UI（回退 Microsoft YaHei UI）

**Character:** 雅黑负责所有中文，Segoe UI 只负责数字与单位，它的数字本身等宽，一列金额天然对齐。两者都是 Win7 自带字体，不打包字体文件。窗口启用 Display 文字渲染与布局取整，保证老机器低分屏上的清晰度。

### Hierarchy
- **Display**（Segoe UI 粗体，34px）：账户头里的可用余额，一屏只有一个。
- **Headline**（雅黑粗体，22px，居中）：空状态 / 进行中 / 完成状态的标题。
- **Title**（雅黑粗体，16px）：清单区当前分类名；主按钮文字为 15px 粗体，头部按钮 14px 粗体。
- **Body**（雅黑常规，14px，说明段行高 22px）：正文、分类名、清单项名（SemiBold）。正文不低于 14px。
- **Amount**（Segoe UI 常规，15px，右对齐）：清单金额列。合计金额用 18px 粗体银行绿。
- **Group label**（雅黑粗体，13px，银行绿）：清单里的分组标题及其小计。
- **Label**（雅黑常规，12px，次墨）：栏目标题、文件数、图例、规则库版本、状态行、许可证署名。只用于辅助信息，不承载需要用户读懂才能操作的内容（风险说明是 14px）。

### Named Rules
**The Numbers In Segoe Rule.** 任何大小、数量、日期都用 NumberFont 渲染；中文与数字混排时用 Run 切换字体，而不是整行换字体。
**The Weight Before Size Rule.** 层级先用字重和颜色拉开，字号阶梯保持克制（12 / 13 / 14 / 15 / 16 / 22 / 34）。

## Layout

三行结构：账户头（自适应高）/ 主体（填满）/ 结算栏（自适应高）。主体左右两栏：分类账目固定 230px，对账清单占余下宽度。窗口默认 1000×680，最小 860×540（保证 1366×768 屏可用）；变窄时只有清单列收缩，金额列固定 110px 宽不动。

间距节奏：外侧页边 28px（账户头、结算栏左侧），清单区内边 24px，分类栏内边 20px，行内纵向 9–10px，相关元素之间 8px，状态块与按钮之间 24px。危险操作与其左侧内容至少隔开 48px。

清单行网格：勾选框列 40px | 名称与说明自适应 | 金额列 110px 右对齐。栏目标题“项目 / 可释放”与这三列对齐。

状态面板（未扫描、扫描中、无可清理、全部清理完）在清单区内居中，宽度上限 460px（进度态固定 420px），标题 + 说明 + 至多一个按钮。

## Elevation & Depth

完全平面，没有任何阴影。深度只靠三层底色表达：深绿账户头（最“重”）> 浅绿灰存折底（分类栏）> 对账单纸（清单区）/ 结算白（结算栏）。面板之间用 1px rule 线，行之间用 1px rule-soft 线。唯一“浮起”的元素是印章，它靠旋转 −11° 和压在清单之上（不响应点击）表现出盖上去的感觉，而不是靠投影。

### Named Rules
**The No Shadow Rule.** 不使用 DropShadowEffect；需要区分层级时换底色或加 1px 线。

## Shapes

小圆角、直边为主：按钮 4px，勾选框和文字按钮 3px，容量条、比例条、进度条和“注意”标签 2px。焦点环为外扩 3px、圆角 5px 的 2px 描边。唯一的圆形是印章（112px 正圆，3px 外圈 + 1px 内圈，内缩 4px）。比例条和图例方块是纯矩形色块，不加描边。

## Components

### Buttons
- **主按钮**（button-primary）：银行绿实底白字，40px 高，左右 30px，15px 粗体。全界面只用于“一键清理”和空状态的“开始扫描”。悬停变深、按下更深。禁用态目前为浅灰绿底配近白字（见 Do's and Don'ts）。
- **账户头按钮**（button-header）：深绿底上的浅色实底按钮，34px 高、最小宽 120px，银行绿粗体字，悬停变纯白。用于“重新扫描”。
- **账户头描边按钮**（button-header-outline）：透明底、on-bank-soft 1px 描边、常规字重，悬停底变 bar-track。用于“更新规则库”这类次要操作。
- **文字按钮**（button-link）：13px 银行绿文字，无底，悬停出现 bank-tint 浅底。用于“勾选安全项 / 全不选”这类列表工具操作。
- **焦点：** 所有可聚焦控件用 2px 银行绿外框（深绿底上换成 on-bank 色）。

### Checkbox
18px 方框、3px 圆角、1.5px 次墨描边、白底；选中为银行绿实底 + 白色圆头对勾（矢量 Path）；悬停描边变银行绿。点击区域是 28px 方格加整段标签文字，整行内容都可点。

### Account Header（账户头）
深银行绿整宽条带。左侧一行：盘符（15px 粗体）+ 余额（Display）+ “可用”，以及“→ 清理后约 X”或“清理前 X，入账 +Y”；下方 12px 高容量条（已用 / 本次可释放 / 可用三段，段间 1px 缝），再下一行 9px 方块图例。右侧竖排头部按钮与规则库版本。

### Category Ledger（分类账目）
左栏 ListBox。每行：名称（超长省略）+ 右侧次墨金额，下方 4px 高的比例条（rule 轨道上叠银行绿，长度按该类大小占比）。悬停为 row-hover，选中为对账单纸底 + 粗体，视觉上与右侧清单连成一体。栏底固定放规则库和引擎的许可证署名（12px）。

### Statement List（对账清单）
顶部：分类名（16px 粗体）+ “N 项” + 右侧文字按钮；其下 12px 栏目标题“项目 / 可释放”，底边 1px rule。分组标题为 13px 粗体银行绿，右侧是该组小计。每行：勾选框 + 名称（SemiBold）+ 可选“注意”标签 + 12px 文件数；风险项再加一段 14px 琥珀说明；金额列右对齐。行间 1px rule-soft，悬停 row-hover，没有选中高亮，勾选框才是操作。

### Warn Tag & Notice Bar（注意标签与提示条）
“注意”标签：warn-back 底、warn-line 1px 边、2px 圆角、12px 琥珀字。提示条：清单区最上方整宽，warn-back 底、底边 1px warn-line、14px 琥珀字，任何阶段都可出现（扫描失败、规则库更新失败）。

### Settlement Bar（结算栏）
白底，顶部 1px rule。左侧“已选 N 项，共 X”（X 为 18px 粗体银行绿数字）+ 12px 状态行；右端隔开 48px 的主按钮“一键清理”。

### Seal Stamp（印章）
清理完成后盖在清单区右下角、紧挨“一键清理”上方：112px 双圈红色圆章，旋转 −11°，内容为“已清理 / 金额 / 日期”。出现动画：0.12s 淡入到 0.94 不透明度，同时 0.3s 从 1.5 倍缩到 1 倍（指数缓出，Exponent 6），像一次落章。不可点击，离开完成态时立即消失。

### Progress Bar
4px 高 rule 轨道，一段 96px 银行绿滑块以 1.4s 正弦缓动来回扫过。只用于不确定进度（扫描中 / 清理中），配合 Headline 标题和一行省略的状态文字。

### Scrollbar
12px 宽，只有滑块、无箭头与轨道：rule 色 4px 圆角，悬停 bar-used 色，拖动时次墨。横向滚动条一律隐藏。

## Do's and Don'ts

### Do:
- **Do** 新界面（启动项管理、AppData 分析）沿用三行骨架：深绿头部报“一个关键数字”，主体左栏汇总 + 右栏逐项明细，底部白色结算栏放唯一的执行按钮。
- **Do** 把每个可量化的对象当作“一笔账”：名称在左、Segoe UI 数字右对齐成一列，分组有小计。
- **Do** 用 4px 比例条表达占比（rule 轨道 + 银行绿填充），不用饼图或圆环。
- **Do** 有风险的项目默认不勾选，并用琥珀“注意”标签 + 14px 说明文字讲清楚后果。
- **Do** 所有控件自绘模板，并在 Win7 与 Win11 截图中保持一致；所有可聚焦控件挂 FocusRing。
- **Do** 主按钮的禁用态保持可读：文字与底色的对比要让长辈也能看清这是“一键清理”。

### Don't:
- **Don't** 使用蓝色渐变、大圆圈评分、满屏大绿按钮或“体检分数”式视觉。
- **Don't** 加卡片阴影或 DropShadowEffect，分层只用底色和 1px 线。
- **Don't** 把印章红用于错误、删除按钮或任何强调；把琥珀用于装饰。
- **Don't** 在同一屏放第二个实底主按钮去执行删除类操作，也不要把危险操作和普通按钮挨在一起。
- **Don't** 让正文低于 14px；12px 只给辅助标签。
- **Don't** 只用图标表达关键操作，按钮必须有中文文字标签。
