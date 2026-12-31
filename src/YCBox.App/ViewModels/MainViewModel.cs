using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using FluentCleaner.Models;
using YCBox.App.Infrastructure;
using YCBox.Core;

namespace YCBox.App.ViewModels
{
    /// <summary>界面所处的阶段。</summary>
    public enum Phase
    {
        Idle,
        Scanning,
        Results,
        Empty,
        Cleaning,
        Done,
    }

    public sealed class MainViewModel : ObservableObject
    {
        private readonly CleanupEngine _engine = new CleanupEngine();
        private readonly CategoryViewModel _all = new CategoryViewModel("全部", null);
        private string _statusText;
        private string _ruleInfoText;
        private Phase _phase = Phase.Idle;
        private CategoryViewModel _selectedCategory;
        private long _freedBytes;
        private long _driveTotal;
        private long _driveFree;
        private bool _isUpdating;
        private long _freeBeforeClean;
        private string _noticeText;
        private string _scanProgressText;
        private bool _isAdvanced;

        public MainViewModel()
        {
            ItemsView = CollectionViewSource.GetDefaultView(Items);
            ItemsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanupItemViewModel.Category)));
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(CleanupItemViewModel.CategoryRank), ListSortDirection.Ascending));
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(CleanupItemViewModel.Bytes), ListSortDirection.Descending));
            ItemsView.Filter = o => SelectedCategory?.Filter == null || ((CleanupItemViewModel)o).Category == SelectedCategory.Filter;
            _selectedCategory = _all;

            ScanCommand = new AsyncCommand(ScanAsync, () => !IsBusy);
            CleanCommand = new AsyncCommand(CleanAsync, () => !IsBusy && SelectedCount > 0);
            StopCommand = new RelayCommand(_ => Stop(), _ => IsWorking && !IsStopping);
            UpdateRulesCommand = new AsyncCommand(UpdateRulesAsync, () => !IsBusy);
            SelectAllCommand = new AsyncCommand(() => SetVisibleSelection(true), () => !IsBusy && HasItems);
            SelectNoneCommand = new AsyncCommand(() => SetVisibleSelection(false), () => !IsBusy && HasItems);
            ToggleAdvancedCommand = new AsyncCommand(() => { IsAdvanced = !IsAdvanced; return Task.CompletedTask; }, () => !IsBusy);

            StatusText = "扫描不会删除文件。";
            DriveName = SystemDriveRoot().TrimEnd('\\', ':') + " 盘";
            RefreshDrive();
            RefreshRuleInfo();
            Space.DiskChanged += (_, __) => RefreshDrive();

            // 软件拦截页的“卸载”直接跳到软件卸载页；卸载完了让软件拦截页下次重新检查
            CertBlock = new CertBlockViewModel(app =>
            {
                IsUninstallTab = true;
                Uninstall.UninstallFromElsewhere(app);
            });
            Uninstall.AppsChanged += (_, __) => CertBlock.Invalidate();

            // 右键菜单页的“恢复中心”就是流氓软件页的恢复中心
            ContextMenu = new ContextMenuViewModel(async () =>
            {
                IsRogueTab = true;
                await Rogue.OpenRecoveryAsync();
            }, () =>
            {
                // 右键菜单页的“恢复经典右键菜单”：跳到系统优化里的那一项，由系统优化负责备份和还原
                Optimize.FocusItem(YCBox.Core.Optimize.OptimizeCatalog.ClassicMenuId);
                IsOptimizeTab = true;
            });
            RogueRulesViewModel.Shared.IsPageBusy = () => Rogue.IsBusy || ContextMenu.IsBusy;
            Settings = new SettingsViewModel(this);
            QuickStart = new QuickStartViewModel(this);
            Home = new HomeViewModel(this);
            Update.IsCleaning = () => IsCleaning;
        }

        /// <summary>垃圾清理或深度清理正在删文件：这时关窗口要先问一声。</summary>
        internal bool IsCleaning => Phase == Phase.Cleaning || DeepClean.IsCleaning;

        /// <summary>关窗口时调用：停下正在进行的清理。</summary>
        internal void StopCleaning()
        {
            if (Phase == Phase.Cleaning)
                Stop();
            if (DeepClean.IsCleaning)
                DeepClean.Stop();
        }

        /// <summary>扫描、清理用；每次开始换一个新的。</summary>
        private CancellationTokenSource _cts;

        /// <summary>点了“停止”，等当前这个文件或项目做完。</summary>
        public bool IsStopping => IsWorking && _cts != null && _cts.IsCancellationRequested;

        private void Stop()
        {
            _cts?.Cancel();
            OnPropertyChanged(nameof(IsStopping));
            OnPropertyChanged(nameof(WorkingTitle));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private CancellationToken NewToken()
        {
            _cts = new CancellationTokenSource();
            return _cts.Token;
        }

        /// <summary>0 = 垃圾清理，1 = 空间分析，2 = 启动项，3 = 软件卸载，4 = 软件拦截，5 = 流氓软件，6 = 右键菜单，7 = 设置，8 = 首页，9 = 常用工具，10 = 打印修复，11 = 系统优化，12 = 办公应用，13 = 深度清理。</summary>
        private int _tab;

        private const int HomeTab = 8;
        private const int ToolsTab = 9;
        private const int PrinterTab = 10;
        private const int OptimizeTab = 11;
        private const int AppsTab = 12;
        private const int DeepCleanTab = 13;

        /// <summary>深度清理页：所有账户的临时文件、更新缓存。</summary>
        public DeepCleanViewModel DeepClean { get; } = new DeepCleanViewModel();

        /// <summary>办公应用页：PDF 工具等小工具，点开是独立窗口。</summary>
        public Apps.MyAppsViewModel MyApps { get; } = new Apps.MyAppsViewModel();

        /// <summary>系统优化页：改注册表里的常见设置，可以还原。</summary>
        public OptimizeViewModel Optimize { get; } = new OptimizeViewModel();

        /// <summary>打印修复页：共享打印机常见报错。</summary>
        public PrinterFixViewModel Printer { get; } = new PrinterFixViewModel();

        /// <summary>常用工具页：按需下载第三方工具、共享打印修复。</summary>
        public ToolsViewModel Tools { get; } = new ToolsViewModel();

        /// <summary>快速优化：首页点按钮弹出的分步对话框，一步一步带新手做完清理和优化。</summary>
        public QuickStartViewModel QuickStart { get; }

        /// <summary>首页：快速优化入口和电脑配置。</summary>
        public HomeViewModel Home { get; }

        /// <summary>空间分析页。</summary>
        public SpaceViewModel Space { get; } = new SpaceViewModel();

        /// <summary>启动项页。</summary>
        public StartupViewModel Startup { get; } = new StartupViewModel();

        /// <summary>软件卸载页。</summary>
        public UninstallViewModel Uninstall { get; } = new UninstallViewModel();

        /// <summary>软件拦截页（厂商证书加入“不信任的证书”）。</summary>
        public CertBlockViewModel CertBlock { get; }

        /// <summary>流氓软件页（流氓软件克星）。</summary>
        public RogueViewModel Rogue { get; } = new RogueViewModel();

        /// <summary>右键菜单页（流氓软件克星的右键菜单管理）。</summary>
        public ContextMenuViewModel ContextMenu { get; }

        /// <summary>设置页。</summary>
        public SettingsViewModel Settings { get; }

        /// <summary>检测更新（左侧导航底部 + 内容区顶部的提示条）。</summary>
        public UpdateViewModel Update { get; } = new UpdateViewModel();

        private void SetTab(int tab)
        {
            if (_tab == tab)
                return;
            _tab = tab;
            OnPropertyChanged(nameof(IsJunkTab));
            OnPropertyChanged(nameof(IsSpaceTab));
            OnPropertyChanged(nameof(IsStartupTab));
            OnPropertyChanged(nameof(IsUninstallTab));
            OnPropertyChanged(nameof(IsCertBlockTab));
            OnPropertyChanged(nameof(IsRogueTab));
            OnPropertyChanged(nameof(IsContextMenuTab));
            OnPropertyChanged(nameof(IsSettingsTab));
            OnPropertyChanged(nameof(IsHomeTab));
            OnPropertyChanged(nameof(IsToolsTab));
            OnPropertyChanged(nameof(IsPrinterTab));
            OnPropertyChanged(nameof(IsOptimizeTab));
            OnPropertyChanged(nameof(IsAppsTab));
            OnPropertyChanged(nameof(IsDeepCleanTab));
            OnPropertyChanged(nameof(ShowAfterClean));
            OnPropertyChanged(nameof(ShowGain));
            OnPropertyChanged(nameof(BarUsed));
            OnPropertyChanged(nameof(BarReclaim));
            if (tab == HomeTab)
                Home.OnShown();
            if (tab == ToolsTab)
                Tools.OnShown();
            if (tab == PrinterTab)
                Printer.OnShown();
            if (tab == OptimizeTab)
                Optimize.OnShown();
            if (tab == AppsTab)
                MyApps.OnShown();
            if (tab == DeepCleanTab)
                DeepClean.OnShown();
            if (tab == 2)
                Startup.OnShown();
            if (tab == 3)
                Uninstall.OnShown();
            if (tab == 4)
                CertBlock.OnShown();
            if (tab == 6)
                ContextMenu.OnShown();
            if (tab == 7)
                Settings.OnShown();
        }

        /// <summary>页签：RadioButton 取消选中时会写 false，忽略即可。</summary>
        public bool IsJunkTab
        {
            get => _tab == 0;
            set { if (value) SetTab(0); }
        }

        public bool IsSpaceTab
        {
            get => _tab == 1;
            set { if (value) SetTab(1); }
        }

        public bool IsStartupTab
        {
            get => _tab == 2;
            set { if (value) SetTab(2); }
        }

        public bool IsUninstallTab
        {
            get => _tab == 3;
            set { if (value) SetTab(3); }
        }

        public bool IsCertBlockTab
        {
            get => _tab == 4;
            set { if (value) SetTab(4); }
        }

        public bool IsRogueTab
        {
            get => _tab == 5;
            set { if (value) SetTab(5); }
        }

        public bool IsContextMenuTab
        {
            get => _tab == 6;
            set { if (value) SetTab(6); }
        }

        public bool IsSettingsTab
        {
            get => _tab == 7;
            set { if (value) SetTab(7); }
        }

        public bool IsHomeTab
        {
            get => _tab == HomeTab;
            set { if (value) SetTab(HomeTab); }
        }

        public bool IsToolsTab
        {
            get => _tab == ToolsTab;
            set { if (value) SetTab(ToolsTab); }
        }

        public bool IsPrinterTab
        {
            get => _tab == PrinterTab;
            set { if (value) SetTab(PrinterTab); }
        }

        public bool IsOptimizeTab
        {
            get => _tab == OptimizeTab;
            set { if (value) SetTab(OptimizeTab); }
        }

        public bool IsAppsTab
        {
            get => _tab == AppsTab;
            set { if (value) SetTab(AppsTab); }
        }

        public bool IsDeepCleanTab
        {
            get => _tab == DeepCleanTab;
            set { if (value) SetTab(DeepCleanTab); }
        }

        /// <summary>打开某一页（启动页设置、快速优化里的链接用）：0 垃圾清理 … 6 右键菜单，7 首页，8 常用工具，9 打印修复，10 系统优化，11 办公应用，12 深度清理。</summary>
        internal void OpenPage(int page)
        {
            if (page == Core.AppSettings.HomePage)
                SetTab(HomeTab);
            else if (page == Core.AppSettings.ToolsPage)
                SetTab(ToolsTab);
            else if (page == Core.AppSettings.PrinterPage)
                SetTab(PrinterTab);
            else if (page == Core.AppSettings.OptimizePage)
                SetTab(OptimizeTab);
            else if (page == Core.AppSettings.AppsPage)
                SetTab(AppsTab);
            else if (page == Core.AppSettings.DeepCleanPage)
                SetTab(DeepCleanTab);
            else if (page >= 0 && page < Core.AppSettings.PageCount)
                SetTab(page);
        }

        public ObservableCollection<CleanupItemViewModel> Items { get; } = new ObservableCollection<CleanupItemViewModel>();
        public ObservableCollection<CategoryViewModel> Categories { get; } = new ObservableCollection<CategoryViewModel>();
        /// <summary>简洁视图：已勾选项目按分类汇总。</summary>
        public ObservableCollection<CategoryViewModel> Summary { get; } = new ObservableCollection<CategoryViewModel>();
        public ICollectionView ItemsView { get; }
        public AsyncCommand ScanCommand { get; }
        public AsyncCommand CleanCommand { get; }
        /// <summary>停止正在进行的扫描或清理。</summary>
        public RelayCommand StopCommand { get; }
        public AsyncCommand UpdateRulesCommand { get; }
        public AsyncCommand SelectAllCommand { get; }
        public AsyncCommand SelectNoneCommand { get; }
        public AsyncCommand ToggleAdvancedCommand { get; }

        /// <summary>高级视图：分类栏 + 全部项目逐项勾选。默认是简洁视图：只看要清理的汇总。</summary>
        public bool IsAdvanced
        {
            get => _isAdvanced;
            set
            {
                if (!SetProperty(ref _isAdvanced, value))
                    return;
                RaiseViewChanged();
            }
        }

        public string AdvancedButtonText => IsAdvanced ? "返回简洁视图" : "高级：查看全部项目";

        /// <summary>扫描时两路进度（软件规则 / Windows 磁盘清理），两行。</summary>
        public string ScanProgressText
        {
            get => _scanProgressText;
            private set => SetProperty(ref _scanProgressText, value);
        }

        public int UnselectedCount => Items.Count(i => !i.IsSelected);
        public string UnselectedSizeText => ScanResult.FormatBytes(Items.Where(i => !i.IsSelected).Sum(i => i.Bytes));
        public bool HasUnselected => Items.Any(i => !i.IsSelected);

        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        public string RuleInfoText
        {
            get => _ruleInfoText;
            private set => SetProperty(ref _ruleInfoText, value);
        }

        /// <summary>需要用户看到的问题（扫描失败、规则库更新失败），显示在清单区顶部。</summary>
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

        public string UpdateButtonText => _isUpdating ? "正在更新…" : "更新规则库";

        // ---- 阶段 ----

        public Phase Phase
        {
            get => _phase;
            private set
            {
                if (!SetProperty(ref _phase, value))
                    return;
                OnPropertyChanged(nameof(IsBusy));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
                OnPropertyChanged(nameof(IsIdle));
                OnPropertyChanged(nameof(IsWorking));
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(IsDone));
                RaiseViewChanged();
                OnPropertyChanged(nameof(ScanButtonText));
                OnPropertyChanged(nameof(ShowGain));
                OnPropertyChanged(nameof(ShowAfterClean));
                OnPropertyChanged(nameof(WorkingTitle));
            }
        }

        public bool IsBusy => Phase == Phase.Scanning || Phase == Phase.Cleaning || _isUpdating;
        public bool IsIdle => Phase == Phase.Idle;
        /// <summary>扫描、清理时用整块进度视图替换清单；更新规则库只在状态栏提示，不切换视图。</summary>
        public bool IsWorking => Phase == Phase.Scanning || Phase == Phase.Cleaning;
        public bool IsEmpty => Phase == Phase.Empty;
        public bool IsDone => Phase == Phase.Done;
        public bool HasItems => Items.Count > 0;
        public bool ShowList => IsAdvanced && (Phase == Phase.Results || Phase == Phase.Done) && HasItems;
        public bool ShowSummary => !IsAdvanced && Phase == Phase.Results && HasItems;
        public bool ShowAllClean => Phase == Phase.Done && (!IsAdvanced || !HasItems);
        public bool ShowRail => IsAdvanced && HasItems && !IsWorking;
        public string ScanButtonText => Phase == Phase.Idle ? "开始扫描" : "重新扫描";
        public string WorkingTitle => IsStopping ? "正在停止…" : Phase == Phase.Cleaning ? "正在清理" : "正在扫描";

        // ---- 系统盘“账户” ----

        public string DriveName { get; }
        public string FreeText => ScanResult.FormatBytes(_driveFree);
        public string TotalText => ScanResult.FormatBytes(_driveTotal);
        public string UsedText => ScanResult.FormatBytes(Math.Max(0, _driveTotal - _driveFree));
        public string AfterCleanText => ScanResult.FormatBytes(_driveFree + SelectedBytes);
        public bool ShowAfterClean => SelectedBytes > 0 && !IsDone && IsJunkTab;

        /// <summary>容量条三段：已用（不含本次可释放）、本次可释放、可用。</summary>
        // 空间分析页不显示“本次可释放”，容量条只分已用 / 可用
        private long ReclaimBytes => IsJunkTab ? SelectedBytes : 0;
        public double BarUsed => _driveTotal <= 0 ? 1 : Math.Max(0, _driveTotal - _driveFree - ReclaimBytes) / (double)_driveTotal;
        public double BarReclaim => _driveTotal <= 0 ? 0 : Math.Min(ReclaimBytes, Math.Max(0, _driveTotal - _driveFree)) / (double)_driveTotal;
        public double BarFree => _driveTotal <= 0 ? 0 : _driveFree / (double)_driveTotal;

        public string FreedText => ScanResult.FormatBytes(_freedBytes);
        public string FreeBeforeText => ScanResult.FormatBytes(_freeBeforeClean);
        /// <summary>清理完成后，账户头显示“清理前 → 现在”。</summary>
        public bool ShowGain => IsDone && IsJunkTab;
        public string StampDate => DateTime.Now.ToString("yyyy.MM.dd");

        // ---- 选择 ----

        public CategoryViewModel SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                // 列表清空时控件会把选中项设成 null，这时保持原来的选中项
                if (value == null)
                    return;
                if (SetProperty(ref _selectedCategory, value))
                    ItemsView.Refresh();
                MarkSelectedCategory();
            }
        }

        private void MarkSelectedCategory()
        {
            foreach (var c in Categories)
                c.IsSelected = ReferenceEquals(c, _selectedCategory);
        }

        public int SelectedCount => Items.Count(i => i.IsSelected);
        public long SelectedBytes => Items.Where(i => i.IsSelected).Sum(i => i.Bytes);
        public string SelectedSizeText => ScanResult.FormatBytes(SelectedBytes);

        // ----

        private static string SystemDriveRoot()
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            return string.IsNullOrEmpty(root) ? "C:\\" : root;
        }

        internal void RefreshDrive()
        {
            try
            {
                var drive = new DriveInfo(SystemDriveRoot());
                _driveTotal = drive.TotalSize;
                _driveFree = drive.AvailableFreeSpace;
            }
            catch (Exception)
            {
                _driveTotal = 0;
                _driveFree = 0;
            }
            RaiseBalanceChanged();
        }

        private void RaiseBalanceChanged()
        {
            OnPropertyChanged(nameof(FreeText));
            OnPropertyChanged(nameof(TotalText));
            OnPropertyChanged(nameof(UsedText));
            OnPropertyChanged(nameof(AfterCleanText));
            OnPropertyChanged(nameof(ShowAfterClean));
            OnPropertyChanged(nameof(BarUsed));
            OnPropertyChanged(nameof(BarReclaim));
            OnPropertyChanged(nameof(BarFree));
        }

        private void RefreshRuleInfo()
        {
            var path = RuleFiles.ResolveWinapp2();
            var source = path.StartsWith(RuleFiles.UserDir, StringComparison.OrdinalIgnoreCase) ? "已更新" : "内置";
            RuleInfoText = "规则库 Winapp2 " + RuleFiles.ReadVersion(path) + "（" + source + "）";
        }

        private void OnItemChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(CleanupItemViewModel.IsSelected))
                RaiseSelectionChanged();
        }

        private void RaiseSelectionChanged()
        {
            if (Phase == Phase.Done)
                Phase = Phase.Results; // 用户开始新的勾选，印章退场
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(SelectedBytes));
            OnPropertyChanged(nameof(SelectedSizeText));
            RaiseBalanceChanged();
            RebuildSummary();
            // “一键清理”能否点击取决于勾选数量，勾选变化后立即刷新按钮状态
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private void RebuildCategories()
        {
            var previous = SelectedCategory?.Filter;
            var groups = Items.GroupBy(i => i.Category)
                .Select(g => new { Name = g.Key, Bytes = g.Sum(i => i.Bytes), Count = g.Count() })
                .OrderByDescending(g => g.Bytes)
                .ToList();
            var max = groups.Count == 0 ? 0 : groups.Max(g => g.Bytes);

            Categories.Clear();
            var rank = groups.Select((g, i) => new { g.Name, i }).ToDictionary(x => x.Name, x => x.i);
            foreach (var item in Items)
                item.CategoryRank = rank[item.Category];

            _all.Bytes = Items.Sum(i => i.Bytes);
            _all.Count = Items.Count;
            _all.Ratio = Items.Count == 0 ? 0 : 1;
            Categories.Add(_all);
            foreach (var g in groups)
            {
                Categories.Add(new CategoryViewModel(g.Name, g.Name)
                {
                    Bytes = g.Bytes,
                    Count = g.Count,
                    Ratio = max <= 0 ? 0 : (double)g.Bytes / max,
                });
            }

            _selectedCategory = Categories.FirstOrDefault(c => c.Filter == previous) ?? _all;
            OnPropertyChanged(nameof(SelectedCategory));
            MarkSelectedCategory();
            ItemsView.Refresh();
            OnPropertyChanged(nameof(HasItems));
            RaiseViewChanged();
        }

        private void RaiseViewChanged()
        {
            OnPropertyChanged(nameof(ShowList));
            OnPropertyChanged(nameof(ShowSummary));
            OnPropertyChanged(nameof(ShowAllClean));
            OnPropertyChanged(nameof(ShowRail));
            OnPropertyChanged(nameof(AdvancedButtonText));
        }

        /// <summary>简洁视图的汇总：已勾选项目按分类合计，最多列 6 类，其余合并为“其他”。</summary>
        private void RebuildSummary()
        {
            var groups = Items.Where(i => i.IsSelected)
                .GroupBy(i => i.Category)
                .Select(g => new { Name = g.Key, Bytes = g.Sum(i => i.Bytes), Count = g.Count() })
                .OrderByDescending(g => g.Bytes)
                .ToList();
            var lines = groups.Take(6).Select(g => new { g.Name, g.Bytes, g.Count }).ToList();
            if (groups.Count > 6)
            {
                var rest = groups.Skip(6).ToList();
                lines.Add(new { Name = "其他 " + rest.Count + " 类", Bytes = rest.Sum(g => g.Bytes), Count = rest.Sum(g => g.Count) });
            }
            var max = lines.Count == 0 ? 0 : lines.Max(l => l.Bytes);

            Summary.Clear();
            foreach (var l in lines)
                Summary.Add(new CategoryViewModel(l.Name, null) { Bytes = l.Bytes, Count = l.Count, Ratio = max <= 0 ? 0 : (double)l.Bytes / max });
            OnPropertyChanged(nameof(UnselectedCount));
            OnPropertyChanged(nameof(UnselectedSizeText));
            OnPropertyChanged(nameof(HasUnselected));
        }

        private Task SetVisibleSelection(bool selected)
        {
            foreach (var item in ItemsView.Cast<CleanupItemViewModel>())
            {
                // “全选”不碰带风险提示的项目，这些必须逐个确认
                if (selected && item.HasWarning)
                    continue;
                item.IsSelected = selected;
            }
            return Task.CompletedTask;
        }

        /// <summary>快速开始用：扫描（勾选和垃圾清理页一样，只勾安全的项目），等扫描结束再返回。</summary>
        internal Task ScanForQuickStartAsync() => IsBusy ? Task.CompletedTask : ScanAsync();

        /// <summary>快速开始用：清理勾选的项目（同样先弹出确认），等清理结束再返回。</summary>
        internal Task CleanForQuickStartAsync() => IsBusy || SelectedCount == 0 ? Task.CompletedTask : CleanAsync();

        private async Task ScanAsync()
        {
            var token = NewToken();
            Phase = Phase.Scanning;
            NoticeText = null;
            try
            {
                foreach (var old in Items)
                    old.PropertyChanged -= OnItemChanged;
                Items.Clear();
                RebuildCategories();
                RaiseSelectionChanged();

                StatusText = "正在扫描…";
                ScanProgressText = "软件规则：准备中\nWindows 磁盘清理：准备中\n软件残留：准备中";
                var progress = new Progress<string>(text => ScanProgressText = text);
                var results = await _engine.ScanAsync(progress, token);

                foreach (var result in results)
                {
                    var vm = new CleanupItemViewModel(result);
                    vm.PropertyChanged += OnItemChanged;
                    Items.Add(vm);
                }

                RefreshDrive();
                RebuildCategories();
                Phase = Items.Count == 0 ? Phase.Empty : Phase.Results;
                RaiseSelectionChanged();

                StatusText = Items.Count == 0
                    ? "没有发现可以清理的项目。"
                    : string.Format("发现 {0} 项，共 {1}。安全项目已勾选。",
                        Items.Count, ScanResult.FormatBytes(Items.Sum(i => i.Bytes)));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Phase = Phase.Idle;
                StatusText = "已停止扫描。";
            }
            catch (Exception ex)
            {
                Phase = Items.Count == 0 ? Phase.Idle : Phase.Results;
                StatusText = "扫描没有完成。";
                NoticeText = "扫描没有完成：" + ex.Message + "。请重试。";
            }
        }

        private async Task CleanAsync()
        {
            var selected = Items.Where(i => i.IsSelected).ToList();
            var warned = selected.Where(i => i.HasWarning).Select(i => i.FullName + "：" + i.Warning).ToList();

            var recycle = selected.Any(i => i.Item.IsLeftover);
            if (!await Dialog.ConfirmAsync("清理 " + SelectedSizeText, "清理选中的 " + selected.Count + " 项，删除后无法恢复。"
                    + (recycle ? "软件残留会移到回收站，删错了可以还原。" : ""), "清理",
                    kind: warned.Count > 0 ? DialogKind.Warning : DialogKind.Question,
                    detail: warned.Count == 0 ? null : "这些项目有风险提示：\n· " + string.Join("\n· ", warned)))
                return;

            _freeBeforeClean = _driveFree;
            OnPropertyChanged(nameof(FreeBeforeText));
            NoticeText = null;
            var token = NewToken();
            Phase = Phase.Cleaning;
            try
            {
                var progress = new Progress<string>(text => { StatusText = text; ScanProgressText = text; });
                var summary = await _engine.CleanAsync(selected.Select(i => i.Item), progress, token);

                foreach (var item in selected)
                {
                    item.PropertyChanged -= OnItemChanged;
                    Items.Remove(item);
                    if (summary.Finished.Contains(item.Item))
                        continue;
                    // 停止时还没处理完的留在清单里，大小按剩下的文件重新显示
                    var rest = new CleanupItemViewModel(item.Item) { IsSelected = true };
                    rest.PropertyChanged += OnItemChanged;
                    Items.Add(rest);
                }

                _freedBytes = summary.FreedBytes;
                LifetimeStats.Add(summary.FreedBytes);
                OnPropertyChanged(nameof(FreedText));
                RefreshDrive();
                RebuildCategories();
                if (summary.Cancelled)
                {
                    Phase = Phase.Results;
                    RaiseSelectionChanged();
                    StatusText = "已停止清理，释放了 " + FreedText + "。没清理的项目还在清单里。";
                    return;
                }
                Phase = Phase.Done;
                OnPropertyChanged(nameof(ShowList));
                OnPropertyChanged(nameof(SelectedCount));
                OnPropertyChanged(nameof(SelectedBytes));
                OnPropertyChanged(nameof(SelectedSizeText));
                RaiseBalanceChanged();

                StatusText = "已释放 " + FreedText + "。" + (summary.RecycledBytes > 0 ? "另有 " + ScanResult.FormatBytes(summary.RecycledBytes) + " 软件残留移到了回收站，清空回收站后腾出。" : "")
                    + "正在使用的文件已跳过。";
                if (summary.Errors.Count > 0)
                    _ = Dialog.AlertAsync("部分项目已跳过", "有 " + summary.Errors.Count + " 项正在使用，已跳过。",
                        detail: string.Join("\n", summary.Errors.Take(10)));
            }
            catch (Exception ex)
            {
                Phase = Phase.Results;
                StatusText = "清理中断。";
                NoticeText = "清理中断：" + ex.Message + "。";
            }
        }

/// <summary>仅供 --capture 截图模式使用：直接摆出某个界面状态（示例数据，不扫描、不删除）。</summary>
        internal void ShowPreview(bool advanced, Phase phase, System.Collections.Generic.IEnumerable<CleanupItem> items, long driveTotal, long driveFree,
            long freeBefore, long freed, string status, string notice, bool updating)
        {
            IsAdvanced = advanced;
            foreach (var old in Items)
                old.PropertyChanged -= OnItemChanged;
            Items.Clear();
            foreach (var item in items)
            {
                var vm = new CleanupItemViewModel(item);
                vm.PropertyChanged += OnItemChanged;
                Items.Add(vm);
            }
            _driveTotal = driveTotal;
            _driveFree = driveFree;
            _freeBeforeClean = freeBefore;
            _freedBytes = freed;
            RebuildCategories();
            Phase = Phase.Results;
            RaiseSelectionChanged();
            Phase = phase;
            OnPropertyChanged(nameof(FreedText));
            OnPropertyChanged(nameof(FreeBeforeText));
            OnPropertyChanged(nameof(ShowList));
            OnPropertyChanged(nameof(ShowAllClean));
            RaiseBalanceChanged();
            StatusText = status;
            NoticeText = notice;
            ScanProgressText = "软件规则 812/1630：Chrome 缓存\nWindows 磁盘清理 9/24：传递优化文件\n软件残留：正在找已卸载软件的残留…";
            SetUpdating(updating);
        }

                private void SetUpdating(bool value)
        {
            _isUpdating = value;
            OnPropertyChanged(nameof(IsBusy));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            OnPropertyChanged(nameof(UpdateButtonText));
        }

        /// <summary>更新规则库，返回是否成功。</summary>
        internal async Task<bool> UpdateRulesAsync()
        {
            SetUpdating(true);
            NoticeText = null;
            try
            {
                StatusText = "正在从 GitHub 下载最新规则库…";
                var result = await RuleUpdater.UpdateWinapp2Async();
                RefreshRuleInfo();
                StatusText = "规则库已更新到 " + result.Version + "，共 " + result.EntryCount.ToString("N0") + " 条规则。重新扫描后生效。";
                return true;
            }
            catch (Exception ex)
            {
                StatusText = "规则库没有更新。";
                NoticeText = "规则库没有更新，继续使用当前版本（" + ex.Message + "）。请检查网络后再试。";
                return false;
            }
            finally
            {
                SetUpdating(false);
            }
        }
    }
}
