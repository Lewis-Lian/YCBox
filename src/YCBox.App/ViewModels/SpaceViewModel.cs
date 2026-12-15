using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FluentCleaner.Models;
using YCBox.App.Controls;
using YCBox.App.Infrastructure;
using YCBox.Core.Space;

namespace YCBox.App.ViewModels
{
    /// <summary>可选的分析位置：本机磁盘，或用户选的文件夹。</summary>
    public sealed class SpaceLocation
    {
        public SpaceLocation(string label, string path)
        {
            Label = label;
            Path = path;
        }

        public string Label { get; }
        public string Path { get; }
        public override string ToString() => Label;
    }

    /// <summary>右侧文件树的一行。文件夹展开时才加载下级。</summary>
    public sealed class SpaceTreeItem : ObservableObject
    {
        private readonly SpaceViewModel _owner;
        private readonly long _parentSize;
        private readonly int _branch;
        private readonly bool _showLocation;
        private bool _expanded;
        private bool _selected;
        private bool _loaded;

        /// <summary>占位行（让未加载的文件夹显示展开箭头）。</summary>
        internal SpaceTreeItem()
        {
            Level = 0;
        }

        internal SpaceTreeItem(SpaceViewModel owner, SpaceNode node, long parentSize, int branch, int level, bool showLocation)
        {
            _owner = owner;
            Node = node;
            _parentSize = parentSize;
            _branch = branch;
            _showLocation = showLocation;
            Level = level;
            if (CanExpand)
                Children.Add(new SpaceTreeItem());
        }

        public SpaceNode Node { get; }
        public bool IsPlaceholder => Node == null;
        public int Level { get; }
        public Thickness Indent => new Thickness(Level * 16, 0, 0, 0);
        public ObservableCollection<SpaceTreeItem> Children { get; } = new ObservableCollection<SpaceTreeItem>();

        public string Name => Node == null ? "正在加载…" : Node.IsLink ? Node.Name + "（链接）" : Node.Name;
        public long Bytes => Node == null ? 0 : _owner.SizeOf(Node);
        public string SizeText => Node == null ? "" : ScanResult.FormatBytes(Bytes);
        public double Ratio => _parentSize > 0 ? Math.Min(1, (double)Bytes / _parentSize) : 0;
        public double RestRatio => 1 - Ratio;
        public string PercentText => Node == null ? "" : Ratio >= 0.001 ? Ratio.ToString("P1") : "<0.1%";
        public ImageSource Icon => ShellIcons.For(Node);

        public string Kind
        {
            get
            {
                if (Node == null)
                    return null;
                if (_showLocation)
                    return Node.Parent?.FullPath;
                if (Node.IsSmallFiles)
                    return "小于 1 MB 的文件合计";
                if (Node.IsLink)
                    return "目录链接，指向别处，未计入";
                if (Node.Denied)
                    return "没有权限读取";
                var date = Node.Modified == DateTime.MinValue ? "" : " · " + Node.Modified.ToString("yyyy-MM-dd");
                if (Node.IsDirectory)
                    return Node.FileCount.ToString("N0") + " 个文件" + date;
                var ext = Node.Extension.TrimStart('.').ToUpperInvariant();
                return (ext.Length == 0 ? "文件" : ext + " 文件") + date;
            }
        }

        public Brush Accent => Node == null ? null : Freeze(new SolidColorBrush(SpacePalette.For(Node, _branch, _owner.ColorByType)));

        public SpaceHint Hint => Node == null || Node.IsSmallFiles ? null : SpaceHints.For(Node.FullPath);
        public bool HasHint => Hint != null;
        public string HintText => Hint?.Text;
        public bool HintIsKeep => Hint?.Kind == HintKind.Keep;
        public bool HintIsCleanable => Hint?.Kind == HintKind.Cleanable;

        public string TagText => Node == null || Node.Tag == 0 ? null : SpaceFilter.TagLabels[Node.Tag];
        public bool HasTag => TagText != null;
        public Brush TagBrush => HasTag ? Freeze(new SolidColorBrush(SpacePalette.Tags[Node.Tag])) : null;

        public bool CanExpand => Node != null && !_showLocation && Node.IsDirectory && !Node.IsLink && Node.HasChildren;
        public bool CanOpen => CanExpand;

        public bool IsExpanded
        {
            get => _expanded;
            set
            {
                if (!SetProperty(ref _expanded, value))
                    return;
                if (value)
                    Load();
            }
        }

        public bool IsSelected
        {
            get => _selected;
            set
            {
                if (!SetProperty(ref _selected, value))
                    return;
                if (value && Node != null)
                    _owner.SelectFromTree(Node);
            }
        }

        internal void Load()
        {
            if (_loaded || !CanExpand)
                return;
            _loaded = true;
            Children.Clear();
            var size = _owner.SizeOf(Node);
            foreach (var child in _owner.VisibleChildren(Node).Take(SpaceViewModel.RowLimit))
                Children.Add(_owner.CreateItem(child, size, _branch, Level + 1, false));
        }

        /// <summary>颜色标记或配色变了：刷新颜色。</summary>
        internal void RefreshLook()
        {
            OnPropertyChanged(nameof(Accent));
            OnPropertyChanged(nameof(TagText));
            OnPropertyChanged(nameof(HasTag));
            OnPropertyChanged(nameof(TagBrush));
        }

        private static T Freeze<T>(T freezable) where T : Freezable
        {
            freezable.Freeze();
            return freezable;
        }
    }

    /// <summary>一个视图：同一次扫描结果的不同位置 / 筛选 / 层级。</summary>
    public sealed class SpaceViewTab : ObservableObject
    {
        private bool _isActive;
        private string _title;

        public SpaceNode Folder { get; set; }
        public string FilterText { get; set; }
        public int Depth { get; set; } = 3;

        public string Title
        {
            get => _title;
            set => SetProperty(ref _title, value);
        }

        public bool IsActive
        {
            get => _isActive;
            set => SetProperty(ref _isActive, value);
        }
    }

    /// <summary>“按文件类型配色”的图例。</summary>
    public sealed class SpaceLegendItem
    {
        public SpaceLegendItem(SpaceFileKind kind)
        {
            Label = SpaceFileTypes.Label(kind);
            var brush = new SolidColorBrush(SpacePalette.TypeColor(kind));
            brush.Freeze();
            Brush = brush;
        }

        public string Label { get; }
        public Brush Brush { get; }
    }

    public sealed class SpaceViewModel : ObservableObject
    {
        /// <summary>每个文件夹最多列出的行数（太多会卡）。</summary>
        public const int RowLimit = 1000;

        private CancellationTokenSource _cts;
        private SpacePauseGate _pause;
        private bool _isScanning;
        private bool _isBusy;
        private string _progressText;
        private string _statusText;
        private string _noticeText;
        private SpaceNode _root;
        private SpaceNode _folder;
        private SpaceNode _selected;
        private SpaceLocation _location;
        private bool _showLargest;
        private bool _isDeleting;
        private SpaceNode _confirmTarget;
        private string _lastAction;
        private double? _progressFraction;
        private int _revision;
        private string _filterText = "";
        private SpaceSizes _sizes = new SpaceSizes(SpaceFilter.Empty);
        private int _depth = 3;
        private bool _colorByType;
        private bool _showList = true;
        private bool _animations = true;
        private bool _watchChanges;
        private bool _alternateStreams;
        private bool _isFullscreen;
        private bool _isLogOpen;
        private bool _syncingTree;
        private SpaceViewTab _activeView;
        private SpaceScanResult _lastResult;
        private readonly List<string> _log = new List<string>();
        private readonly Dictionary<SpaceNode, SpaceTreeItem> _items = new Dictionary<SpaceNode, SpaceTreeItem>();
        private FileSystemWatcher _watcher;
        private readonly HashSet<string> _changedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _watchTimer;

        public SpaceViewModel()
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                        continue;
                    var root = drive.RootDirectory.FullName;
                    var system = string.Equals(root, SpaceHints.SystemRoot, StringComparison.OrdinalIgnoreCase);
                    var label = root.TrimEnd('\\') + (system ? " 系统盘" : string.IsNullOrEmpty(drive.VolumeLabel) ? "" : " " + drive.VolumeLabel)
                                + "　可用 " + ScanResult.FormatBytes(drive.AvailableFreeSpace) + " / " + ScanResult.FormatBytes(drive.TotalSize);
                    Locations.Add(new SpaceLocation(label, root));
                }
                catch (Exception)
                {
                    // 读不到的盘不列出
                }
            }
            _location = Locations.FirstOrDefault(l => string.Equals(l.Path, SpaceHints.SystemRoot, StringComparison.OrdinalIgnoreCase))
                        ?? Locations.FirstOrDefault();

            foreach (SpaceFileKind kind in Enum.GetValues(typeof(SpaceFileKind)))
                Legend.Add(new SpaceLegendItem(kind));

            _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _watchTimer.Tick += async (_, __) => await ApplyWatchedChangesAsync();

            ScanCommand = new AsyncCommand(ScanAsync, () => !IsScanning && !IsBusy && Location != null);
            StopCommand = new AsyncCommand(() => { _pause?.Resume(); _cts?.Cancel(); return Task.CompletedTask; }, () => IsScanning);
            PauseCommand = new AsyncCommand(() => { TogglePause(); return Task.CompletedTask; }, () => IsScanning);
            ChooseFolderCommand = new AsyncCommand(ChooseFolderAsync, () => !IsScanning && !IsBusy);
            UpCommand = new AsyncCommand(() => { Enter(Folder?.Parent); return Task.CompletedTask; }, () => Folder?.Parent != null);
            HomeCommand = new AsyncCommand(() => { Enter(_root); return Task.CompletedTask; }, () => _root != null && Folder != _root);
            RevealCommand = new AsyncCommand(() => { Reveal(Selected); return Task.CompletedTask; }, () => Selected != null);
            OpenCommand = new RelayCommand(p => Open(p as SpaceNode ?? (p as SpaceTreeItem)?.Node));
            ToggleLargestCommand = new AsyncCommand(() => { ShowLargest = !ShowLargest; return Task.CompletedTask; }, () => HasResult);
            RequestDeleteCommand = new AsyncCommand(() => { RequestDelete(Selected, true); return Task.CompletedTask; }, () => CanDelete);
            CancelDeleteCommand = new AsyncCommand(() => { ConfirmTarget = null; return Task.CompletedTask; });
            RecycleCommand = new AsyncCommand(() => DeleteAsync(toRecycleBin: true), () => ConfirmTarget != null && !IsDeleting);
            DeletePermanentlyCommand = new AsyncCommand(() => DeleteAsync(toRecycleBin: false), () => ConfirmTarget != null && !IsDeleting);
            ClearFilterCommand = new AsyncCommand(() => { FilterText = ""; return Task.CompletedTask; }, () => !string.IsNullOrEmpty(FilterText));
            ActivateViewCommand = new RelayCommand(p => ActivateView(p as SpaceViewTab));
            CloseViewCommand = new RelayCommand(p => CloseView(p as SpaceViewTab));
            NewViewCommand = new AsyncCommand(() => { NewView(); return Task.CompletedTask; }, () => HasResult);
            CloseLogCommand = new AsyncCommand(() => { IsLogOpen = false; return Task.CompletedTask; });
            CopyLogCommand = new AsyncCommand(() => { CopyText(LogText, "日志已复制。"); return Task.CompletedTask; });
            ToggleFullscreenCommand = new AsyncCommand(() => { IsFullscreen = !IsFullscreen; return Task.CompletedTask; });
        }

        /// <summary>删除后磁盘空间变了（让账户头刷新余额）。</summary>
        public event EventHandler DiskChanged;

        public ObservableCollection<SpaceLocation> Locations { get; } = new ObservableCollection<SpaceLocation>();
        public ObservableCollection<SpaceNode> Breadcrumbs { get; } = new ObservableCollection<SpaceNode>();
        public ObservableCollection<SpaceTreeItem> Rows { get; } = new ObservableCollection<SpaceTreeItem>();
        public ObservableCollection<SpaceViewTab> Views { get; } = new ObservableCollection<SpaceViewTab>();
        public ObservableCollection<SpaceLegendItem> Legend { get; } = new ObservableCollection<SpaceLegendItem>();

        public AsyncCommand ScanCommand { get; }
        public AsyncCommand StopCommand { get; }
        public AsyncCommand PauseCommand { get; }
        public AsyncCommand ChooseFolderCommand { get; }
        public AsyncCommand UpCommand { get; }
        public AsyncCommand HomeCommand { get; }
        public AsyncCommand RevealCommand { get; }
        public ICommand OpenCommand { get; }
        public AsyncCommand ToggleLargestCommand { get; }
        public AsyncCommand RequestDeleteCommand { get; }
        public AsyncCommand CancelDeleteCommand { get; }
        public AsyncCommand RecycleCommand { get; }
        public AsyncCommand DeletePermanentlyCommand { get; }
        public AsyncCommand ClearFilterCommand { get; }
        public ICommand ActivateViewCommand { get; }
        public ICommand CloseViewCommand { get; }
        public AsyncCommand NewViewCommand { get; }
        public AsyncCommand CloseLogCommand { get; }
        public AsyncCommand CopyLogCommand { get; }
        public AsyncCommand ToggleFullscreenCommand { get; }

        public SpaceLocation Location
        {
            get => _location;
            set => SetProperty(ref _location, value);
        }

        // ---- 扫描状态 ----

        public bool IsScanning
        {
            get => _isScanning;
            private set
            {
                if (!SetProperty(ref _isScanning, value))
                    return;
                OnPropertyChanged(nameof(IsIdle));
                OnPropertyChanged(nameof(ShowResult));
                OnPropertyChanged(nameof(ProgressUnknown));
                OnPropertyChanged(nameof(IsPaused));
                OnPropertyChanged(nameof(PauseText));
                RaiseDeleteState();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>正在刷新某个文件夹（重新扫描一部分）。</summary>
        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (!SetProperty(ref _isBusy, value))
                    return;
                RaiseDeleteState();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsPaused => IsScanning && _pause?.IsPaused == true;
        public string PauseText => IsPaused ? "继续" : "暂停";

        private void TogglePause()
        {
            if (_pause == null)
                return;
            if (_pause.IsPaused)
                _pause.Resume();
            else
                _pause.Pause();
            if (_pause.IsPaused)
                ProgressText = "已暂停。点“继续”接着扫描。";
            OnPropertyChanged(nameof(IsPaused));
            OnPropertyChanged(nameof(PauseText));
        }

        public bool HasResult => _root != null;
        public bool IsIdle => !IsScanning && !HasResult;
        public bool ShowResult => !IsScanning && HasResult;

        /// <summary>快速扫描时的进度（0~100）；不知道总量时进度条来回移动。</summary>
        public double ProgressValue => (_progressFraction ?? 0) * 100;
        public bool ProgressUnknown => IsScanning && _progressFraction == null;

        private void SetFraction(double? value)
        {
            _progressFraction = value;
            OnPropertyChanged(nameof(ProgressValue));
            OnPropertyChanged(nameof(ProgressUnknown));
        }

        public string ProgressText
        {
            get => _progressText;
            private set => SetProperty(ref _progressText, value);
        }

        /// <summary>底栏的扫描概况。</summary>
        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        public string NoticeText
        {
            get => _noticeText;
            private set
            {
                if (SetProperty(ref _noticeText, value))
                    OnPropertyChanged(nameof(HasNotice));
            }
        }

        public bool HasNotice => !string.IsNullOrEmpty(NoticeText);
        public string ScanButtonText => HasResult ? "重新分析" : "开始分析";

        // ---- 视图设置 ----

        public string FilterText
        {
            get => _filterText;
            set
            {
                if (!SetProperty(ref _filterText, value ?? ""))
                    return;
                ApplyFilter();
            }
        }

        public string FilterError => _sizes.Filter.Error;
        public bool HasFilterError => !string.IsNullOrEmpty(FilterError);
        public bool IsFiltered => !_sizes.Filter.IsEmpty;

        /// <summary>按筛选后的大小（给方块图用）。</summary>
        public Func<SpaceNode, long> SizeFunc { get; private set; }

        public long SizeOf(SpaceNode node) => _sizes.Of(node);

        private void ApplyFilter()
        {
            _sizes = new SpaceSizes(SpaceFilter.Parse(_filterText));
            SizeFunc = _sizes.Of;
            OnPropertyChanged(nameof(SizeFunc));
            OnPropertyChanged(nameof(FilterError));
            OnPropertyChanged(nameof(HasFilterError));
            OnPropertyChanged(nameof(IsFiltered));
            if (_activeView != null)
                _activeView.FilterText = _filterText;
            RebuildRows();
            RaiseMapState();
            CommandManager.InvalidateRequerySuggested();
        }

        public int Depth
        {
            get => _depth;
            set
            {
                if (!SetProperty(ref _depth, Math.Max(1, Math.Min(8, value))))
                    return;
                if (_activeView != null)
                    _activeView.Depth = _depth;
            }
        }

        public bool ColorByType
        {
            get => _colorByType;
            set
            {
                if (!SetProperty(ref _colorByType, value))
                    return;
                foreach (var item in _items.Values)
                    item.RefreshLook();
                Revision++;
            }
        }

        public bool ShowList
        {
            get => _showList;
            set => SetProperty(ref _showList, value);
        }

        public bool Animations
        {
            get => _animations;
            set => SetProperty(ref _animations, value);
        }

        public bool WatchChanges
        {
            get => _watchChanges;
            set
            {
                if (!SetProperty(ref _watchChanges, value))
                    return;
                if (value)
                    StartWatcher();
                else
                    StopWatcher();
            }
        }

        /// <summary>下次扫描时把 NTFS 备用数据流也算进去。</summary>
        public bool AlternateStreams
        {
            get => _alternateStreams;
            set => SetProperty(ref _alternateStreams, value);
        }

        public bool IsFullscreen
        {
            get => _isFullscreen;
            set
            {
                if (SetProperty(ref _isFullscreen, value))
                    OnPropertyChanged(nameof(FullscreenText));
            }
        }

        public string FullscreenText => IsFullscreen ? "退出全屏" : "全屏";

        /// <summary>方块图在树或颜色变了后重新布局。</summary>
        public int Revision
        {
            get => _revision;
            private set => SetProperty(ref _revision, value);
        }

        // ---- 位置与选择 ----

        /// <summary>方块图当前显示的文件夹。</summary>
        public SpaceNode Folder
        {
            get => _folder;
            private set
            {
                if (!SetProperty(ref _folder, value))
                    return;
                if (_activeView != null)
                {
                    _activeView.Folder = value;
                    _activeView.Title = value?.Name;
                }
                RebuildBreadcrumbs();
                RebuildRows();
                RaiseMapState();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>选中的节点（方块图和文件树同步）。</summary>
        public SpaceNode Selected
        {
            get => _selected;
            set
            {
                if (!SetProperty(ref _selected, value))
                    return;
                OnPropertyChanged(nameof(SelectedTitle));
                OnPropertyChanged(nameof(HasSelection));
                _lastAction = null;
                RaiseDeleteState();
                if (!_syncingTree)
                    RevealInTree(value);
                CommandManager.InvalidateRequerySuggested();
            }
        }

        internal void SelectFromTree(SpaceNode node)
        {
            _syncingTree = true;
            try
            {
                Selected = node;
            }
            finally
            {
                _syncingTree = false;
            }
        }

        public bool HasSelection => Selected != null;

        public string SelectedTitle => Selected == null ? null
            : Selected.IsSmallFiles ? Selected.FullPath + "（" + Selected.Name + "）" : Selected.FullPath;

        public string SelectedDetail
        {
            get
            {
                if (Selected == null)
                    return _lastAction ?? "双击缩放 · 右键查看更多操作 · 方向键选择 · Enter 进入 · Backspace 返回上一级";
                var text = ScanResult.FormatBytes(SizeOf(Selected));
                if (Selected.IsDirectory && !Selected.IsLink)
                    text += " · " + Selected.FileCount.ToString("N0") + " 个文件";
                if (Selected.Modified != DateTime.MinValue)
                    text += " · 修改于 " + Selected.Modified.ToString("yyyy-MM-dd HH:mm");
                var extra = DeleteBlockReason ?? (Selected.IsSmallFiles ? null : SpaceHints.For(Selected.FullPath)?.Text);
                return extra == null ? text : text + " · " + extra;
            }
        }

        /// <summary>选中项不能删除时，详情用琥珀色。</summary>
        public bool SelectedDetailIsWarning => DeleteBlockReason != null;

        // ---- 文件树 ----

        public bool ShowLargest
        {
            get => _showLargest;
            set
            {
                if (!SetProperty(ref _showLargest, value))
                    return;
                OnPropertyChanged(nameof(ListTitle));
                OnPropertyChanged(nameof(LargestButtonText));
                RebuildRows();
            }
        }

        public string ListTitle => ShowLargest ? "最大的 100 个文件 · 占整个位置"
            : "文件树 · 占当前文件夹" + (Folder?.Children != null && Folder.Children.Count > RowLimit ? "（前 " + RowLimit + " 项）" : "");

        public string LargestButtonText => ShowLargest ? "看文件树" : "看最大的文件";

        /// <summary>按当前筛选可见的下级，按筛选后大小排序。</summary>
        internal IEnumerable<SpaceNode> VisibleChildren(SpaceNode node)
        {
            if (node?.Children == null)
                return Enumerable.Empty<SpaceNode>();
            if (_sizes.Filter.IsEmpty)
                return node.Children;
            return node.Children.Where(c => _sizes.Of(c) > 0).OrderByDescending(c => _sizes.Of(c));
        }

        internal SpaceTreeItem CreateItem(SpaceNode node, long parentSize, int branch, int level, bool showLocation)
        {
            var item = new SpaceTreeItem(this, node, parentSize, branch, level, showLocation);
            _items[node] = item;
            return item;
        }

        private void RebuildRows()
        {
            Rows.Clear();
            _items.Clear();
            OnPropertyChanged(nameof(ListTitle));
            if (_root == null || Folder == null)
                return;
            if (ShowLargest)
            {
                var total = SizeOf(_root);
                foreach (var f in SpaceScanner.LargestFiles(_root, 100))
                {
                    if (_sizes.Filter.IsEmpty || _sizes.Filter.Matches(f))
                        Rows.Add(CreateItem(f, total, 0, 0, true));
                }
                return;
            }
            var size = SizeOf(Folder);
            var i = 0;
            foreach (var child in VisibleChildren(Folder).Take(RowLimit))
                Rows.Add(CreateItem(child, size, i++, 0, false));
            if (Selected != null)
                RevealInTree(Selected);
        }

        /// <summary>在文件树里展开到这个节点并选中。</summary>
        private void RevealInTree(SpaceNode node)
        {
            foreach (var item in _items.Values.Where(i => i.IsSelected && i.Node != node).ToList())
                item.IsSelected = false;
            if (node == null || Folder == null)
                return;
            if (!_items.ContainsKey(node) && node.IsUnder(Folder) && !ShowLargest)
            {
                var chain = node.Ancestors().TakeWhile(n => n != Folder).Reverse().ToList();
                foreach (var step in chain.Take(chain.Count - 1))
                {
                    if (!_items.TryGetValue(step, out var parent))
                        break;
                    parent.IsExpanded = true;
                }
            }
            if (_items.TryGetValue(node, out var target))
            {
                _syncingTree = true;
                try
                {
                    target.IsSelected = true;
                }
                finally
                {
                    _syncingTree = false;
                }
            }
        }

        private void RebuildBreadcrumbs()
        {
            Breadcrumbs.Clear();
            if (Folder == null)
                return;
            foreach (var n in Folder.Ancestors().Reverse())
                Breadcrumbs.Add(n);
        }

        // ---- 方块图空状态 ----

        public bool ShowMapEmpty => ShowResult && Folder != null && SizeOf(Folder) <= 0;
        public string MapEmptyTitle => IsFiltered ? "没有符合筛选条件的文件" : "这个位置没有可显示的文件";
        public string MapEmptyText => IsFiltered
            ? "清空或调整筛选条件再试一次。“N 个小文件”合计不参与筛选。"
            : "换一个位置，或回到上一级看看；零字节文件和跳过的目录在右侧列表里。";

        private void RaiseMapState()
        {
            OnPropertyChanged(nameof(ShowMapEmpty));
            OnPropertyChanged(nameof(MapEmptyTitle));
            OnPropertyChanged(nameof(MapEmptyText));
        }

        // ---- 导航 ----

        /// <summary>进入文件夹（文件则跳到所在文件夹并选中）。</summary>
        public void Enter(SpaceNode node)
        {
            if (node == null)
                return;
            if (node.IsDirectory && !node.IsLink && node.HasChildren)
            {
                if (ShowLargest)
                {
                    _showLargest = false;
                    OnPropertyChanged(nameof(ShowLargest));
                    OnPropertyChanged(nameof(LargestButtonText));
                }
                var previous = Folder;
                Folder = node;
                // 返回上一级时选中刚才所在的文件夹，方便继续用键盘
                Selected = previous != null && previous.IsUnder(node) && previous != node
                    ? previous.Ancestors().FirstOrDefault(a => a.Parent == node)
                    : null;
            }
            else
            {
                if (node.Parent != null && node.Parent != Folder && !node.IsUnder(Folder ?? node))
                    Folder = node.Parent;
                Selected = node;
            }
        }

        private void Open(SpaceNode node) => Enter(node);

        // ---- 右键菜单里的操作 ----

        public void Reveal(SpaceNode node)
        {
            if (node == null)
                return;
            try
            {
                if (node.IsSmallFiles || node.Parent == null)
                    Process.Start("explorer.exe", "\"" + node.FullPath + "\"");
                else
                    Process.Start("explorer.exe", "/select,\"" + node.FullPath + "\"");
            }
            catch (Exception ex)
            {
                NoticeText = "无法打开资源管理器：" + ex.Message;
            }
        }

        /// <summary>用默认程序打开文件。</summary>
        public void OpenFile(SpaceNode node)
        {
            if (node == null || node.IsDirectory || node.IsSmallFiles)
                return;
            try
            {
                Process.Start(new ProcessStartInfo(node.FullPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                NoticeText = "无法打开这个文件：" + ex.Message;
            }
        }

        public void CopyPath(SpaceNode node)
        {
            if (node != null)
                CopyText(node.FullPath, "已复制路径：" + node.FullPath);
        }

        private void CopyText(string text, string done)
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Clipboard.SetText(text ?? "");
                    _lastAction = done;
                    OnPropertyChanged(nameof(SelectedDetail));
                    return;
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    Thread.Sleep(50); // 剪贴板被别的程序占用，稍后再试
                }
            }
            NoticeText = "剪贴板被其他程序占用，没能复制。";
        }

        public void SetTag(SpaceNode node, int tag)
        {
            if (node == null || node.IsSmallFiles)
                return;
            node.Tag = Math.Max(0, Math.Min(4, tag));
            if (_filterText.IndexOf("tag:", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ApplyFilter();
            }
            else
            {
                foreach (var item in _items.Values)
                    item.RefreshLook();
            }
            Revision++;
        }

        /// <summary>重新扫描一个文件夹（文件则扫描它所在的文件夹）。</summary>
        public async Task RefreshAsync(SpaceNode node)
        {
            if (node == null || IsScanning || IsBusy)
                return;
            var dir = node.IsDirectory && !node.IsLink ? node : node.Parent;
            if (dir == null || dir == _root)
            {
                await ScanAsync();
                return;
            }
            IsBusy = true;
            NoticeText = null;
            var path = dir.FullPath;
            try
            {
                var options = ScanOptions();
                var result = await Task.Run(() => SpaceScanner.Scan(path, null, CancellationToken.None, options));
                SpaceTree.Replace(dir, result.Root);
                Write("已刷新：" + path);
                foreach (var line in result.Log)
                    Write(line);
                AfterTreeChanged();
                _lastAction = "已刷新“" + dir.Name + "”。";
                OnPropertyChanged(nameof(SelectedDetail));
            }
            catch (Exception ex)
            {
                NoticeText = "刷新失败：" + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public Task RefreshCurrentAsync() => RefreshAsync(Folder);

        /// <summary>树变了以后：路径还在的视图保持位置，重新计算大小并刷新显示。</summary>
        private void AfterTreeChanged()
        {
            string Path(SpaceNode n) => n?.FullPath;
            var folderPath = Path(Folder);
            _sizes = new SpaceSizes(_sizes.Filter);
            SizeFunc = _sizes.Of;
            OnPropertyChanged(nameof(SizeFunc));
            foreach (var view in Views)
            {
                if (view.Folder != null && !view.Folder.IsUnder(_root))
                    view.Folder = SpaceTree.Find(_root, Path(view.Folder)) ?? _root;
            }
            var folder = Folder != null && Folder.IsUnder(_root) ? Folder : SpaceTree.Find(_root, folderPath) ?? _root;
            _folder = null;
            _selected = null;
            OnPropertyChanged(nameof(Selected));
            OnPropertyChanged(nameof(SelectedTitle));
            OnPropertyChanged(nameof(HasSelection));
            Folder = folder;
            Revision++;
            UpdateStatus();
            RaiseDeleteState();
        }

        // ---- 删除 ----

        /// <summary>不能删除的原因；可以删除为 null。</summary>
        public string BlockReasonFor(SpaceNode node)
        {
            if (node == null)
                return "没有选中项目。";
            if (node.IsSmallFiles)
                return "这是多个小文件的合计，请在资源管理器里打开后删除具体文件。";
            if (node.Parent == null)
                return "不能删除正在分析的整个位置。";
            return ExtraBlockReason?.Invoke(node) ?? SpaceProtection.BlockReason(node.FullPath);
        }

        /// <summary>其他功能（搬家）补充的不能删除原因。</summary>
        public Func<SpaceNode, string> ExtraBlockReason { get; set; }

        public string DeleteBlockReason => Selected == null ? null : BlockReasonFor(Selected);

        public bool CanDelete => Selected != null && !IsScanning && !IsBusy && !IsDeleting && DeleteBlockReason == null;

        public bool CanDeleteNode(SpaceNode node) => node != null && !IsScanning && !IsBusy && !IsDeleting && BlockReasonFor(node) == null;

        /// <summary>打开删除确认面板。recycle 决定默认按钮（回收站 / 永久删除）。</summary>
        public void RequestDelete(SpaceNode node, bool recycle)
        {
            if (!CanDeleteNode(node))
                return;
            ConfirmPrefersRecycle = recycle;
            ConfirmTarget = node;
        }

        /// <summary>确认面板出现时，焦点放在哪个按钮上。</summary>
        public bool ConfirmPrefersRecycle { get; private set; } = true;

        public bool IsDeleting
        {
            get => _isDeleting;
            private set
            {
                if (!SetProperty(ref _isDeleting, value))
                    return;
                OnPropertyChanged(nameof(ConfirmButtonsEnabled));
                RaiseDeleteState();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool ConfirmButtonsEnabled => !IsDeleting;

        /// <summary>正在确认删除的项目（显示确认面板）。</summary>
        public SpaceNode ConfirmTarget
        {
            get => _confirmTarget;
            private set
            {
                if (!SetProperty(ref _confirmTarget, value))
                    return;
                OnPropertyChanged(nameof(IsConfirming));
                OnPropertyChanged(nameof(ConfirmTitle));
                OnPropertyChanged(nameof(ConfirmPath));
                OnPropertyChanged(nameof(ConfirmSize));
                OnPropertyChanged(nameof(ConfirmHint));
                OnPropertyChanged(nameof(HasConfirmHint));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsConfirming => ConfirmTarget != null;
        public string ConfirmTitle => ConfirmTarget == null ? null : (ConfirmTarget.IsDirectory ? "删除文件夹“" : "删除文件“") + ConfirmTarget.Name + "”？";
        public string ConfirmPath => ConfirmTarget?.FullPath;

        public string ConfirmSize => ConfirmTarget == null ? null
            : ConfirmTarget.IsDirectory
                ? ScanResult.FormatBytes(ConfirmTarget.Size) + "，" + ConfirmTarget.FileCount.ToString("N0") + " 个文件"
                : ScanResult.FormatBytes(ConfirmTarget.Size);

        public string ConfirmHint => ConfirmTarget == null ? null : SpaceHints.For(ConfirmTarget.FullPath)?.Text;
        public bool HasConfirmHint => !string.IsNullOrEmpty(ConfirmHint);

        private void RaiseDeleteState()
        {
            OnPropertyChanged(nameof(SelectedDetail));
            OnPropertyChanged(nameof(SelectedDetailIsWarning));
            OnPropertyChanged(nameof(CanDelete));
        }

        private async Task DeleteAsync(bool toRecycleBin)
        {
            var node = ConfirmTarget;
            if (node == null || IsDeleting)
                return;
            IsDeleting = true;
            NoticeText = null;
            var name = node.Name;
            var size = node.Size;
            var path = node.FullPath;
            try
            {
                var result = await SpaceDeleter.DeleteAsync(path, toRecycleBin);
                ConfirmTarget = null;

                if (result.Aborted)
                {
                    NoticeText = "已取消删除。";
                    return;
                }

                // 更新树：删干净了就去掉；还剩一部分就重新扫描这一处
                SpaceNode remaining = null;
                if (!result.Completed)
                {
                    var options = ScanOptions();
                    remaining = node.IsDirectory
                        ? (await Task.Run(() => SpaceScanner.Scan(path, null, CancellationToken.None, options))).Root
                        : node;
                }
                if (remaining != node)
                    SpaceTree.Replace(node, remaining);
                var freed = size - (remaining?.Size ?? 0);
                Write((toRecycleBin ? "移到回收站：" : "永久删除：") + path + (result.Completed ? "" : "（部分未删除）"));
                AfterTreeChanged();

                if (result.Completed)
                {
                    _lastAction = toRecycleBin
                        ? "已把“" + name + "”移到回收站（" + ScanResult.FormatBytes(freed) + "）。清空回收站后才会腾出空间。"
                        : "已永久删除“" + name + "”，腾出 " + ScanResult.FormatBytes(freed) + "。";
                }
                else
                {
                    _lastAction = "删除了 " + ScanResult.FormatBytes(Math.Max(0, freed)) + "。";
                    NoticeText = "“" + name + "”有 " + Math.Max(1, result.Failed) + " 处没能删除，通常是文件正在被使用。关掉相关软件后可以再删一次。"
                                 + (result.FirstError == null ? "" : "（" + result.FirstError + "）");
                }
                RaiseDeleteState();
                DiskChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                ConfirmTarget = null;
                NoticeText = "删除没有完成：" + ex.Message;
            }
            finally
            {
                IsDeleting = false;
            }
        }

        // ---- 多视图 ----

        public bool ShowViews => Views.Count > 1;

        /// <summary>新建一个视图：从当前位置开始，各自记住位置、筛选和层级。</summary>
        public void NewView()
        {
            if (_root == null)
                return;
            var view = new SpaceViewTab { Folder = Folder ?? _root, FilterText = _filterText, Depth = _depth, Title = (Folder ?? _root).Name };
            Views.Add(view);
            ActivateView(view);
            OnPropertyChanged(nameof(ShowViews));
        }

        private void ActivateView(SpaceViewTab view)
        {
            if (view == null || view == _activeView)
                return;
            foreach (var v in Views)
                v.IsActive = v == view;
            _activeView = view;
            _filterText = view.FilterText ?? "";
            OnPropertyChanged(nameof(FilterText));
            _depth = view.Depth;
            OnPropertyChanged(nameof(Depth));
            _sizes = new SpaceSizes(SpaceFilter.Parse(_filterText));
            SizeFunc = _sizes.Of;
            OnPropertyChanged(nameof(SizeFunc));
            OnPropertyChanged(nameof(FilterError));
            OnPropertyChanged(nameof(HasFilterError));
            OnPropertyChanged(nameof(IsFiltered));
            _folder = null;
            Folder = view.Folder ?? _root;
            Selected = null;
        }

        private void CloseView(SpaceViewTab view)
        {
            if (view == null || Views.Count <= 1)
                return;
            var index = Views.IndexOf(view);
            Views.Remove(view);
            if (view == _activeView)
            {
                _activeView = null;
                ActivateView(Views[Math.Max(0, Math.Min(index, Views.Count - 1))]);
            }
            OnPropertyChanged(nameof(ShowViews));
        }

        private void ResetViews()
        {
            Views.Clear();
            _activeView = new SpaceViewTab { Folder = _root, FilterText = _filterText, Depth = _depth, Title = _root?.Name, IsActive = true };
            Views.Add(_activeView);
            OnPropertyChanged(nameof(ShowViews));
        }

        // ---- 扫描日志 ----

        public bool IsLogOpen
        {
            get => _isLogOpen;
            set
            {
                if (SetProperty(ref _isLogOpen, value))
                    OnPropertyChanged(nameof(LogText));
            }
        }

        public string LogText => _log.Count == 0
            ? "没有读取错误。目录链接会跳过，不展开指向的位置。"
            : string.Join(Environment.NewLine, _log);

        private void Write(string line)
        {
            if (_log.Count < 500)
                _log.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + line);
        }

        // ---- 导出 ----

        public async Task ExportAsync()
        {
            if (Folder == null)
                return;
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出 CSV 报告",
                Filter = "CSV 报告 (*.csv)|*.csv",
                FileName = "空间分析 " + DateTime.Now.ToString("yyyy-MM-dd") + ".csv",
                AddExtension = true,
                OverwritePrompt = true,
            };
            if (dialog.ShowDialog() != true)
                return;
            var path = dialog.FileName;
            var folder = Folder;
            var filter = _sizes.Filter;
            try
            {
                var rows = await Task.Run(() =>
                {
                    // 带 BOM 的 UTF-8：Excel 直接打开不会乱码
                    using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
                        return SpaceReport.WriteCsv(writer, folder, filter);
                });
                _lastAction = "报告已导出（" + rows.ToString("N0") + " 行）：" + path;
                OnPropertyChanged(nameof(SelectedDetail));
            }
            catch (Exception ex)
            {
                NoticeText = "导出失败：" + ex.Message;
            }
        }

        // ---- 监视文件变化 ----

        private void StartWatcher()
        {
            StopWatcher();
            if (_root == null || IsScanning)
                return;
            try
            {
                _watcher = new FileSystemWatcher(_root.FullPath)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024,
                };
                FileSystemEventHandler changed = (_, e) => Queue(e.FullPath);
                _watcher.Changed += changed;
                _watcher.Created += changed;
                _watcher.Deleted += changed;
                _watcher.Renamed += (_, e) =>
                {
                    Queue(e.OldFullPath);
                    Queue(e.FullPath);
                };
                _watcher.Error += (_, __) => Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                    NoticeText = "文件变化太多，监视可能漏掉了一些，请手动“刷新当前目录”或重新分析。"));
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                _watcher = null;
                _watchChanges = false;
                OnPropertyChanged(nameof(WatchChanges));
                NoticeText = "无法监视文件变化：" + ex.Message;
            }
        }

        private void StopWatcher()
        {
            _watcher?.Dispose();
            _watcher = null;
            _watchTimer.Stop();
            lock (_changedDirs)
                _changedDirs.Clear();
        }

        private void Queue(string path)
        {
            var dir = System.IO.Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir))
                return;
            lock (_changedDirs)
                _changedDirs.Add(dir);
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                _watchTimer.Stop();
                _watchTimer.Start();
            }));
        }

        private async Task ApplyWatchedChangesAsync()
        {
            _watchTimer.Stop();
            if (_root == null || IsScanning || IsBusy || IsDeleting)
            {
                if (_root != null)
                    _watchTimer.Start();
                return;
            }
            List<string> dirs;
            lock (_changedDirs)
            {
                dirs = _changedDirs.ToList();
                _changedDirs.Clear();
            }
            // 找到树里还在的最近一级文件夹；只刷新最外层的，避免重复
            var targets = new List<SpaceNode>();
            foreach (var dir in dirs)
            {
                var path = dir;
                SpaceNode node = null;
                while (!string.IsNullOrEmpty(path) && (node = SpaceTree.Find(_root, path)) == null)
                    path = System.IO.Path.GetDirectoryName(path);
                if (node == null || node == _root || !node.IsDirectory || node.IsLink)
                    continue;
                if (!targets.Any(t => node.IsUnder(t)))
                {
                    targets.RemoveAll(t => t.IsUnder(node));
                    targets.Add(node);
                }
            }
            foreach (var target in targets.Take(20))
            {
                if (target.IsUnder(_root))
                    await RefreshAsync(target);
            }
        }

        // ---- 扫描 ----

        private SpaceScanOptions ScanOptions() => new SpaceScanOptions
        {
            AlternateStreams = _alternateStreams,
            Pause = _pause,
        };

        private async Task ScanAsync()
        {
            var location = Location;
            if (location == null || IsScanning)
                return;
            StopWatcher();
            _cts = new CancellationTokenSource();
            _pause = new SpacePauseGate();
            NoticeText = null;
            IsScanning = true;
            ProgressText = "准备中…";
            try
            {
                SetFraction(null);
                var progress = new Progress<SpaceScanProgress>(p =>
                {
                    if (!IsScanning)
                        return;
                    SetFraction(p.Fraction);
                    if (_pause?.IsPaused == true)
                        ProgressText = "已暂停。点“继续”接着扫描。";
                    else
                        ProgressText = p.Fraction != null
                            ? "快速模式：" + p.Current + "\n已读到 " + p.Files.ToString("N0") + " 条记录"
                            : "已找到 " + p.Files.ToString("N0") + " 个文件、" + p.Folders.ToString("N0") + " 个文件夹，共 "
                              + ScanResult.FormatBytes(p.Bytes) + "\n" + (p.Current ?? "");
                });
                var result = await SpaceScanner.ScanAsync(location.Path, progress, _cts.Token, ScanOptions());
                ApplyResult(result);
            }
            catch (OperationCanceledException)
            {
                NoticeText = "已停止分析。";
            }
            catch (Exception ex)
            {
                NoticeText = "分析没有完成：" + ex.Message;
            }
            finally
            {
                IsScanning = false;
                _cts?.Dispose();
                _cts = null;
                _pause?.Dispose();
                _pause = null;
                OnPropertyChanged(nameof(PauseText));
                if (_watchChanges)
                    StartWatcher();
            }
        }

        private void ApplyResult(SpaceScanResult result)
        {
            _lastResult = result;
            _root = result.Root;
            _root.Name = _root.FullPath.TrimEnd('\\');
            _log.Clear();
            Write("扫描 " + _root.FullPath + "：" + result.Method + "，用时 " + result.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
            foreach (var line in result.Log)
                Write(line);
            if (result.Log.Count >= SpaceScanner.MaxLog)
                Write("……日志只保留前 " + SpaceScanner.MaxLog + " 条。");

            OnPropertyChanged(nameof(HasResult));
            OnPropertyChanged(nameof(IsIdle));
            OnPropertyChanged(nameof(ShowResult));
            OnPropertyChanged(nameof(ScanButtonText));
            _showLargest = false;
            OnPropertyChanged(nameof(ShowLargest));
            OnPropertyChanged(nameof(LargestButtonText));
            _sizes = new SpaceSizes(_sizes.Filter);
            SizeFunc = _sizes.Of;
            OnPropertyChanged(nameof(SizeFunc));
            ResetViews();
            _folder = null;
            Folder = _root;
            Selected = null;
            Revision++;
            UpdateStatus();
            CommandManager.InvalidateRequerySuggested();
        }

        private void UpdateStatus()
        {
            if (_root == null || _lastResult == null)
                return;
            StatusText = "扫描完成 · " + _lastResult.Method + " · " + ScanResult.FormatBytes(_root.Size)
                         + " · " + _root.FileCount.ToString("N0") + " 个文件 · " + _root.FolderCount.ToString("N0") + " 个文件夹"
                         + (_lastResult.Skipped > 0 ? " · 跳过 " + _lastResult.Skipped.ToString("N0") + " 项（见扫描日志）" : "")
                         + " · 用时 " + _lastResult.Elapsed.TotalSeconds.ToString("0.0") + " 秒"
                         + (_lastResult.UsedMft ? "。硬链接只算一次。" : "。硬链接（如 WinSxS）可能重复计算。");
        }

        private Task ChooseFolderAsync()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "选择要分析的文件夹",
                ShowNewFolderButton = false,
            })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrEmpty(dialog.SelectedPath))
                    return Task.CompletedTask;
                var existing = Locations.FirstOrDefault(l => string.Equals(l.Path, dialog.SelectedPath, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    existing = new SpaceLocation(dialog.SelectedPath, dialog.SelectedPath);
                    Locations.Add(existing);
                }
                Location = existing;
            }
            return ScanAsync();
        }

        /// <summary>仅供 --capture 截图模式：直接摆出分析结果（示例数据）。</summary>
        internal void ShowPreview(SpaceScanResult result, SpaceNode folder, SpaceNode selected, bool largest, bool scanning, string progress,
            double? fraction = null, bool confirm = false)
        {
            SetFraction(fraction);
            ConfirmTarget = null;
            IsLogOpen = false;
            if (result != null)
                ApplyResult(result);
            if (folder != null && folder != Folder)
            {
                _folder = null;
                Folder = folder;
            }
            ShowLargest = largest;
            Selected = selected;
            IsScanning = scanning;
            ProgressText = progress;
            if (confirm)
                ConfirmTarget = selected;
        }

        /// <summary>仅供截图模式：写一条日志。</summary>
        internal void PreviewLog(string line) => Write(line);
    }
}
