using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using YCBox.App.Controls;
using YCBox.App.ViewModels;
using YCBox.Core.Space;

namespace YCBox.App
{
    public partial class MainWindow : Window
    {
        private WindowState _restoreState;
        private WindowStyle _restoreStyle;
        private ResizeMode _restoreResize;

        public MainWindow()
        {
            InitializeComponent();
            var vm = new MainViewModel();
            DataContext = vm;
            SourceInitialized += (s, e) => FitToWorkArea();
            vm.Space.PropertyChanged += Space_PropertyChanged;
            PreviewKeyDown += Window_PreviewKeyDown;
            vm.Moving.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(MovingViewModel.Stage))
                    Dispatcher.BeginInvoke(new Action(FocusMoveDialog), System.Windows.Threading.DispatcherPriority.Input);
            };
        }

        private MainViewModel Main => (MainViewModel)DataContext;
        private SpaceViewModel Space => Main.Space;

        // ---- 全屏 ----

        private void Space_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SpaceViewModel.IsFullscreen))
                ApplyFullscreen(Space.IsFullscreen);
        }

        private void ApplyFullscreen(bool on)
        {
            if (on)
            {
                _restoreState = WindowState;
                _restoreStyle = WindowStyle;
                _restoreResize = ResizeMode;
                // 先回到普通状态再最大化，无边框窗口才会盖住任务栏
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowStyle = _restoreStyle;
                ResizeMode = _restoreResize;
                WindowState = _restoreState;
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!Main.IsSpaceTab || Space.IsConfirming || Space.IsLogOpen || Main.Moving.IsDialogOpen || Main.Settings.IsOpen)
                return;
            if (e.Key == Key.F11 && Space.HasResult)
            {
                Space.IsFullscreen = !Space.IsFullscreen;
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && Space.IsFullscreen)
            {
                Space.IsFullscreen = false;
                e.Handled = true;
            }
        }

        // ---- 键盘：方块图和文件树共用 ----

        private void Space_KeyDown(object sender, KeyEventArgs e)
        {
            var node = Space.Selected;
            if (e.Key == Key.Enter && sender is TreeView && SpaceTree.SelectedItem is SpaceTreeItem item && item.CanOpen)
            {
                Space.Enter(item.Node);
                e.Handled = true;
            }
            else if (e.Key == Key.Back && Space.UpCommand.CanExecute(null))
            {
                Space.UpCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete && node != null)
            {
                // Shift+Delete：永久删除（和资源管理器一样）
                Space.RequestDelete(node, (Keyboard.Modifiers & ModifierKeys.Shift) == 0);
                e.Handled = true;
            }
        }

        private void SpaceTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (FindParent<ToggleButton>(e.OriginalSource as DependencyObject) != null)
                return; // 双击的是展开箭头
            if (SpaceTree.SelectedItem is SpaceTreeItem item && item.CanOpen)
            {
                Space.Enter(item.Node);
                e.Handled = true;
            }
        }

        // 方块图里选中深处的文件时，文件树展开后滚动到那一行
        private void SpaceTreeItem_Selected(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, sender))
                return;
            var container = (TreeViewItem)sender;
            Dispatcher.BeginInvoke(new Action(() => container.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // 右键先选中那一行，菜单才对得上
        private void SpaceTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var container = FindParent<TreeViewItem>(e.OriginalSource as DependencyObject);
            if (container == null)
                return;
            container.IsSelected = true;
            container.Focus();
        }

        // ---- 右键菜单 ----

        private void SpaceTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var node = (SpaceTree.SelectedItem as SpaceTreeItem)?.Node;
            if (node == null)
            {
                e.Handled = true;
                return;
            }
            FillNodeMenu(SpaceTree.ContextMenu, node);
        }

        private void SpaceMap_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var keyboard = e.CursorLeft < 0 || e.CursorTop < 0;
            var node = keyboard ? Space.Selected : SpaceMap.NodeAt(new Point(e.CursorLeft, e.CursorTop));
            if (node == null)
            {
                e.Handled = true;
                return;
            }
            Space.Selected = node;
            var menu = SpaceMap.ContextMenu;
            FillNodeMenu(menu, node);
            if (keyboard && SpaceMap.SelectedCenter() is Point center)
            {
                menu.PlacementTarget = SpaceMap;
                menu.Placement = PlacementMode.Relative;
                menu.HorizontalOffset = center.X;
                menu.VerticalOffset = center.Y;
            }
            else
            {
                menu.Placement = PlacementMode.MousePoint;
                menu.HorizontalOffset = 0;
                menu.VerticalOffset = 0;
            }
        }

        private static MenuItem Item(string header, Action action, bool enabled = true, string gesture = null)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture ?? "" };
            item.Click += (s, e) => action();
            return item;
        }

        private static MenuItem Check(string header, bool isChecked, Action action, bool enabled = true)
        {
            var item = Item(header, action, enabled);
            item.IsChecked = isChecked;
            return item;
        }

        /// <summary>文件 / 文件夹的右键菜单。</summary>
        private void FillNodeMenu(ContextMenu menu, SpaceNode node)
        {
            menu.Items.Clear();
            var folder = node.IsDirectory && !node.IsLink;
            var idle = !Space.IsScanning && !Space.IsBusy && !Space.IsDeleting;

            menu.Items.Add(Item("进入文件夹", () => Space.Enter(node), folder && node.HasChildren, "Enter"));
            if (!node.IsDirectory && !node.IsSmallFiles)
                menu.Items.Add(Item("打开", () => Space.OpenFile(node)));
            menu.Items.Add(Item("在资源管理器中显示", () => Space.Reveal(node)));
            menu.Items.Add(Item("复制完整路径", () => Space.CopyPath(node)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(folder ? "刷新此文件夹" : "刷新所在文件夹", () => { var _ = Space.RefreshAsync(node); }, idle));

            var tags = new MenuItem { Header = "颜色标记", IsEnabled = !node.IsSmallFiles };
            for (var i = 0; i < SpaceFilter.TagLabels.Length; i++)
            {
                var tag = i;
                var sub = Item(i == 0 ? "清除标记" : SpaceFilter.TagLabels[i], () => Space.SetTag(node, tag), i > 0 || node.Tag != 0);
                if (i > 0)
                {
                    sub.IsChecked = node.Tag == i;
                    sub.Icon = new Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(SpacePalette.Tags[i]) };
                }
                tags.Items.Add(sub);
            }
            menu.Items.Add(tags);

            // 搬到其他盘：只对文件夹显示；不能搬时灰掉，鼠标停上去显示原因
            if (node.IsDirectory && !node.IsSmallFiles)
            {
                menu.Items.Add(new Separator());
                var check = node.IsLink ? null : Main.Moving.Check(node.FullPath);
                var move = Item("搬到其他盘…", () => Main.Moving.PlanMove(node.FullPath, node.Size, node.FileCount, () =>
                {
                    var _ = Space.RefreshAsync(node.Parent ?? node);
                }), idle && check != null && check.Allowed);
                if (check != null && !check.Allowed)
                {
                    move.ToolTip = check.Reason;
                    ToolTipService.SetShowOnDisabled(move, true);
                }
                else if (node.IsLink)
                {
                    move.ToolTip = Main.Moving.BlockReasonFor(node.FullPath) ?? "这是一个链接，不能再搬。";
                    ToolTipService.SetShowOnDisabled(move, true);
                }
                menu.Items.Add(move);
            }

            menu.Items.Add(new Separator());
            var can = Space.CanDeleteNode(node);
            menu.Items.Add(Item("删除（移到回收站）…", () => Space.RequestDelete(node, true), can, "Delete"));
            menu.Items.Add(Item("删除（永久删除）…", () => Space.RequestDelete(node, false), can, "Shift+Delete"));
            var reason = Space.BlockReasonFor(node);
            if (reason != null)
            {
                menu.Items.Add(new MenuItem
                {
                    Header = new TextBlock { Text = "不能删除：" + reason, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 },
                    IsEnabled = false,
                });
            }
        }

        /// <summary>“视图”菜单。</summary>
        private ContextMenu BuildViewMenu()
        {
            var s = Space;
            var idle = s.HasResult && !s.IsScanning && !s.IsBusy;
            var menu = new ContextMenu { PlacementTarget = SpaceViewMenuButton, Placement = PlacementMode.Bottom };
            menu.Items.Add(Item("新建视图", s.NewView, s.HasResult));
            menu.Items.Add(Item("返回扫描根目录", () => s.HomeCommand.Execute(null), s.HomeCommand.CanExecute(null)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Check("按目录分支配色", !s.ColorByType, () => s.ColorByType = false));
            menu.Items.Add(Check("按文件类型配色", s.ColorByType, () => s.ColorByType = true));
            menu.Items.Add(Item("减少层级（现在 " + s.Depth + " 层）", () => s.Depth = s.Depth - 1, s.Depth > 1));
            menu.Items.Add(Item("增加层级", () => s.Depth = s.Depth + 1, s.Depth < 8));
            menu.Items.Add(new Separator());
            menu.Items.Add(Check("显示文件列表", s.ShowList, () => s.ShowList = !s.ShowList));
            menu.Items.Add(Check("缩放动画", s.Animations, () => s.Animations = !s.Animations));
            menu.Items.Add(Check("监视文件变化（会增加开销）", s.WatchChanges, () => s.WatchChanges = !s.WatchChanges, s.HasResult));
            menu.Items.Add(Check("统计 NTFS 备用数据流（下次扫描生效）", s.AlternateStreams, () => s.AlternateStreams = !s.AlternateStreams));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("刷新当前目录", () => { var _ = s.RefreshCurrentAsync(); }, idle));
            menu.Items.Add(Item("导出 CSV 报告…", () => { var _ = s.ExportAsync(); }, s.HasResult));
            menu.Items.Add(Item("查看扫描日志", () => s.IsLogOpen = true, s.HasResult));
            return menu;
        }

        private void SpaceViewMenu_Click(object sender, RoutedEventArgs e)
        {
            BuildViewMenu().IsOpen = true;
        }

        // ---- 删除确认 / 日志面板 ----

        // 删除确认面板：出现时焦点放到对应按钮上，Esc 取消；关闭后焦点回到文件树
        private void ConfirmLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue)
                Dispatcher.BeginInvoke(new Action(() => (Space.ConfirmPrefersRecycle ? RecycleButton : PermanentButton).Focus()),
                    System.Windows.Threading.DispatcherPriority.Input);
            else
                SpaceTree.Focus();
        }

        private void ConfirmLayer_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !Space.IsDeleting)
            {
                Space.CancelDeleteCommand.Execute(null);
                e.Handled = true;
            }
        }

        // 搬家对话框：确认时焦点在“开始搬家”，结果出来后在“好”；Esc 等同取消 / 关闭
        private void MoveLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue)
                Dispatcher.BeginInvoke(new Action(FocusMoveDialog), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void FocusMoveDialog()
        {
            if (Main.Moving.IsResult)
                MoveCloseButton.Focus();
            else if (Main.Moving.IsConfirm)
                MoveConfirmButton.Focus();
        }

        private void MoveLayer_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
                return;
            var moving = Main.Moving;
            if (moving.IsResult)
                moving.CloseCommand.Execute(null);
            else if (moving.IsConfirm)
                moving.CancelCommand.Execute(null);
            e.Handled = true;
        }

        private void SettingsLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue)
                Dispatcher.BeginInvoke(new Action(() => SettingsCloseButton.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void SettingsLayer_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                MoveRootBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                Main.Settings.IsOpen = false;
                e.Handled = true;
            }
        }

        // 目标文件夹输入框：回车立即生效
        private void MoveRootBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                MoveRootBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                e.Handled = true;
            }
        }

        private void LogLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue)
                Dispatcher.BeginInvoke(new Action(() => LogCloseButton.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void LogLayer_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Space.IsLogOpen = false;
                e.Handled = true;
            }
        }

        // ---- 截图模式用 ----

        internal ContextMenu OpenNodeMenuForCapture(SpaceNode node)
        {
            Space.Selected = node;
            var menu = SpaceMap.ContextMenu;
            FillNodeMenu(menu, node);
            var center = SpaceMap.SelectedCenter() ?? new Point(40, 40);
            menu.PlacementTarget = SpaceMap;
            menu.Placement = PlacementMode.Relative;
            menu.HorizontalOffset = center.X;
            menu.VerticalOffset = center.Y;
            menu.IsOpen = true;
            return menu;
        }

        internal ContextMenu OpenViewMenuForCapture()
        {
            var menu = BuildViewMenu();
            menu.IsOpen = true;
            return menu;
        }

        // ----

        private static T FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            while (child != null && !(child is T))
                child = child is Visual || child is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(child) : LogicalTreeHelper.GetParent(child);
            return child as T;
        }

        /// <summary>老电脑常见 1366×768 + 125% 缩放，工作区只有约 574 高，窗口要缩到放得下。</summary>
        private void FitToWorkArea()
        {
            var area = SystemParameters.WorkArea;
            Width = Math.Max(MinWidth, Math.Min(Width, area.Width));
            Height = Math.Max(MinHeight, Math.Min(Height, area.Height));
            Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        }
    }
}
