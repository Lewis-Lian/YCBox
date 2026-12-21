---
name: YCBox 电脑管家
description: 标准 Windows 11 设置风格的电脑管家，Win7 到 Win11 外观一致
colors:
  mica: "#EDF2F9"
  layer: "#F6F8FC"
  card: "#FFFFFF"
  card-stroke: "#DCE3EE"
  divider: "#E8EDF5"
  control-stroke: "#C7D2E3"
  control-strong: "#697C98"
  control-fill: "#FDFEFF"
  ink: "#16243D"
  ink-soft: "#52627A"
  accent: "#185DCF"
  accent-hover: "#144FB7"
  accent-pressed: "#103F96"
  accent-tint: "#E0EBFF"
  accent-text: "#154BA8"
  subtle-hover: "#0A000000"
  subtle-selected: "#E0EBFF"
  row-hover: "#F1F5FC"
  warn: "#8A5300"
  warn-back: "#FFF4CE"
  warn-line: "#F2DCA0"
  success: "#0F7B0F"
  success-back: "#DFF6DD"
  info-back: "#ECF3FF"
  info-line: "#CDDFF9"
  neutral-tag: "#EDF2F9"
  bar-track: "#E1E9F5"
  bar-used: "#8399BC"
  disabled-fill: "#E0E0E0"
  scrim: "#4D000000"
typography:
  page-title:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "26px"
    fontWeight: 600
  number-hero:
    fontFamily: "Segoe UI, Microsoft YaHei UI"
    fontSize: "28px"
    fontWeight: 600
  state-title:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "20px"
    fontWeight: 600
  section-title:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "16px"
    fontWeight: 600
  body:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "14px"
    fontWeight: 400
    lineHeight: "22px"
  body-small:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "13px"
    fontWeight: 400
    lineHeight: "20px"
  caption:
    fontFamily: "Microsoft YaHei UI, Microsoft YaHei, Segoe UI"
    fontSize: "12px"
    fontWeight: 400
  number:
    fontFamily: "Segoe UI, Microsoft YaHei UI"
    fontSize: "14px"
    fontWeight: 400
rounded:
  pill: "1.5px"
  bar: "2px"
  control: "6px"
  tooltip: "6px"
  card: "10px"
  tag: "10px"
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  lg: "16px"
  xl: "24px"
  page: "32px"
components:
  button-primary:
    backgroundColor: "{colors.accent}"
    textColor: "{colors.card}"
    typography: "{typography.body}"
    rounded: "{rounded.control}"
    padding: "0 20px"
    height: "32px"
  button-primary-hover:
    backgroundColor: "{colors.accent-hover}"
  button-primary-pressed:
    backgroundColor: "{colors.accent-pressed}"
  button-primary-disabled:
    backgroundColor: "{colors.disabled-fill}"
    textColor: "{colors.ink-soft}"
  button-primary-large:
    backgroundColor: "{colors.accent}"
    textColor: "{colors.card}"
    rounded: "{rounded.control}"
    padding: "0 28px"
    height: "36px"
  button-secondary:
    backgroundColor: "{colors.control-fill}"
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
    padding: "0 14px"
    height: "32px"
  button-link:
    textColor: "{colors.accent-text}"
    rounded: "{rounded.control}"
    padding: "5px 10px"
  button-subtle:
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
    padding: "5px 10px"
  nav-item:
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
    padding: "0 12px 0 14px"
    height: "38px"
  nav-item-selected:
    backgroundColor: "{colors.subtle-selected}"
  card:
    backgroundColor: "{colors.card}"
    rounded: "{rounded.card}"
  text-field:
    backgroundColor: "{colors.card}"
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
  checkbox-checked:
    backgroundColor: "{colors.accent}"
    rounded: "{rounded.control}"
    size: "20px"
  switch-on:
    backgroundColor: "{colors.accent}"
    width: "40px"
    height: "20px"
  tag-warn:
    backgroundColor: "{colors.warn-back}"
    textColor: "{colors.warn}"
    typography: "{typography.caption}"
    rounded: "{rounded.tag}"
    padding: "1px 8px 2px"
  tag-info:
    backgroundColor: "{colors.accent-tint}"
    textColor: "{colors.accent-text}"
    rounded: "{rounded.tag}"
    padding: "1px 8px 2px"
  tag-neutral:
    backgroundColor: "{colors.neutral-tag}"
    textColor: "{colors.ink-soft}"
    rounded: "{rounded.tag}"
    padding: "1px 8px 2px"
  warn-bar:
    backgroundColor: "{colors.warn-back}"
    rounded: "{rounded.tooltip}"
    padding: "10px 14px"
  info-bar:
    backgroundColor: "{colors.info-back}"
    rounded: "{rounded.tooltip}"
    padding: "10px 14px"
  progress-bar:
    backgroundColor: "{colors.disabled-fill}"
    rounded: "{rounded.bar}"
    height: "4px"
---

# Design System: YCBox 电脑管家

## Overview

**Creative North Star: "Windows 11 设置页"**

YCBox 看起来就是 Windows 自带的一个设置页：浅灰窗口底，左侧导航，右侧一层浅色内容区，上面放白色圆角卡片。用户选的就是这个品类标准，所以不追求品牌个性，追求"像系统的一部分、一眼就会用"。

密度中等：页边距 32px，卡片之间 12px，列表行 10px 上下内边距。颜色几乎全是中性灰，系统蓝只在需要用户注意的那一处出现。所有控件都是自绘模板，不跟随系统主题，所以 Win7、Win10、Win11 上像素级一致。

**Key Characteristics:**
- 三层底色：窗口 Mica 灰、内容层、白色卡片
- 一处蓝：主按钮、勾选/开、当前选中、进度与占比
- 警示只用琥珀色，危险操作从不用彩色实底
- 中文用微软雅黑 UI，数字用 Segoe UI
- 图标全部是矢量路径，不用图标字体

## Colors

中性灰为主体，单一系统蓝做强调，琥珀与绿色只承担状态语义。

### Primary
- **系统蓝 System Blue**（accent）：主按钮实底、勾选框与开关的"开"、导航和分类的 3px 选中竖条、页签下方选中线、进度条、容量条"本次可释放"段、文件树占比条、文本选中底。
- **蓝悬停 / 蓝按下**（accent-hover / accent-pressed）：上述蓝色元素的悬停与按下态，越按越浅，与 Win11 一致。
- **蓝浅底**（accent-tint）与 **链接蓝**（accent-text）：文字按钮、"自动更新"一类信息标签；蓝浅底上的文字必须用链接蓝而不是 accent。

### Secondary（状态色）
- **琥珀 Amber**（warn，配 warn-back / warn-line）：警示条、"建议保留"标签、"不能找回"等风险文字、"直接删除"按钮的文字色。
- **成功绿**（success，配 success-back）：完成态的勾号圆、"多出 X GB"一类正向数字。只表达结果，不做按钮。
- **说明底**（info-back / info-line）：中性说明条（InfoBar）。

### Neutral
- **Mica 灰**（mica）：窗口底、左侧导航底、对话框底部按钮带。
- **内容层**（layer）：右侧内容区，左上 8px 圆角，盖在窗口底上。
- **卡片白**（card）与 **卡片描边**（card-stroke）：卡片、浮层、底部操作栏。
- **分隔线**（divider）：列表行之间、菜单分隔。
- **控件描边 / 强描边**（control-stroke / control-strong）：标准按钮、下拉框边框；勾选框、开关、输入框底线。
- **墨色 / 次要墨色**（ink / ink-soft）：正文与次要说明、列头、单位。
- **透明叠加**（subtle-hover / subtle-selected）：导航、文字按钮、菜单项的悬停与选中底，悬停用低透明度黑色，选中用浅蓝底。
- **容量条**（bar-track / bar-used）：磁盘容量条轨道与已用段。

### 空间分析配色（treemap，定义在 `Controls/SpacePalette.cs`）
低饱和、白字对比度 ≥ 4.5 的七色循环：系统蓝 #154BA8、紫 #5B3FC4、绿 #0B6A0B、青 #025F63、洋红 #93278A、橙 #9C420B、石板灰 #4A5866；按类型着色时文件夹 #3B4652、其他 #555A60。颜色标记：红 #A4262C、橙 #7A4A00、绿 #2C6428、蓝 #2C5A92，标记色优先并向下级继承。这套色只用于 treemap 色块和文件树的分支色条，不进入界面控件。

### Named Rules
**The One Blue Rule.** 蓝色只用于主按钮、勾选/开、当前选中、进度与占比。品牌标志以青蓝、亮蓝和深蓝三个面围出 Y 形留白，顶面星光代表清理。其余位置不用蓝色做装饰、标题或非选中图标。

**The One Primary Rule.** 每页（及每个对话框）最多一个蓝色实底主按钮：一键清理 / 开始扫描 / 重新分析 / 移到回收站 / 关闭。其余操作用标准按钮或文字按钮。

**The Amber Warning Rule.** 警示一律用琥珀色（文字 warn，底 warn-back）。危险操作（直接删除、删除启动项）从不使用彩色实底按钮，最多是标准按钮配琥珀文字，并且一定经过确认。

## Typography

**界面字体：** Microsoft YaHei UI（回退 Microsoft YaHei、Segoe UI）
**数字字体：** Segoe UI（回退 Microsoft YaHei UI），其数字等宽，一列大小能右对齐
**等宽：** Consolas，仅用于扫描日志

**Character:** 系统字体，不加装饰；层级只靠字号和 SemiBold，不用颜色或大写区分。

### Hierarchy
- **页面标题**（SemiBold，26px）：每页左上角一个。
- **大数字**（Segoe UI SemiBold，28px）：磁盘卡片的可用空间。
- **状态标题 / 对话框标题**（SemiBold，20px）：空状态、扫描中、完成页、对话框标题；底部操作栏的已选大小也用 20px 数字。
- **分组标题**（SemiBold，16px）：卡片内标题、选中分类名、确认框里的大小。
- **正文**（Regular，14px，说明段行高 22px）：全局默认字号，按钮、导航、列表名称。
- **小正文**（Regular，13px，行高 20–21px）：提示框、开关状态文字、列表里的建议说明、分组头。
- **说明文字**（Regular，12px）：列头、路径、规则库信息、标签、图例、状态栏。

### Named Rules
**The Number Font Rule.** 所有大小、数量、百分比的数字都用数字字体（NumberFont），列表中的金额式数字右对齐。

## Layout

- **窗口：** 默认 1100×720，最小 860×540。
- **左侧导航：** 宽 208px；窗口宽度 < 1000px 时收成 56px 只显示图标（标签隐藏，改用提示框显示名称）。导航外边距 6px，顶部为 24px 应用图标 + "YCBox"，底部为 12px 许可说明。
- **内容层：** 右侧，距窗口顶 8px，左上 8px 圆角、左上 1px 描边；空间分析全屏时取消圆角和边距，导航隐藏。
- **页面骨架：** 标题行外边距 32/20/32/14，标题左、操作按钮右；内容区左右 32px；卡片之间 12px；页底若有主操作，放在通栏白色底部操作栏（上描边，内边距 32/12），左侧是汇总、右侧是唯一主按钮。
- **间距节奏：** 4 / 8 / 12 / 16 / 24 / 32。按钮之间 8px；卡片内边距 16–24px；对话框内容 24px。
- **系统优化向导：** 系统优化页标题行的主按钮“优化向导”打开，外观和快速优化对话框一样（步骤条 + 当前步说明框 + 内容卡片 + 底部按钮带）。第 1 步“你的情况”是可多选的复选行（标题 + 一句“选了会多勾什么”）；中间每步一张卡片，按小组列出优化项，组标题是浅底条，每行：勾选框、名称和标签（推荐 / 适合你 用蓝色浅底，进阶 用中性灰底，部分优化 用琥珀色）、做什么（次要墨色）、“适合谁：”建议（墨色，前缀加粗）、注意事项（琥珀色）。已经优化好的项不列出，只在卡片顶部说一句。最后一步按步骤分组列出要改的项，确认即修改，不再弹二次确认框。
- **左侧导航底部：** “免费开源 · MIT 许可”右边是一个透明小按钮（GitHub 标志 + “Star”），打开项目主页。
- **右键菜单页：** 按“在哪里点右键”组织。左边 180 宽卡片是位置栏（分类项样式，16px 线条图标 + 名称 + 数量），分“在哪里点右键 / 子菜单 / 更多”三组，组标题 12px 次要墨色、不能选。右边上方是 16px 位置标题 + 一句话说明 + 汇总；下方左边是开关清单卡片，右边是 236 宽的菜单预览：白底 8px 圆角、浮层阴影，画成真实右键菜单的样子（Windows 自带项目灰色，软件加的项目墨色带图标，关掉的不出现）。预览是唯一带阴影的非浮层元素，因为它画的就是一个菜单；窗口宽度 < 1000 时不显示。清单行上的“删除”只在项目隐藏后出现，显示中的项目在行的右键菜单里删。
- **办公应用页：** 标题行右边是 240 宽搜索框。PDF 工具单独一张宽卡片（红色图标、简介、主按钮“打开 PDF 工具”，右侧是常用功能按钮，点了直接进入对应功能）；其他工具按“图片 / 文件与效率”分组，每组三列（窄窗口两列）可整张点击的卡片：彩色图标块 + 名称 + 一句话 + 灰色小标签。图标颜色按组区分：PDF 红 #B5300B、图片绿 #0B6E5F、文件紫 #5B3FB0，各配一个浅色底。
- **小工具窗口（办公应用）：** 独立窗口，默认 1040×700、最小 860×560，同样自绘 40 高标题栏（`Controls/WindowTitleBar`，图标 20 + 窗口名）。左侧 200 宽功能列表（导航项样式，分组之间 1px 分隔线），右侧内容层同主窗口。首页是“标题 + 虚线拖放区（点击也能选文件）+ 全部功能格子（4 列白卡片，浅蓝方块图标）”；功能页沿用“标题行 + 卡片 + 底部操作栏”，底栏左边是保存位置 / 进度 / 结果，右边是唯一的大号主按钮。共用样式在 `Apps/AppStyles.xaml`。小工具窗口不弹对话框，提示和错误都写在页面里（信息条、文件行后面的状态）。
- **空状态：** 居中，最大宽 420–460px，状态标题 + 说明 + 一个大号主按钮。

## Elevation & Depth

以色层表达层次（Mica 灰 → 内容层 → 白卡片），卡片本身不投影，只靠 1px 描边。阴影只出现在浮于界面之上的东西：下拉框弹出层、右键菜单、子菜单、提示框、对话框。

### Shadow Vocabulary
- **浮层阴影**（模糊 16、向下偏移 6、不透明度 0.16）：下拉弹出层、菜单、提示框、对话框。
- **对话框遮罩**（scrim，30% 黑）：模态对话框背后整窗覆盖。

### Named Rules
**The Flat Card Rule.** 卡片和底部操作栏不加阴影，只用描边；阴影留给浮层。

## Shapes

- **控件 6px：** 按钮、输入框、下拉框、菜单项。勾选框为 4px，导航和分类项为 7px。
- **卡片 10px：** 功能页卡片。浮层、对话框和内容层左上角保留 8px；对话框底部按钮带只圆下两角。
- **6px：** 信息条、提示框。
- **10px 胶囊：** 标签；开关轨道为 10px 全圆。
- **细条 1.5–3px：** 选中竖条（3×16）、页签下划线（16×3）、进度条（4px 高）、容量条（6px 高）、占比条（3–4px 高）。
- **图标：** 20×20（导航）或 16×16（按钮内）矢量线条，描边 1.3–1.4，圆头圆角，颜色跟随所在控件的前景色。

## Components

### Buttons
- **主按钮：** 系统蓝实底白字，高 32、左右 20、最小宽 96，底边 1px 暗线；悬停/按下变浅；禁用为 #E0E0E0 底、次要墨色字。**大号主按钮** 高 36、左右 28、SemiBold，用于页面级主操作和空状态。
- **标准按钮：** 近白底 + 控件描边，高 32、左右 14；悬停 #F4F4F4，按下 #EFEFEF。可在文字前放 16px 矢量图标，间距 8。
- **文字按钮：** 链接蓝文字，无底，悬停出现透明叠加底。**透明按钮** 同形但用墨色文字，用于工具栏次要操作（上一级、根目录）。
- **焦点：** 键盘焦点为 Win11 双层框（外 2px 墨色、内 1px 白色，外扩 3px）。

### Navigation
- **导航项：** 高 38，圆角 7，图标 20 + 标签间距 14；悬停透明叠加底，选中使用浅蓝底和深蓝前景 + 左侧 3×16 蓝色竖条 + SemiBold。
- **分类项**（垃圾清理分类栏）、**下拉选项**：与导航项同一种选中样式。
- **页签**（启动项分类）：次要墨色文字，选中变墨色 SemiBold，下方居中 16×3 蓝线。

### Cards / Containers
- **卡片：** 白底、1px 卡片描边、8px 圆角、无阴影；内边距按内容 16–24px，列表卡片内边距 0。
- **底部操作栏：** 通栏白底，仅上描边。

### Lists
- **清单行：** 不做选中高亮（勾选框或开关才是操作），行间 1px 分隔线，内边距 16/10/20/10，悬停 #F1F5FC。名称 SemiBold，下面 12px 次要说明，大小数字右对齐。
- **占比条：** 浅灰 #EDEDED 轨道 + 系统蓝填充。

### Inputs / Fields
- **输入框：** 白底、卡片描边、4px 圆角，底部 1px 强描边线；获得焦点时底线变 2px 系统蓝。
- **下拉框：** 外观同标准按钮，右侧 9px 折线箭头；弹出层为白色 8px 圆角浮层。
- **勾选框：** 20px、4px 圆角、强描边；选中为蓝实底白勾。
- **开关：** Win11 开关 40×20，关为描边轨道 + 灰色圆点，开为蓝轨道 + 白点；左侧 13px 状态文字。用按钮实现：先确认，失败不翻转。

### Feedback
- **信息条：** 警示条琥珀底 + 琥珀线，说明条浅蓝灰底；6px 圆角，内边距 14/10。
- **标签：** 10px 胶囊，12px 字。琥珀（需确认 / 建议保留）、蓝浅底（自动更新）、中性灰（程序已不存在）。
- **进度条：** 4px 高，#E0E0E0 轨道；确定进度从左填满，不确定时一段 96px 蓝色来回滑动（1.4s，正弦缓动）。
- **右键菜单：** 白色 8px 圆角浮层，最小宽 200；菜单项高 32、左侧 32px 勾选列、右侧快捷键与下级箭头；悬停透明叠加底。
- **提示框：** #F6F8FC 底、6px 圆角、13px 字、最大宽 460。
- **滚动条：** 12px 宽轨道内 6px 宽灰色滑块，无箭头；不显示横向滚动条。

### Dialogs
模态对话框：整窗 30% 黑遮罩，白色 8px 圆角卡片、浮层阴影，最大宽 540（日志 720）。内容区内边距 24/22/24/20，20px 标题；底部按钮带为 Mica 灰底 + 上描边，内边距 24，按钮间距 8。删除确认框三个按钮等宽：主操作（移到回收站）最左，危险操作是标准按钮配琥珀文字，取消最右；只读对话框（扫描日志）按钮右对齐，主按钮"关闭"同样放在最前（左），"复制全部"在后。

## Do's and Don'ts

### Do:
- **Do** 每个新控件都写自绘模板，颜色引用 App.xaml 里的画刷，不使用系统默认样式。
- **Do** 图标用 `Path` 矢量路径（16 或 20px 线条，描边 1.3–1.4，圆头），描边绑定控件前景色。
- **Do** 新页面沿用"标题行 + 卡片 + 底部操作栏"的骨架和 32px 页边距。
- **Do** 数字用 NumberFont，列内右对齐。
- **Do** 危险操作先弹确认对话框，并在文字里说明能否找回。

### Don't:
- **Don't** 在主按钮、勾选/开、选中、进度与占比之外使用系统蓝。
- **Don't** 在一个页面或对话框里放第二个蓝色主按钮。
- **Don't** 给危险操作用红色或任何彩色实底按钮；警示只用琥珀色。
- **Don't** 使用 Segoe MDL2 Assets 或 Segoe Fluent Icons 图标字体（Win7 没有），也不用字符或 emoji 充当图标。
- **Don't** 跟随系统主题或依赖 Win10/11 专有效果（真 Mica、亚克力），否则 Win7 上外观会不同。
- **Don't** 给卡片加阴影；阴影只给浮层和对话框。
- **Don't** 把 treemap 配色用到界面控件上。
