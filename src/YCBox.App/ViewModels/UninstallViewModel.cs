using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using FluentCleaner.Models;
using YCBox.App.Infrastructure;
using YCBox.Core.CertBlock;
using YCBox.Core.Uninstall;

namespace YCBox.App.ViewModels
{
    /// <summary>软件列表的一行。</summary>
    public sealed class InstalledAppViewModel : ObservableObject
    {
        private readonly UninstallViewModel _owner;
        private bool _isChecked;

        public InstalledAppViewModel(UninstallViewModel owner, InstalledApp app, ImageSource icon)
        {
            _owner = owner;
            App = app;
            _icon = icon;
            UninstallCommand = new RelayCommand(_ => owner.Uninstall(this), _ => !owner.IsBusy);
            RevealCommand = new RelayCommand(_ => owner.Reveal(this), _ => app.InstallLocation != null);
            CopyNameCommand = new RelayCommand(_ => owner.CopyName(this));
        }

        public InstalledApp App { get; }
        private ImageSource _icon;
        private VendorMatch _vendor;

        /// <summary>勾选了要批量卸载。</summary>
        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (SetProperty(ref _isChecked, value))
                    _owner.OnCheckChanged();
            }
        }

        /// <summary>属于软件拦截名单里的厂商（按数字签名认出），否则为 null。</summary>
        public VendorMatch Vendor
        {
            get => _vendor;
            set
            {
                if (SetProperty(ref _vendor, value))
                {
                    OnPropertyChanged(nameof(HasVendor));
                    OnPropertyChanged(nameof(VendorTag));
                    OnPropertyChanged(nameof(ToolTipText));
                }
            }
        }

        public bool HasVendor => _vendor != null;
        public string VendorTag => _vendor == null ? null : "拦截名单 · " + _vendor.Vendor.Name;

        /// <summary>建议保留（卸载了会影响别的功能）。</summary>
        public bool HasKeepReason => App.KeepReason != null;

        /// <summary>先显示通用图标，真正的图标在后台取到后替换。</summary>
        public ImageSource Icon
        {
            get => _icon;
            set => SetProperty(ref _icon, value);
        }

        public string Name => App.Name;

        /// <summary>第二行：普通软件是“厂商 · 版本 · 只给当前用户”，商店应用是“一句话说明 · 版本”。</summary>
        public string Detail => string.Join(" · ", new[]
        {
            App.IsStoreApp ? App.Description?.TrimEnd('。') ?? App.Publisher : App.Publisher,
            App.Version == null ? null : "版本 " + App.Version,
            App.CurrentUserOnly ? "仅当前用户" : null,
            App.Is32BitOn64 ? "32 位" : null,
        }.Where(s => !string.IsNullOrEmpty(s)));

        public string SizeText => App.SizeBytes > 0 ? ScanResult.FormatBytes(App.SizeBytes) : "";
        public string DateText => App.InstallDate?.ToString("yyyy.MM.dd") ?? "";

        /// <summary>卸载程序已经不在了：只能清理残留。</summary>
        public bool IsBroken => App.UninstallerMissing;

        public string ActionText => IsBroken ? "清理残留" : "卸载";

        public string ToolTipText => App.IsStoreApp
            ? App.Name
              + (App.Description == null ? "" : "\n" + App.Description)
              + (App.Publisher == null ? "" : "\n发布者：" + App.Publisher)
              + "\n包名：" + App.PackageFullName
              + (App.InstallLocation == null ? "" : "\n安装位置：" + App.InstallLocation)
              + (App.KeepReason == null ? "" : "\n建议保留：" + App.KeepReason)
            : App.Name
              + (App.InstallLocation == null ? "" : "\n安装位置：" + App.InstallLocation)
              + "\n卸载命令：" + (App.IsMsi ? "Windows Installer（msiexec）" : App.UninstallString)
              + "\n注册表：" + App.RegistryPath
              + (_vendor == null ? "" : "\n数字签名：" + _vendor.Signer + "（软件拦截名单里的“" + _vendor.Vendor.Name + "”）");

        public ICommand UninstallCommand { get; }
        public ICommand RevealCommand { get; }
        public ICommand CopyNameCommand { get; }
    }

    /// <summary>左侧分类栏的一项。</summary>
    public sealed class AppCategoryViewModel : ObservableObject
    {
        private int _count;
        private bool _isLoading;

        public AppCategoryViewModel(AppCategory id, string name, bool isGroup, string hint)
        {
            Id = id;
            Name = name;
            IsGroup = isGroup;
            Hint = hint;
        }

        public AppCategory Id { get; }
        public string Name { get; }

        /// <summary>大类（加粗、不缩进）；否则是“已安装的软件”下面的小类。</summary>
        public bool IsGroup { get; }

        /// <summary>选中这一类时数量下面的说明。</summary>
        public string Hint { get; }

        public int Count
        {
            get => _count;
            set
            {
                if (SetProperty(ref _count, value))
                    OnPropertyChanged(nameof(CountText));
            }
        }

        public bool IsLoading
        {
            get => _isLoading;
            set
            {
                if (SetProperty(ref _isLoading, value))
                    OnPropertyChanged(nameof(CountText));
            }
        }

        public string CountText => _isLoading ? "…" : _count.ToString();
    }

    /// <summary>残留清单的一行。</summary>
    public sealed class LeftoverViewModel : ObservableObject
    {
        private readonly UninstallViewModel _owner;
        private readonly bool _groupByApp;
        private bool _isSelected;

        public LeftoverViewModel(UninstallViewModel owner, Leftover item, bool groupByApp)
        {
            _owner = owner;
            _groupByApp = groupByApp;
            Item = item;
            _isSelected = item.Likely;
            RevealCommand = new RelayCommand(_ => owner.RevealLeftover(this), _ => item.Kind != LeftoverKind.RegistryKey);
            CopyCommand = new RelayCommand(_ => owner.CopyPath(this));
        }

        public Leftover Item { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (SetProperty(ref _isSelected, value))
                    _owner.OnLeftoverSelectionChanged();
            }
        }

        public string Path => Item.Path;
        public string Reason => Item.Reason;
        public bool Likely => Item.Likely;
        public string SizeText => Item.Kind == LeftoverKind.Folder ? ScanResult.FormatBytes(Item.SizeBytes) : "";

        private string KindName => Item.Kind == LeftoverKind.Folder ? "文件夹" : Item.Kind == LeftoverKind.Shortcut ? "快捷方式" : "注册表";

        /// <summary>分组名（也决定分组顺序）：一次卸载了几个软件时按“软件 · 类型”分组。</summary>
        public string GroupName => _groupByApp && Item.App != null ? Item.App.Name + " · " + KindName : KindName;

        public ICommand RevealCommand { get; }
        public ICommand CopyCommand { get; }
    }

    public enum UninstallPhase
    {
        /// <summary>读取软件列表。</summary>
        Loading,
        List,
        /// <summary>卸载程序正在运行（批量卸载时是其中一个）。</summary>
        Waiting,
        /// <summary>扫描残留。</summary>
        Scanning,
        Leftovers,
        /// <summary>没找到残留。</summary>
        Clean,
        /// <summary>删除残留中。</summary>
        Deleting,
        Done,
    }

    /// <summary>
    /// 软件卸载页：列出软件（左边按分类筛选）→ 运行它自带的卸载程序（勾选几个就依次运行）→
    /// 全部结束后一起扫描残留 → 删除选中的残留。Windows 预装应用直接用系统命令卸载，不会留下残留。
    /// </summary>
    public sealed class UninstallViewModel : ObservableObject
    {
        private UninstallPhase _phase = UninstallPhase.Loading;
        private bool _hasLoaded;
        private bool _loadStarted;
        private Task _loadTask;
        private string _blockSuggestText;
        private BlockVendor _suggestVendor;
        private string _searchText;
        private int _sortIndex;
        private string _noticeText;
        private string _statusText;
        private InstalledAppViewModel _current;
        private string _waitText;
        private bool _stillRegistered;
        private bool _showWaitButtons = true;
        private string _doneTitle;
        private string _doneText;
        private string _backupPath;
        private Process _uninstaller;
        private int _waitToken;
        private int _iconGeneration;
        private AppCategoryViewModel _selectedCategory;
        private bool _storeLoading;
        private string _storeError;

        // 卸载队列：单个卸载也是只有一个软件的队列
        private readonly List<InstalledAppViewModel> _queue = new List<InstalledAppViewModel>();
        private int _queueIndex;
        private readonly List<InstalledAppViewModel> _removed = new List<InstalledAppViewModel>();
        private readonly List<InstalledAppViewModel> _scanTargets = new List<InstalledAppViewModel>();
        private readonly List<string> _notDone = new List<string>();

        public UninstallViewModel()
        {
            Categories.Add(new AppCategoryViewModel(AppCategory.All, "已安装的软件", true, null));
            Categories.Add(new AppCategoryViewModel(AppCategory.Recent, "最近安装", false,
                "最近 " + AppCategories.RecentDays + " 天装上的，看看有没有被捆绑装上的。"));
            Categories.Add(new AppCategoryViewModel(AppCategory.Large, "占用较大", false, "软件自己登记占用 500 MB 以上的。"));
            Categories.Add(new AppCategoryViewModel(AppCategory.Vendor, "拦截名单厂商", false, "数字签名属于“软件拦截”名单里的厂商。"));
            Categories.Add(new AppCategoryViewModel(AppCategory.DriverOrRuntime, "驱动和运行库", false, "别的软件和硬件要用到，不认识的别卸载。"));
            Categories.Add(new AppCategoryViewModel(AppCategory.Broken, "卸载程序已不在", false, "软件文件已被删掉，只能清理它留下的残留。"));
            if (StoreApps.Supported)
                Categories.Add(StoreCategory());
            _selectedCategory = Categories[0];

            AppsView = CollectionViewSource.GetDefaultView(Apps);
            AppsView.Filter = o => Matches((InstalledAppViewModel)o);
            ApplySort();

            var source = new CollectionViewSource { Source = Leftovers };
            source.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LeftoverViewModel.GroupName)));
            LeftoversView = source.View;

            RefreshCommand = new AsyncCommand(StartLoad, () => !IsBusy);
            ScanNowCommand = new AsyncCommand(() => CompleteCurrentAsync(true), () => _phase == UninstallPhase.Waiting && _showWaitButtons);
            NotFinishedCommand = new AsyncCommand(() => CompleteCurrentAsync(false), () => _phase == UninstallPhase.Waiting && _showWaitButtons);
            DeleteCommand = new AsyncCommand(DeleteAsync, () => _phase == UninstallPhase.Leftovers && SelectedCount > 0);
            BackCommand = new AsyncCommand(BackToListAsync, () => !IsBusy);
            SelectAllCommand = new RelayCommand(_ => SelectAll(true), _ => _phase == UninstallPhase.Leftovers);
            SelectNoneCommand = new RelayCommand(_ => SelectAll(false), _ => _phase == UninstallPhase.Leftovers);
            OpenBackupCommand = new RelayCommand(_ => OpenBackup(), _ => _backupPath != null);
            BlockVendorCommand = new AsyncCommand(BlockSuggestedVendorAsync, () => _suggestVendor != null && !IsBusy);
            UninstallCheckedCommand = new RelayCommand(_ => UninstallChecked(), _ => _phase == UninstallPhase.List && CheckedCount > 0);
            ClearChecksCommand = new RelayCommand(_ => ClearChecks(), _ => CheckedCount > 0);
        }

        private static AppCategoryViewModel StoreCategory() =>
            new AppCategoryViewModel(AppCategory.Store, "Windows 应用", true, "只对当前用户卸载，可以在微软商店装回来。");

        public ObservableCollection<InstalledAppViewModel> Apps { get; } = new ObservableCollection<InstalledAppViewModel>();
        public ICollectionView AppsView { get; }
        public ObservableCollection<LeftoverViewModel> Leftovers { get; } = new ObservableCollection<LeftoverViewModel>();
        public ICollectionView LeftoversView { get; }
        public ObservableCollection<AppCategoryViewModel> Categories { get; } = new ObservableCollection<AppCategoryViewModel>();

        public ICommand RefreshCommand { get; }
        public ICommand ScanNowCommand { get; }
        public ICommand NotFinishedCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand BackCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand SelectNoneCommand { get; }
        public ICommand OpenBackupCommand { get; }
        public ICommand BlockVendorCommand { get; }
        public ICommand UninstallCheckedCommand { get; }
        public ICommand ClearChecksCommand { get; }

        /// <summary>“最近安装”按哪天算（截图模式用固定日期）。</summary>
        internal DateTime Today { get; set; } = DateTime.Today;

        /// <summary>卸载了软件拦截名单里厂商的软件之后：建议拦截这家厂商，防止被悄悄装回来。</summary>
        public string BlockSuggestText
        {
            get => _blockSuggestText;
            private set
            {
                if (SetProperty(ref _blockSuggestText, value))
                    OnPropertyChanged(nameof(ShowBlockSuggest));
            }
        }

        public bool ShowBlockSuggest => !string.IsNullOrEmpty(_blockSuggestText);

        /// <summary>卸载完成后通知软件拦截页重新检查。</summary>
        public event EventHandler AppsChanged;

        public UninstallPhase Phase
        {
            get => _phase;
            private set
            {
                if (!SetProperty(ref _phase, value))
                    return;
                foreach (var name in new[]
                         {
                             nameof(IsBusy), nameof(ShowLoading), nameof(ShowList), nameof(ShowWaiting), nameof(ShowScanning), nameof(ShowLeftovers),
                             nameof(ShowClean), nameof(ShowDeleting), nameof(ShowDone), nameof(ShowListTools), nameof(ShowFlowBar), nameof(ShowCheckBar),
                             nameof(ShowEmpty),
                         })
                    OnPropertyChanged(name);
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsBusy => _phase == UninstallPhase.Loading || _phase == UninstallPhase.Waiting || _phase == UninstallPhase.Scanning
                              || _phase == UninstallPhase.Deleting;

        public bool ShowLoading => _phase == UninstallPhase.Loading;
        public bool ShowList => _phase == UninstallPhase.List;
        public bool ShowListTools => _phase == UninstallPhase.List;
        public bool ShowWaiting => _phase == UninstallPhase.Waiting;
        public bool ShowScanning => _phase == UninstallPhase.Scanning;
        public bool ShowLeftovers => _phase == UninstallPhase.Leftovers;
        public bool ShowClean => _phase == UninstallPhase.Clean;
        public bool ShowDeleting => _phase == UninstallPhase.Deleting;
        public bool ShowDone => _phase == UninstallPhase.Done;

        /// <summary>残留结果页底部的操作栏。</summary>
        public bool ShowFlowBar => _phase == UninstallPhase.Leftovers || _phase == UninstallPhase.Deleting;

        /// <summary>勾选了软件时列表底部的操作栏。</summary>
        public bool ShowCheckBar => _phase == UninstallPhase.List && CheckedCount > 0;

        public string RefreshText => _hasLoaded ? "重新读取" : "读取软件列表";

        public AppCategoryViewModel SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (value == null || !SetProperty(ref _selectedCategory, value))
                    return;
                AppsView.Refresh();
                OnListChanged();
            }
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                {
                    AppsView.Refresh();
                    OnListChanged();
                }
            }
        }

        public string[] SortOptions { get; } = { "按名称", "按占用空间", "按安装日期" };

        public int SortIndex
        {
            get => _sortIndex;
            set
            {
                if (SetProperty(ref _sortIndex, value))
                    ApplySort();
            }
        }

        public string NoticeText
        {
            get => _noticeText;
            set
            {
                if (SetProperty(ref _noticeText, value))
                    OnPropertyChanged(nameof(HasNotice));
            }
        }

        public bool HasNotice => !string.IsNullOrEmpty(_noticeText);

        public string StatusText
        {
            get => _statusText;
            set
            {
                if (SetProperty(ref _statusText, value))
                    OnPropertyChanged(nameof(SubtitleText));
            }
        }

        /// <summary>“已安装的软件 · 58 个”（搜索时是“找到 N 个”）。</summary>
        public string CountText
        {
            get
            {
                var visible = Apps.Count(Matches);
                var name = _selectedCategory?.Name ?? "";
                return string.IsNullOrWhiteSpace(_searchText) ? name + " · " + visible + " 个" : "在“" + name + "”里找到 " + visible + " 个";
            }
        }

        /// <summary>数量下面的一行：选了分类时说明这一类是什么，否则是合计大小等状态。</summary>
        public string SubtitleText => _selectedCategory?.Hint ?? _statusText;

        /// <summary>当前分类里没有可显示的软件。</summary>
        public bool ShowEmpty => _phase == UninstallPhase.List && !Apps.Any(Matches);

        public string EmptyText
        {
            get
            {
                if (_selectedCategory?.Id == AppCategory.Store)
                {
                    if (_storeLoading)
                        return "正在读取 Windows 自带的应用，稍等几秒。";
                    if (_storeError != null)
                        return _storeError;
                }
                if (!string.IsNullOrWhiteSpace(_searchText))
                    return "没有找到匹配的软件。可以在左边换个分类再搜。";
                return "这一类里没有软件。";
            }
        }

        // ---- 勾选 ----

        public int CheckedCount => Apps.Count(a => a.IsChecked);

        public string CheckedText
        {
            get
            {
                var chosen = Apps.Where(a => a.IsChecked).ToList();
                var bytes = chosen.Sum(a => a.App.SizeBytes);
                return "已选 " + chosen.Count + " 个" + (bytes > 0 ? "，登记的大小合计 " + ScanResult.FormatBytes(bytes) : "");
            }
        }

        public string UninstallCheckedText => "卸载选中的 " + CheckedCount + " 个";

        /// <summary>底栏第二行：按选中的是普通软件还是 Windows 应用说明会发生什么。</summary>
        public string CheckedHintText => Apps.Where(a => a.IsChecked).All(a => a.App.IsStoreApp)
            ? "Windows 自带的应用直接卸载，不会弹窗口，只对当前用户。"
            : "依次运行每个软件自己的卸载程序，全部结束后一起扫描残留。";

        internal void OnCheckChanged()
        {
            OnPropertyChanged(nameof(CheckedCount));
            OnPropertyChanged(nameof(CheckedText));
            OnPropertyChanged(nameof(UninstallCheckedText));
            OnPropertyChanged(nameof(CheckedHintText));
            OnPropertyChanged(nameof(ShowCheckBar));
            CommandManager.InvalidateRequerySuggested();
        }

        private void ClearChecks()
        {
            foreach (var a in Apps.Where(a => a.IsChecked).ToList())
                a.IsChecked = false;
        }

        // ---- 卸载进度 ----

        /// <summary>正在卸载或刚卸载的软件。</summary>
        public InstalledAppViewModel Current
        {
            get => _current;
            private set
            {
                if (SetProperty(ref _current, value))
                    OnPropertyChanged(nameof(CurrentName));
            }
        }

        public string CurrentName => _current?.Name;

        /// <summary>批量卸载时“第 2 / 5 个”，单个卸载时为空。</summary>
        public string QueueProgressText => _queue.Count > 1 && _queueIndex >= 0 && _queueIndex < _queue.Count
            ? "第 " + (_queueIndex + 1) + " / " + _queue.Count + " 个"
            : null;

        public bool HasQueueProgress => QueueProgressText != null;

        public string NotFinishedText => _queue.Count > 1 && _queueIndex < _queue.Count - 1 ? "没卸载，跳过它" : "卸载没有完成";

        public string WaitText
        {
            get => _waitText;
            private set => SetProperty(ref _waitText, value);
        }

        /// <summary>等待普通软件的卸载程序时显示“完成 / 没完成”按钮；商店应用是自动卸载的，不显示。</summary>
        public bool ShowWaitButtons
        {
            get => _showWaitButtons;
            private set
            {
                if (SetProperty(ref _showWaitButtons, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>卸载程序已经关了，但软件还登记在系统里（可能没卸载完，也可能是卸载程序把自己交给了另一个进程）。</summary>
        public bool StillRegistered
        {
            get => _stillRegistered;
            private set => SetProperty(ref _stillRegistered, value);
        }

        /// <summary>残留属于哪些软件：一个时是“剪映专业版”，几个时是“这 3 个软件”。</summary>
        private string TargetLabel => _scanTargets.Count == 1 ? "“" + _scanTargets[0].Name + "”" : "这 " + _scanTargets.Count + " 个软件";

        public string LeftoverTitle => _scanTargets.Count > 1 ? _scanTargets.Count + " 个软件的残留" : "“" + (_scanTargets.FirstOrDefault()?.Name ?? CurrentName) + "”的残留";

        public string LeftoverSummary
        {
            get
            {
                var likely = Leftovers.Count(l => l.Likely);
                var unsure = Leftovers.Count - likely;
                var text = unsure == 0 ? "找到 " + likely + " 项，都很可能是残留，已全部勾选。"
                    : likely == 0 ? "找到 " + unsure + " 项，都只是名字相近，没有自动勾选。请看清再勾选。"
                    : "找到 " + Leftovers.Count + " 项：" + likely + " 项很可能是残留，已勾选；" + unsure + " 项只是名字相近，请看清再勾选。";
                var prefix = QueueSummary();
                return prefix == null ? text : prefix + text;
            }
        }

        public int SelectedCount => Leftovers.Count(l => l.IsSelected);

        public string SelectedSizeText => ScanResult.FormatBytes(Leftovers.Where(l => l.IsSelected).Sum(l => l.Item.SizeBytes));

        public string DoneTitle
        {
            get => _doneTitle;
            private set => SetProperty(ref _doneTitle, value);
        }

        public string DoneText
        {
            get => _doneText;
            private set => SetProperty(ref _doneText, value);
        }

        public bool HasBackup => _backupPath != null;

        // ---- 列表 ----

        /// <summary>
        /// 第一次切到这一页时读取列表。不能走 RefreshCommand：页面初始状态就是 Loading，IsBusy 为真，
        /// 命令的 CanExecute 是 false，Execute 会直接返回，列表就永远停在“正在读取”。
        /// </summary>
        public void OnShown()
        {
            if (_hasLoaded || _loadStarted)
                return;
            _loadStarted = true;
            _ = StartLoad();
        }

        private Task StartLoad()
        {
            _loadTask = LoadAsync();
            return _loadTask;
        }

        private bool InCategory(AppCategory category, InstalledAppViewModel vm) =>
            category == AppCategory.Vendor ? !vm.App.IsStoreApp && vm.HasVendor : AppCategories.Contains(category, vm.App, Today);

        private bool Matches(InstalledAppViewModel vm)
        {
            if (_selectedCategory != null && !InCategory(_selectedCategory.Id, vm))
                return false;
            var q = _searchText?.Trim();
            if (string.IsNullOrEmpty(q))
                return true;
            return vm.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                   || (vm.App.Publisher ?? "").IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                   || (vm.App.Description ?? "").IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                   || (vm.App.PackageName ?? "").IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void OnListChanged()
        {
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(SubtitleText));
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(EmptyText));
        }

        private void UpdateCounts()
        {
            foreach (var c in Categories)
            {
                c.Count = Apps.Count(a => InCategory(c.Id, a));
                c.IsLoading = c.Id == AppCategory.Store && _storeLoading;
            }
            AppsView.Refresh();
            OnListChanged();
        }

        private void ApplySort()
        {
            using (AppsView.DeferRefresh())
            {
                AppsView.SortDescriptions.Clear();
                if (_sortIndex == 1)
                    AppsView.SortDescriptions.Add(new SortDescription("App.SizeBytes", ListSortDirection.Descending));
                else if (_sortIndex == 2)
                    AppsView.SortDescriptions.Add(new SortDescription("App.InstallDate", ListSortDirection.Descending));
                AppsView.SortDescriptions.Add(new SortDescription(nameof(InstalledAppViewModel.Name), ListSortDirection.Ascending));
            }
        }

        private async Task LoadAsync()
        {
            Phase = UninstallPhase.Loading;
            NoticeText = null;
            var generation = ++_iconGeneration;
            try
            {
                var apps = await Task.Run(() => AppScanner.Scan());
                var generic = ShellIcons.ForProgram(null);
                FillApps(apps.Select(a => new InstalledAppViewModel(this, a, generic)));
                IconLoader.LoadInBackground(Apps.ToList(), a => a.App.IconFile, (a, icon) => a.Icon = icon, () => generation == _iconGeneration);
                _ = TagVendorsAsync(Apps.ToList(), generation);
            }
            catch (Exception ex)
            {
                NoticeText = "没有读完软件列表：" + ex.Message + "。请点“重新读取”再试。";
                FillApps(new InstalledAppViewModel[0]);
            }
            if (StoreApps.Supported)
                _ = LoadStoreAppsAsync(generation);
        }

        /// <summary>预装应用要调 PowerShell，慢几秒：先显示普通软件，读完再补进来。</summary>
        private async Task LoadStoreAppsAsync(int generation)
        {
            _storeLoading = true;
            _storeError = null;
            UpdateCounts();
            List<InstalledApp> found;
            try
            {
                found = await Task.Run(() => StoreApps.Scan());
            }
            catch (Exception ex)
            {
                found = new List<InstalledApp>();
                _storeError = "没有读出 Windows 应用：" + ex.Message;
            }
            if (generation != _iconGeneration)
                return;
            _storeLoading = false;
            var generic = ShellIcons.ForProgram(null);
            var rows = found.Select(a => new InstalledAppViewModel(this, a, generic)).ToList();
            foreach (var row in rows)
                Apps.Add(row);
            IconLoader.LoadInBackground(rows, a => a.App.IconFile, (a, icon) => a.Icon = icon, () => generation == _iconGeneration);
            UpdateCounts();
        }

        /// <summary>在后台读数字签名，标出软件拦截名单里厂商的软件（读不出就不标，不影响列表）。</summary>
        private async Task TagVendorsAsync(List<InstalledAppViewModel> rows, int generation)
        {
            try
            {
                rows = rows.Where(r => !r.App.IsStoreApp).ToList();
                var matches = await VendorIndex.Shared.MatchAsync(rows.Select(r => r.App).ToList());
                if (generation != _iconGeneration)
                    return;
                foreach (var row in rows)
                    row.Vendor = matches.TryGetValue(row.App, out var m) ? m : null;
                UpdateCounts();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>从软件拦截页跳过来卸载某个软件：等列表读好，筛出它，再走正常的卸载确认。</summary>
        public async void UninstallFromElsewhere(InstalledApp app)
        {
            try
            {
                if (_loadTask == null)
                {
                    _loadStarted = true;
                    await StartLoad();
                }
                else
                    await _loadTask;
            }
            catch (Exception)
            {
            }
            if (_phase != UninstallPhase.List)
            {
                NoticeText = "正在处理“" + CurrentName + "”，完成后再卸载“" + app.Name + "”。";
                return;
            }
            var row = Apps.FirstOrDefault(a => a.App.Key == app.Key);
            if (row == null)
            {
                NoticeText = "列表里没有“" + app.Name + "”了，可能已经卸载。";
                return;
            }
            SelectedCategory = Categories[0];
            SearchText = app.Name;
            Uninstall(row);
        }

        private void FillApps(IEnumerable<InstalledAppViewModel> items)
        {
            Apps.Clear();
            foreach (var item in items)
                Apps.Add(item);
            _hasLoaded = true;
            OnPropertyChanged(nameof(RefreshText));
            Phase = UninstallPhase.List;
            UpdateCounts();
            OnCheckChanged();
            if (string.IsNullOrEmpty(StatusText))
                StatusText = TotalText();
        }

        private string TotalText()
        {
            var total = Apps.Where(a => !a.App.IsStoreApp).Sum(a => a.App.SizeBytes);
            return total > 0 ? "软件自己登记的大小合计 " + ScanResult.FormatBytes(total) + "（不含用户数据）。" : null;
        }

        // ---- 卸载 ----

        /// <summary>行上的“卸载”按钮：确认后作为只有一个软件的队列运行。</summary>
        internal void Uninstall(InstalledAppViewModel vm)
        {
            NoticeText = null;
            string title, message;
            if (vm.IsBroken)
            {
                title = "清理残留";
                message = "“" + vm.Name + "”的卸载程序已经不在了，没法正常卸载（软件文件可能被手动删过）。\n\n" +
                          "要扫描它留下的文件夹、注册表和快捷方式吗？扫描只读取，删除前会让你确认。";
            }
            else if (vm.App.IsStoreApp)
            {
                title = "卸载 Windows 应用";
                message = "卸载“" + vm.Name + "”？\n\n只对当前用户卸载，以后想用可以在微软商店重新安装。" +
                          (vm.App.KeepReason == null ? "" : "\n\n注意：建议保留它。" + vm.App.KeepReason);
            }
            else
            {
                title = "卸载软件";
                message = "卸载“" + vm.Name + "”？\n\n" +
                          "YCBox 会运行这个软件自带的卸载程序，请在它的窗口里按提示完成。\n" +
                          "卸载程序关闭后，YCBox 会扫描它留下的文件夹、注册表和快捷方式。";
            }
            var safeDefault = vm.IsBroken ? MessageBoxResult.Yes : MessageBoxResult.No;
            if (MessageBox.Show(message, title, MessageBoxButton.YesNo, vm.App.KeepReason == null ? MessageBoxImage.Question : MessageBoxImage.Warning, safeDefault)
                != MessageBoxResult.Yes)
                return;
            _ = RunQueueAsync(new[] { vm });
        }

        /// <summary>底部的“卸载选中的 N 个”：列出来确认一次，然后依次卸载。</summary>
        private void UninstallChecked()
        {
            NoticeText = null;
            var chosen = Apps.Where(a => a.IsChecked)
                .OrderBy(a => a.App.IsStoreApp)
                .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (chosen.Count == 0)
                return;
            if (chosen.Count == 1)
            {
                Uninstall(chosen[0]);
                return;
            }

            const int shown = 12;
            var lines = new List<string>
            {
                "依次卸载选中的 " + chosen.Count + " 个软件？",
                "",
                "· " + string.Join("\n· ", chosen.Take(shown).Select(a => a.Name)) + (chosen.Count > shown ? "\n……还有 " + (chosen.Count - shown) + " 个" : ""),
                "",
            };
            var desktop = chosen.Count(a => !a.App.IsStoreApp && !a.IsBroken);
            var store = chosen.Count(a => a.App.IsStoreApp);
            var broken = chosen.Count(a => a.IsBroken);
            if (desktop > 0)
                lines.Add("每个软件会打开它自带的卸载程序，请在它的窗口里按提示完成，完成一个再开始下一个。");
            if (store > 0)
                lines.Add("Windows 自带的应用直接卸载，不会弹窗口，只对当前用户。");
            if (broken > 0)
                lines.Add("其中 " + broken + " 个的卸载程序已经不在了，只扫描它们留下的残留。");
            var keep = chosen.Where(a => a.App.KeepReason != null).ToList();
            if (keep.Count > 0)
                lines.Add("\n注意，这些建议保留：\n" + string.Join("\n", keep.Select(a => "· " + a.Name + "：" + a.App.KeepReason)));
            lines.Add("\n全部结束后，YCBox 会一起扫描它们留下的文件夹、注册表和快捷方式。");
            if (MessageBox.Show(string.Join("\n", lines), "批量卸载", MessageBoxButton.YesNo,
                    keep.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            _ = RunQueueAsync(chosen);
        }

        private Task RunQueueAsync(IEnumerable<InstalledAppViewModel> items)
        {
            _queue.Clear();
            _queue.AddRange(items);
            _queueIndex = -1;
            _removed.Clear();
            _scanTargets.Clear();
            _notDone.Clear();
            _suggestVendor = null;
            BlockSuggestText = null;
            return NextAsync();
        }

        private void OnQueueMoved()
        {
            OnPropertyChanged(nameof(QueueProgressText));
            OnPropertyChanged(nameof(HasQueueProgress));
            OnPropertyChanged(nameof(NotFinishedText));
        }

        /// <summary>开始队列里的下一个；都处理完了就扫描残留。</summary>
        private async Task NextAsync()
        {
            while (true)
            {
                _queueIndex++;
                OnQueueMoved();
                if (_queueIndex >= _queue.Count)
                {
                    await FinishQueueAsync();
                    return;
                }
                var vm = _queue[_queueIndex];
                Current = vm;

                if (vm.IsBroken)
                {
                    // 卸载程序不在了：不用运行，直接算进残留扫描
                    _scanTargets.Add(vm);
                    continue;
                }

                if (vm.App.IsStoreApp)
                {
                    StillRegistered = false;
                    ShowWaitButtons = false;
                    WaitText = "Windows 应用直接卸载，不会弹窗口，通常几秒钟就好。";
                    Phase = UninstallPhase.Waiting;
                    try
                    {
                        await StoreApps.RemoveAsync(vm.App);
                        _removed.Add(vm);
                    }
                    catch (Exception ex)
                    {
                        _notDone.Add(vm.Name + "：" + ex.Message);
                    }
                    continue;
                }

                try
                {
                    _uninstaller = UninstallLauncher.Start(vm.App);
                }
                catch (UninstallException ex)
                {
                    _notDone.Add(vm.Name + "：" + ex.Message);
                    continue;
                }
                StillRegistered = false;
                ShowWaitButtons = true;
                WaitText = "请在卸载程序的窗口里完成卸载。它关闭后，YCBox 会自动" + (_queueIndex < _queue.Count - 1 ? "开始下一个。" : "扫描残留。");
                Phase = UninstallPhase.Waiting;
                _ = WaitAsync(++_waitToken, vm);
                return;
            }
        }

        /// <summary>
        /// 等卸载结束：卸载程序退出且软件登记消失就算完成。很多卸载程序会把自己复制到临时目录再运行，
        /// 原进程马上退出；所以退出后还登记着的话继续等登记消失，并让用户可以手动继续。
        /// </summary>
        private async Task WaitAsync(int token, InstalledAppViewModel vm)
        {
            var app = vm.App;
            var process = _uninstaller;
            while (token == _waitToken && _phase == UninstallPhase.Waiting)
            {
                var exited = process == null || SafeHasExited(process);
                var registered = await Task.Run(() => app.StillRegistered());
                if (token != _waitToken || _phase != UninstallPhase.Waiting)
                    return;
                if (!registered)
                {
                    // 登记没了：卸载完成。再等卸载程序退出（最多几秒），让它把文件删完
                    for (var i = 0; i < 20 && process != null && !SafeHasExited(process); i++)
                        await Task.Delay(500);
                    await Task.Delay(1000);
                    if (token == _waitToken && _phase == UninstallPhase.Waiting)
                        await CompleteCurrentAsync(true);
                    return;
                }
                if (exited && !StillRegistered)
                {
                    StillRegistered = true;
                    WaitText = "卸载程序的窗口关了，但“" + vm.Name + "”还登记在系统里。\n" +
                               "有的卸载程序会在后台继续运行，请稍等；如果你取消了卸载，选“" + NotFinishedText + "”。";
                }
                await Task.Delay(1000);
            }
        }

        private static bool SafeHasExited(Process p)
        {
            try
            {
                return p.HasExited;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>当前这个卸载完了（或用户说没完成）：记下结果，接着下一个。</summary>
        private Task CompleteCurrentAsync(bool done)
        {
            if (_phase != UninstallPhase.Waiting || _current == null)
                return Task.CompletedTask;
            _waitToken++;
            if (done)
            {
                _removed.Add(_current);
                _scanTargets.Add(_current);
            }
            else
                _notDone.Add(_current.Name + "：卸载没有完成");
            return NextAsync();
        }

        /// <summary>批量卸载的结果：“卸载了 3 个，1 个没有卸载（原因）。”单个卸载时为 null。</summary>
        private string QueueSummary()
        {
            if (_queue.Count <= 1)
                return null;
            var text = "卸载了 " + _removed.Count + " 个";
            if (_notDone.Count > 0)
                text += "，" + _notDone.Count + " 个没有卸载（" + string.Join("；", _notDone.Take(3)) + (_notDone.Count > 3 ? "……" : "") + "）";
            return text + "。";
        }

        private async Task FinishQueueAsync()
        {
            Current = _queue.Count == 1 ? _queue[0] : Current;
            if (_removed.Count == 0 && _scanTargets.Count == 0)
            {
                // 一个都没卸载：回到列表，勾选保持不变
                StatusText = _queue.Count == 1 ? "卸载没有完成，软件还在。" : "选中的软件都没有卸载。";
                if (_notDone.Count > 0 && _notDone.Any(n => !n.EndsWith("卸载没有完成", StringComparison.Ordinal)))
                    NoticeText = string.Join("\n", _notDone.Take(5));
                Phase = UninstallPhase.List;
                return;
            }
            AppsChanged?.Invoke(this, EventArgs.Empty);
            if (_scanTargets.Count > 0)
            {
                await ScanLeftoversAsync();
                return;
            }
            // 只卸载了预装应用：没有残留可扫
            await SuggestBlockAsync();
            DoneTitle = _removed.Count == 1 ? "“" + _removed[0].Name + "”已卸载" : "已卸载 " + _removed.Count + " 个应用";
            DoneText = (QueueSummary() == null ? "" : QueueSummary() + "\n") + "Windows 应用卸载后不会留下残留。以后想用，可以在微软商店重新安装。";
            Phase = UninstallPhase.Clean;
        }

        private async Task ScanLeftoversAsync()
        {
            _waitToken++;
            var targets = _scanTargets.Select(v => v.App).ToList();
            var grouped = targets.Count > 1;
            Current = _scanTargets.Count == 1 ? _scanTargets[0] : Current;
            OnPropertyChanged(nameof(ScanningText));
            Phase = UninstallPhase.Scanning;
            NoticeText = null;
            try
            {
                var found = await Task.Run(() => LeftoverScanner.ScanMany(targets, AppScanner.Scan()));
                Leftovers.Clear();
                foreach (var item in found)
                    Leftovers.Add(new LeftoverViewModel(this, item, grouped));
                OnLeftoverSelectionChanged();
                OnPropertyChanged(nameof(LeftoverTitle));
                OnPropertyChanged(nameof(LeftoverSummary));
                await SuggestBlockAsync();
                if (Leftovers.Count == 0)
                {
                    DoneTitle = _queue.Count > 1 ? "已卸载 " + _removed.Count + " 个软件，没有发现残留" : TargetLabel + "已卸载干净";
                    DoneText = (QueueSummary() == null ? "" : QueueSummary() + "\n") + "没有发现留下的文件夹、注册表或快捷方式。";
                    Phase = UninstallPhase.Clean;
                }
                else
                    Phase = UninstallPhase.Leftovers;
            }
            catch (Exception ex)
            {
                NoticeText = "扫描残留时出错：" + ex.Message;
                Phase = UninstallPhase.List;
            }
        }

        public string ScanningText => "查找" + (_scanTargets.Count == 0 ? "“" + CurrentName + "”" : TargetLabel) + "留下的文件夹、注册表和快捷方式。只读取，不做任何改动。";

        internal void OnLeftoverSelectionChanged()
        {
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(SelectedSizeText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void SelectAll(bool value)
        {
            foreach (var l in Leftovers)
                l.IsSelected = value;
        }

        private async Task DeleteAsync()
        {
            var chosen = Leftovers.Where(l => l.IsSelected).ToList();
            if (chosen.Count == 0)
                return;
            var unsure = chosen.Count(l => !l.Likely);
            if (unsure > 0)
            {
                var ask = "选中的项目里有 " + unsure + " 项只是名字相近，不一定属于" + TargetLabel + "。\n\n确定都删除吗？";
                if (MessageBox.Show(ask, "删除残留", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
            }

            Phase = UninstallPhase.Deleting;
            LeftoverCleanResult result;
            try
            {
                var backupName = _scanTargets.Count == 1 ? _scanTargets[0].Name : "批量卸载 " + _scanTargets.Count + " 个软件";
                result = await LeftoverCleaner.DeleteAsync(chosen.Select(l => l.Item), backupName);
            }
            catch (Exception ex)
            {
                NoticeText = "删除残留时出错：" + ex.Message;
                Phase = UninstallPhase.Leftovers;
                return;
            }

            _backupPath = result.RegistryBackup;
            OnPropertyChanged(nameof(HasBackup));
            DoneTitle = result.Failed == 0 ? "已清理 " + result.Removed + " 项残留" : "清理了 " + result.Removed + " 项，" + result.Failed + " 项没删掉";
            var parts = new List<string>();
            var summary = QueueSummary();
            if (summary != null)
                parts.Add(summary);
            if (result.RecycledBytes > 0)
                parts.Add("文件夹已移到回收站（" + ScanResult.FormatBytes(result.RecycledBytes) + "），清空回收站后才会腾出空间。");
            else if (chosen.Any(l => l.Item.Kind != LeftoverKind.RegistryKey))
                parts.Add("文件已移到回收站。");
            if (_backupPath != null)
                parts.Add("删掉的注册表项已备份，双击备份文件就能恢复。");
            if (result.Errors.Count > 0)
                parts.Add("没删掉的：\n" + string.Join("\n", result.Errors.Take(5)) + (result.Errors.Count > 5 ? "\n……" : ""));
            DoneText = string.Join("\n", parts);
            Phase = UninstallPhase.Done;
        }

        /// <summary>刚卸载的软件里有名单厂商的、这家还没全部拦截：给出“拦截它”的按钮。</summary>
        private async Task SuggestBlockAsync()
        {
            _suggestVendor = null;
            BlockSuggestText = null;
            var candidates = _removed.Concat(_scanTargets).Where(v => v.Vendor != null).Distinct().ToList();
            if (candidates.Count == 0)
                return;
            try
            {
                await VendorIndex.Shared.RefreshStateAsync();
            }
            catch (Exception)
            {
            }
            var pick = candidates.FirstOrDefault(v => v.Vendor.Vendor.State != BlockState.All);
            if (pick == null)
                return;
            ShowSuggestion(pick.Name, pick.Vendor.Vendor);
        }

        private void ShowSuggestion(string appName, BlockVendor vendor)
        {
            _suggestVendor = vendor;
            BlockSuggestText = vendor == null ? null
                : "“" + appName + "”是" + vendor.Name + "的软件。拦截" + vendor.Name + "的证书，它的安装程序就拿不到管理员权限，没法被悄悄装回来。";
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task BlockSuggestedVendorAsync()
        {
            var vendor = _suggestVendor;
            if (vendor == null)
                return;
            try
            {
                await VendorIndex.Shared.BlockAsync(vendor, true);
                _suggestVendor = null;
                BlockSuggestText = null;
                if (_phase == UninstallPhase.Done || _phase == UninstallPhase.Clean)
                    DoneText = (string.IsNullOrEmpty(DoneText) ? "" : DoneText + "\n") + "已拦截“" + vendor.Name + "”的证书，可以在“软件拦截”页取消。";
            }
            catch (Exception ex)
            {
                NoticeText = "没能拦截“" + vendor.Name + "”：" + ex.Message;
            }
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task BackToListAsync()
        {
            _suggestVendor = null;
            BlockSuggestText = null;
            Leftovers.Clear();
            Current = null;
            _queue.Clear();
            _scanTargets.Clear();
            OnQueueMoved();
            _backupPath = null;
            OnPropertyChanged(nameof(HasBackup));
            StatusText = null;
            await StartLoad();
        }

        private void OpenBackup()
        {
            try
            {
                Process.Start("explorer.exe", "/select,\"" + _backupPath + "\"");
            }
            catch (Exception ex)
            {
                NoticeText = "打不开备份位置：" + ex.Message;
            }
        }

        // ---- 右键菜单 ----

        internal void Reveal(InstalledAppViewModel vm)
        {
            try
            {
                Process.Start("explorer.exe", "\"" + vm.App.InstallLocation + "\"");
            }
            catch (Exception ex)
            {
                NoticeText = "打不开安装位置：" + ex.Message;
            }
        }

        internal void RevealLeftover(LeftoverViewModel vm)
        {
            try
            {
                Process.Start("explorer.exe", "/select,\"" + vm.Path + "\"");
            }
            catch (Exception ex)
            {
                NoticeText = "打不开位置：" + ex.Message;
            }
        }

        internal void CopyName(InstalledAppViewModel vm) => Copy(vm.Name);

        internal void CopyPath(LeftoverViewModel vm) => Copy(vm.Path);

        private void Copy(string text)
        {
            try
            {
                Clipboard.SetText(text ?? "");
            }
            catch (Exception)
            {
                NoticeText = "剪贴板被其他程序占用，请稍后再试。";
            }
        }

        // ---- 截图模式 ----

        internal void ShowListPreview(IEnumerable<InstalledApp> apps, IEnumerable<InstalledApp> storeApps = null)
        {
            Today = new DateTime(2025, 12, 10);
            if (storeApps != null && Categories.All(c => c.Id != AppCategory.Store))
                Categories.Add(StoreCategory());
            var all = apps.Concat(storeApps ?? Enumerable.Empty<InstalledApp>());
            FillApps(all.Select(a => new InstalledAppViewModel(this, a, ShellIcons.ForProgram(a.IsStoreApp ? null : a.IconFile))));
            StatusText = "软件自己登记的大小合计 38.6 GB（不含用户数据）。";
        }

        internal void ShowCheckedPreview(params string[] names)
        {
            foreach (var a in Apps)
                a.IsChecked = names.Any(n => a.Name.StartsWith(n, StringComparison.Ordinal));
        }

        internal void ShowWaitingPreview(InstalledApp app, bool stillRegistered, int index = 0, int total = 1)
        {
            var row = Apps.FirstOrDefault(a => a.App == app) ?? new InstalledAppViewModel(this, app, ShellIcons.ForProgram(null));
            _queue.Clear();
            for (var i = 0; i < total; i++)
                _queue.Add(row);
            _queueIndex = index;
            OnQueueMoved();
            Current = row;
            StillRegistered = stillRegistered;
            ShowWaitButtons = !app.IsStoreApp;
            WaitText = app.IsStoreApp
                ? "Windows 应用直接卸载，不会弹窗口，通常几秒钟就好。"
                : stillRegistered
                    ? "卸载程序的窗口关了，但“" + CurrentName + "”还登记在系统里。\n有的卸载程序会在后台继续运行，请稍等；如果你取消了卸载，选“" + NotFinishedText + "”。"
                    : "请在卸载程序的窗口里完成卸载。它关闭后，YCBox 会自动" + (index < total - 1 ? "开始下一个。" : "扫描残留。");
            _waitToken++;
            Phase = UninstallPhase.Waiting;
        }

        internal void ShowLeftoversPreview(IList<InstalledApp> apps, IEnumerable<Leftover> items, int notDone = 0)
        {
            var rows = apps.Select(app => Apps.FirstOrDefault(a => a.App == app) ?? new InstalledAppViewModel(this, app, ShellIcons.ForProgram(null))).ToList();
            _queue.Clear();
            _queue.AddRange(rows);
            _removed.Clear();
            _removed.AddRange(rows);
            _scanTargets.Clear();
            _scanTargets.AddRange(rows);
            _notDone.Clear();
            for (var i = 0; i < notDone; i++)
            {
                _queue.Add(rows[0]);
                _notDone.Add("示例软件：卸载没有完成");
            }
            _queueIndex = _queue.Count;
            OnQueueMoved();
            Current = rows[0];
            Leftovers.Clear();
            foreach (var item in items)
                Leftovers.Add(new LeftoverViewModel(this, item, rows.Count > 1));
            OnLeftoverSelectionChanged();
            OnPropertyChanged(nameof(LeftoverTitle));
            OnPropertyChanged(nameof(LeftoverSummary));
            Phase = UninstallPhase.Leftovers;
        }

        internal void ShowVendorPreview(Dictionary<InstalledApp, VendorMatch> matches)
        {
            foreach (var row in Apps)
                row.Vendor = matches.TryGetValue(row.App, out var m) ? m : null;
            UpdateCounts();
        }

        internal void ShowSuggestPreview(InstalledApp app, BlockVendor vendor)
        {
            Current = Apps.FirstOrDefault(a => a.App == app) ?? Current;
            ShowSuggestion(CurrentName, vendor);
        }

        internal void ShowDonePreview(string title, string text, string backup)
        {
            DoneTitle = title;
            DoneText = text;
            _backupPath = backup;
            OnPropertyChanged(nameof(HasBackup));
            Phase = UninstallPhase.Done;
        }

        internal void ShowCategoryPreview(AppCategory id) => SelectedCategory = Categories.First(c => c.Id == id);
    }
}
