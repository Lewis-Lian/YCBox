---
version: 1
slug: "src-ycbox-app-mainwindow-xaml"
primary_target: "src/YCBox.App/MainWindow.xaml"
related_targets: []
---

MODE: operate
FORM: canon — standard Windows 11; the user picked the category standard on purpose (seed:0d2d9ae7f063a7b6)
DIRECTION: Win11 Settings-style shell. Mica-grey window #F3F3F3; left navigation 208px (icons only below 1000px window width) with a 3px accent pill on the selected item; content layer #F9F9F9 with an 8px top-left radius; white 8px-radius cards with #E5E5E5 stroke. System blue #0067C0 only for the primary button, checked/on states, selection and progress. Amber #8A5300 on #FFF4CE for warnings. Page title 26 SemiBold; body 14 Microsoft YaHei UI; numbers Segoe UI. Every control is self-drawn, so Win7, Win10 and Win11 look the same.
SURFACES: 垃圾清理 (drive card + summary card, or category rail + list card; bottom command bar holding the only primary action 一键清理); 空间分析 (treemap card + file-tree card, bottom detail bar); 启动项 (info bar, pivot tabs, list card with Win11 toggle switches).
COMP: .impeccable/mocks/decision/canon.html and .impeccable/mocks/win11-demo.html
FINISH: verified with CI --capture screenshots at 1100x720 and 860x540.
