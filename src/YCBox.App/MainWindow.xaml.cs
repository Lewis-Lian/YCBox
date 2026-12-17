using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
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
        private WindowChrome _chrome;

        /// <summary>空间分析全屏时：没有可拖动的标题区，也不能拖边改大小。</summary>
        private static readonly WindowChrome FullscreenChrome = new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        };

        public MainWindow()
        {
            InitializeComponent();
            var vm = new MainViewModel();
            DataContext = vm;
            SourceInitialized += (s, e) =>
            {
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
                ApplySavedBounds();
            };
            Closing += (s, e) => SaveBounds();
            vm.Space.PropertyChanged += Space_PropertyChanged;
            PreviewKeyDown += Window_PreviewKeyDown;
            SizeChanged += (s, e) =>
            {
                IsNavWide = ActualWidth >= 1000;
                IsTall = ActualHeight >= 640;
            };
        }

        public static readonly DependencyProperty IsNavWideProperty = DependencyProperty.Register(
            nameof(IsNavWide), typeof(bool), typeof(MainWindow), new PropertyMetadata(true));

        /// <summary>窗口够宽时导航显示文字，窄时只显示图标（和 Win11 设置一样）。</summary>
        /// <summary>窗口够高：快速优化对话框里显示每一步的说明（矮的时候只留标题，给清单腾地方）。</summary>
        public static readonly DependencyProperty IsTallProperty = DependencyProperty.Register(
            nameof(IsTall), typeof(bool), typeof(MainWindow), new PropertyMetadata(true));

        public bool IsTall
        {
            get => (bool)GetValue(IsTallProperty);
            set => SetValue(IsTallProperty, value);
        }

        public bool IsNavWide
        {
            get => (bool)GetValue(IsNavWideProperty);
            set => SetValue(IsNavWideProperty, value);
        }

        private MainViewModel Main => (MainViewModel)DataContext;
        private SpaceViewModel Space => Main.Space;

        // ---- 标题栏 ----

        private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

        private void MaximizeRestore_Click(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized)
                SystemCommands.RestoreWindow(this);
            else
                SystemCommands.MaximizeWindow(this);
        }

        private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

        private const int WM_GETMINMAXINFO = 0x0024;

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // 不标记 handled：WPF 自己还要在这条消息里填最小 / 最大拖动尺寸（MinWidth 等）
            if (msg == WM_GETMINMAXINFO)
                FitMaximized(hwnd, lParam);
            return IntPtr.Zero;
        }

        /// <summary>
        /// 去掉系统标题栏后，最大化的窗口默认会往屏幕外多出一圈边框的宽度，内容被切掉。
        /// 这里把最大化尺寸改成所在显示器的工作区（不盖任务栏）；空间分析全屏时用整个显示器。
        /// </summary>
        private void FitMaximized(IntPtr hwnd, IntPtr lParam)
        {
            var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO)) };
            if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
                return;

            var fullscreen = DataContext is MainViewModel vm && vm.Space.IsFullscreen;
            var area = fullscreen ? info.rcMonitor : info.rcWork;
            if (!fullscreen && area.Equals(info.rcMonitor))
                area = LeaveRoomForAutoHideTaskbar(area);

            var mmi = (NativeMethods.MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(NativeMethods.MINMAXINFO));
            mmi.ptMaxPosition.X = area.Left - info.rcMonitor.Left;
            mmi.ptMaxPosition.Y = area.Top - info.rcMonitor.Top;
            mmi.ptMaxSize.X = area.Right - area.Left;
            mmi.ptMaxSize.Y = area.Bottom - area.Top;
            Marshal.StructureToPtr(mmi, lParam, true);
        }

        /// <summary>任务栏设成自动隐藏时工作区就是整个屏幕；窗口要是正好盖满，鼠标移到边上任务栏也出不来，所以在任务栏那边让出 1 像素。</summary>
        private static NativeMethods.RECT LeaveRoomForAutoHideTaskbar(NativeMethods.RECT area)
        {
            var data = new NativeMethods.APPBARDATA { cbSize = Marshal.SizeOf(typeof(NativeMethods.APPBARDATA)) };
            if ((NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref data).ToInt64() & NativeMethods.ABS_AUTOHIDE) == 0)
                return area;
            if (NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETTASKBARPOS, ref data) == IntPtr.Zero)
                data.uEdge = NativeMethods.ABE_BOTTOM;
            switch (data.uEdge)
            {
                case NativeMethods.ABE_LEFT: area.Left += 1; break;
                case NativeMethods.ABE_TOP: area.Top += 1; break;
                case NativeMethods.ABE_RIGHT: area.Right -= 1; break;
                default: area.Bottom -= 1; break;
            }
            return area;
        }

        private static class NativeMethods
        {
            public const int MONITOR_DEFAULTTONEAREST = 2;
            public const int ABM_GETSTATE = 0x4;
            public const int ABM_GETTASKBARPOS = 0x5;
            public const int ABS_AUTOHIDE = 0x1;
            public const int ABE_LEFT = 0;
            public const int ABE_TOP = 1;
            public const int ABE_RIGHT = 2;
            public const int ABE_BOTTOM = 3;

            [StructLayout(LayoutKind.Sequential)]
            public struct POINT
            {
                public int X;
                public int Y;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct RECT
            {
                public int Left;
                public int Top;
                public int Right;
                public int Bottom;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct MINMAXINFO
            {
                public POINT ptReserved;
                public POINT ptMaxSize;
                public POINT ptMaxPosition;
                public POINT ptMinTrackSize;
                public POINT ptMaxTrackSize;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct MONITORINFO
            {
                public int cbSize;
                public RECT rcMonitor;
                public RECT rcWork;
                public int dwFlags;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct APPBARDATA
            {
                public int cbSize;
                public IntPtr hWnd;
                public uint uCallbackMessage;
                public int uEdge;
                public RECT rc;
                public IntPtr lParam;
            }

            [DllImport("user32.dll")]
            public static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

            [DllImport("shell32.dll")]
            public static extern IntPtr SHAppBarMessage(int message, ref APPBARDATA data);
        }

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
                _chrome = WindowChrome.GetWindowChrome(this);
                WindowChrome.SetWindowChrome(this, FullscreenChrome);
                // 先回到普通状态再最大化，最大化尺寸才会按整个显示器重新算（见 FitMaximized）
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
            else
            {
                // 同样先回到普通状态，原来是最大化的话会按工作区重新最大化，不再盖住任务栏
                WindowState = WindowState.Normal;
                WindowChrome.SetWindowChrome(this, _chrome);
                WindowStyle = _restoreStyle;
                ResizeMode = _restoreResize;
                WindowState = _restoreState;
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!Main.IsSpaceTab || Space.IsConfirming || Space.IsLogOpen)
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

        // 通用对话框：打开时焦点放到默认按钮（危险操作默认“取消”），Esc 取消
        private void DialogLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!(bool)e.NewValue)
                return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var d = Infrastructure.Dialog.Current;
                (d.IsDanger ? DialogSafeButton : DialogPrimaryButton).Focus();
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void DialogLayer_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Infrastructure.Dialog.Current.Escape();
                e.Handled = true;
            }
        }

        // 快速优化对话框：打开时焦点放进对话框，Esc 关闭（正在扫描、清理时不关）
        private void QuickLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue)
                Dispatcher.BeginInvoke(new Action(() => QuickDialog.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void QuickLayer_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && Main.QuickStart.CloseCommand.CanExecute(null))
            {
                Main.QuickStart.CloseCommand.Execute(null);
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

        /// <summary>截图模式：打开启动项清单第 index 行的右键菜单。</summary>
        internal ContextMenu OpenStartupMenuForCapture(int index)
        {
            StartupList.UpdateLayout();
            var rows = new List<ListBoxItem>();
            CollectDescendants(StartupList, rows);
            if (index >= rows.Count)
                return null;
            var row = rows[index];
            var host = new List<Grid>();
            CollectDescendants(row, host);
            var grid = host.FirstOrDefault(g => g.ContextMenu != null);
            if (grid == null)
                return null;
            var menu = grid.ContextMenu;
            menu.PlacementTarget = grid;
            menu.Placement = PlacementMode.Relative;
            menu.HorizontalOffset = 260;
            menu.VerticalOffset = 24;
            menu.IsOpen = true;
            return menu;
        }

        private static void CollectDescendants<T>(DependencyObject parent, List<T> found) where T : DependencyObject
        {
            var count = VisualTreeHelper.GetChildrenCount(parent);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    found.Add(match);
                CollectDescendants(child, found);
            }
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
        /// <summary>记住了窗口位置就放回去（屏幕变了、窗口跑到屏幕外就不用）；否则居中。</summary>
        private void ApplySavedBounds()
        {
            var s = Infrastructure.Settings.Current;
            if (!Capture.CaptureMode.IsActive && s.RememberWindow && s.WindowLeft.HasValue && s.WindowTop.HasValue && s.WindowWidth.HasValue && s.WindowHeight.HasValue)
            {
                var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                    SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                var bounds = new Rect(s.WindowLeft.Value, s.WindowTop.Value,
                    Math.Max(MinWidth, s.WindowWidth.Value), Math.Max(MinHeight, s.WindowHeight.Value));
                // 标题栏至少要有一块在屏幕里，才拖得动
                var title = new Rect(bounds.Left, bounds.Top, bounds.Width, 32);
                title.Intersect(screen);
                if (!title.IsEmpty && title.Width >= 120 && bounds.Width <= screen.Width + 16 && bounds.Height <= screen.Height + 16)
                {
                    Left = bounds.Left;
                    Top = bounds.Top;
                    Width = bounds.Width;
                    Height = bounds.Height;
                    if (s.WindowMaximized)
                        WindowState = WindowState.Maximized;
                    return;
                }
            }
            FitToWorkArea();
        }

        private void SaveBounds()
        {
            var s = Infrastructure.Settings.Current;
            if (!s.RememberWindow || Capture.CaptureMode.IsActive)
                return;
            // 空间分析全屏时记的是全屏前的状态
            var maximized = Main.Space.IsFullscreen ? _restoreState == WindowState.Maximized : WindowState == WindowState.Maximized;
            var bounds = WindowState == WindowState.Normal && !Main.Space.IsFullscreen ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
                return;
            s.WindowLeft = bounds.Left;
            s.WindowTop = bounds.Top;
            s.WindowWidth = bounds.Width;
            s.WindowHeight = bounds.Height;
            s.WindowMaximized = maximized;
            Infrastructure.Settings.Save();
        }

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
