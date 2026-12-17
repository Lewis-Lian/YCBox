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
        public InstalledAppViewModel(UninstallViewModel owner, InstalledApp app, ImageSource icon)
        {
            App = app;
            _icon = icon;
            UninstallCommand = new RelayCommand(_ => owner.Uninstall(this), _ => !owner.IsBusy);
            RevealCommand = new RelayCommand(_ => owner.Reveal(this), _ => app.InstallLocation != null);
            CopyNameCommand = new RelayCommand(_ => owner.CopyName(this));
        }

        public InstalledApp App { get; }
        private ImageSource _icon;
        private VendorMatch _vendor;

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

        /// <summary>先显示通用图标，真正的图标在后台取到后替换。</summary>
        public ImageSource Icon
        {
            get => _icon;
            set => SetProperty(ref _icon, value);
        }

        public string Name => App.Name;

        /// <summary>第二行：厂商 · 版本 · 只给当前用户。</summary>
        public string Detail => string.Join(" · ", new[]
        {
            App.Publisher,
            App.Version == null ? null : "版本 " + App.Version,
            App.CurrentUserOnly ? "仅当前用户" : null,
            App.Is32BitOn64 ? "32 位" : null,
        }.Where(s => !string.IsNullOrEmpty(s)));

        public string SizeText => App.SizeBytes > 0 ? ScanResult.FormatBytes(App.SizeBytes) : "";
        public string DateText => App.InstallDate?.ToString("yyyy.MM.dd") ?? "";

        /// <summary>卸载程序已经不在了：只能清理残留。</summary>
        public bool IsBroken => App.UninstallerMissing;

        public string ActionText => IsBroken ? "清理残留" : "卸载";

        public string ToolTipText => App.Name
                                     + (App.InstallLocation == null ? "" : "\n安装位置：" + App.InstallLocation)
                                     + "\n卸载命令：" + (App.IsMsi ? "Windows Installer（msiexec）" : App.UninstallString)
                                     + "\n注册表：" + App.RegistryPath
                                     + (_vendor == null ? "" : "\n数字签名：" + _vendor.Signer + "（软件拦截名单里的“" + _vendor.Vendor.Name + "”）");

        public ICommand UninstallCommand { get; }
        public ICommand RevealCommand { get; }
        public ICommand CopyNameCommand { get; }
    }

    /// <summary>残留清单的一行。</summary>
    public sealed class LeftoverViewModel : ObservableObject
    {
        private readonly UninstallViewModel _owner;
        private bool _isSelected;

        public LeftoverViewModel(UninstallViewModel owner, Leftover item)
        {
            _owner = owner;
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

        /// <summary>分组名（也决定分组顺序）。</summary>
        public string GroupName => Item.Kind == LeftoverKind.Folder ? "文件夹" : Item.Kind == LeftoverKind.Shortcut ? "快捷方式" : "注册表";

        public ICommand RevealCommand { get; }
        public ICommand CopyCommand { get; }
    }

    public enum UninstallPhase
    {
        /// <summary>读取软件列表。</summary>
        Loading,
        List,
        /// <summary>卸载程序正在运行。</summary>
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

    /// <summary>软件卸载页：列出软件 → 运行它自带的卸载程序 → 扫描残留 → 删除选中的残留。</summary>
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
        private string _doneTitle;
        private string _doneText;
        private string _backupPath;
        private Process _uninstaller;
        private int _waitToken;
        private int _iconGeneration;
        private bool _hiBitBusy;
        private string _hiBitText = HiBitIdleText;
        private const string HiBitIdleText = "HiBit Uninstaller";

        public UninstallViewModel()
        {
            AppsView = CollectionViewSource.GetDefaultView(Apps);
            AppsView.Filter = o => Matches((InstalledAppViewModel)o);
            ApplySort();

            var source = new CollectionViewSource { Source = Leftovers };
            source.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LeftoverViewModel.GroupName)));
            LeftoversView = source.View;

            RefreshCommand = new AsyncCommand(StartLoad, () => !IsBusy);
            ScanNowCommand = new AsyncCommand(() => ScanLeftoversAsync(), () => _phase == UninstallPhase.Waiting);
            NotFinishedCommand = new RelayCommand(_ => NotFinished(), _ => _phase == UninstallPhase.Waiting);
            DeleteCommand = new AsyncCommand(DeleteAsync, () => _phase == UninstallPhase.Leftovers && SelectedCount > 0);
            BackCommand = new AsyncCommand(BackToListAsync, () => !IsBusy);
            SelectAllCommand = new RelayCommand(_ => SelectAll(true), _ => _phase == UninstallPhase.Leftovers);
            SelectNoneCommand = new RelayCommand(_ => SelectAll(false), _ => _phase == UninstallPhase.Leftovers);
            OpenBackupCommand = new RelayCommand(_ => OpenBackup(), _ => _backupPath != null);
            HiBitCommand = new AsyncCommand(RunHiBitAsync, () => !_hiBitBusy && _phase == UninstallPhase.List);
            BlockVendorCommand = new AsyncCommand(BlockSuggestedVendorAsync, () => _suggestVendor != null && !IsBusy);
        }

        public ObservableCollection<InstalledAppViewModel> Apps { get; } = new ObservableCollection<InstalledAppViewModel>();
        public ICollectionView AppsView { get; }
        public ObservableCollection<LeftoverViewModel> Leftovers { get; } = new ObservableCollection<LeftoverViewModel>();
        public ICollectionView LeftoversView { get; }

        public ICommand RefreshCommand { get; }
        public ICommand ScanNowCommand { get; }
        public ICommand NotFinishedCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand BackCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand SelectNoneCommand { get; }
        public ICommand OpenBackupCommand { get; }
        public ICommand HiBitCommand { get; }
        public ICommand BlockVendorCommand { get; }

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

        /// <summary>按钮文字：平时是软件名，下载时显示进度。</summary>
        public string HiBitText
        {
            get => _hiBitText;
            private set => SetProperty(ref _hiBitText, value);
        }

        public string HiBitToolTip => HiBitTool.IsDownloaded
            ? "用 HiBit Uninstaller 卸载（第三方免费软件，已下载" + (HiBitTool.DownloadedVersion == null ? "" : " " + HiBitTool.DownloadedVersion) + "）"
            : "用 HiBit Uninstaller 卸载（第三方免费软件，第一次使用时从官网下载）";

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
                             nameof(ShowClean), nameof(ShowDeleting), nameof(ShowDone), nameof(ShowListTools), nameof(ShowFlowBar),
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

        public string RefreshText => _hasLoaded ? "重新读取" : "读取软件列表";

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                {
                    AppsView.Refresh();
                    OnPropertyChanged(nameof(CountText));
                    OnPropertyChanged(nameof(ShowSearchEmpty));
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
            set => SetProperty(ref _statusText, value);
        }

        /// <summary>“N 个软件”（筛选时是“找到 N 个”）。</summary>
        public string CountText
        {
            get
            {
                var visible = Apps.Count(Matches);
                return string.IsNullOrWhiteSpace(_searchText) ? Apps.Count + " 个软件" : "找到 " + visible + " 个";
            }
        }

        public bool ShowSearchEmpty => _phase == UninstallPhase.List && Apps.Count > 0 && !Apps.Any(Matches);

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

        public string WaitText
        {
            get => _waitText;
            private set => SetProperty(ref _waitText, value);
        }

        /// <summary>卸载程序已经关了，但软件还登记在系统里（可能没卸载完，也可能是卸载程序把自己交给了另一个进程）。</summary>
        public bool StillRegistered
        {
            get => _stillRegistered;
            private set => SetProperty(ref _stillRegistered, value);
        }

        public string LeftoverTitle => "“" + CurrentName + "”的残留";

        public string LeftoverSummary
        {
            get
            {
                var likely = Leftovers.Count(l => l.Likely);
                var unsure = Leftovers.Count - likely;
                if (unsure == 0)
                    return "找到 " + likely + " 项，都很可能属于它，已全部勾选。";
                if (likely == 0)
                    return "找到 " + unsure + " 项，都只是名字相近，没有自动勾选。请看清再勾选。";
                return "找到 " + Leftovers.Count + " 项：" + likely + " 项很可能属于它，已勾选；" + unsure + " 项只是名字相近，请看清再勾选。";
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

        private bool Matches(InstalledAppViewModel vm)
        {
            var q = _searchText?.Trim();
            if (string.IsNullOrEmpty(q))
                return true;
            return vm.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                   || (vm.App.Publisher ?? "").IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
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
            try
            {
                var apps = await Task.Run(() => AppScanner.Scan());
                var generic = ShellIcons.ForProgram(null);
                var generation = ++_iconGeneration;
                FillApps(apps.Select(a => new InstalledAppViewModel(this, a, generic)));
                IconLoader.LoadInBackground(Apps.ToList(), a => a.App.IconFile, (a, icon) => a.Icon = icon, () => generation == _iconGeneration);
                _ = TagVendorsAsync(Apps.ToList(), generation);
            }
            catch (Exception ex)
            {
                NoticeText = "没有读完软件列表：" + ex.Message + "。请点“重新读取”再试。";
                FillApps(new InstalledAppViewModel[0]);
            }
        }

        /// <summary>在后台读数字签名，标出软件拦截名单里厂商的软件（读不出就不标，不影响列表）。</summary>
        private async Task TagVendorsAsync(List<InstalledAppViewModel> rows, int generation)
        {
            try
            {
                var matches = await VendorIndex.Shared.MatchAsync(rows.Select(r => r.App).ToList());
                if (generation != _iconGeneration)
                    return;
                foreach (var row in rows)
                    row.Vendor = matches.TryGetValue(row.App, out var m) ? m : null;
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
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(ShowSearchEmpty));
            if (string.IsNullOrEmpty(StatusText))
                StatusText = TotalText();
        }

        private string TotalText()
        {
            var total = Apps.Sum(a => a.App.SizeBytes);
            return total > 0 ? "软件自己登记的大小合计 " + ScanResult.FormatBytes(total) + "（不含用户数据）。" : null;
        }

        // ---- 卸载 ----

        internal void Uninstall(InstalledAppViewModel vm)
        {
            NoticeText = null;
            if (vm.IsBroken)
            {
                var ask = "“" + vm.Name + "”的卸载程序已经不在了，没法正常卸载（软件文件可能被手动删过）。\n\n" +
                          "要扫描它留下的文件夹、注册表和快捷方式吗？扫描只读取，删除前会让你确认。";
                if (MessageBox.Show(ask, "清理残留", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                    return;
                Current = vm;
                _ = ScanLeftoversAsync();
                return;
            }

            var message = "卸载“" + vm.Name + "”？\n\n" +
                          "YCBox 会运行这个软件自带的卸载程序，请在它的窗口里按提示完成。\n" +
                          "卸载程序关闭后，YCBox 会扫描它留下的文件夹、注册表和快捷方式。";
            if (MessageBox.Show(message, "卸载软件", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            try
            {
                _uninstaller = UninstallLauncher.Start(vm.App);
            }
            catch (UninstallException ex)
            {
                NoticeText = ex.Message;
                return;
            }
            Current = vm;
            StillRegistered = false;
            WaitText = "请在卸载程序的窗口里完成卸载。它关闭后，YCBox 会自动扫描残留。";
            Phase = UninstallPhase.Waiting;
            _ = WaitAsync(++_waitToken);
        }

        /// <summary>
        /// 等卸载结束：卸载程序退出且软件登记消失就自动扫描。很多卸载程序会把自己复制到临时目录再运行，
        /// 原进程马上退出；所以退出后还登记着的话继续等登记消失，并让用户可以手动继续。
        /// </summary>
        private async Task WaitAsync(int token)
        {
            var app = _current.App;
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
                        await ScanLeftoversAsync();
                    return;
                }
                if (exited && !StillRegistered)
                {
                    StillRegistered = true;
                    WaitText = "卸载程序的窗口关了，但“" + CurrentName + "”还登记在系统里。\n" +
                               "有的卸载程序会在后台继续运行，请稍等；如果你取消了卸载，选“卸载没有完成”。";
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

        private void NotFinished()
        {
            _waitToken++;
            Current = null;
            StatusText = "卸载没有完成，软件还在。";
            Phase = UninstallPhase.List;
        }

        private async Task ScanLeftoversAsync()
        {
            _waitToken++;
            var app = _current.App;
            Phase = UninstallPhase.Scanning;
            NoticeText = null;
            try
            {
                var found = await Task.Run(() =>
                {
                    var all = AppScanner.Scan();
                    return LeftoverScanner.Scan(app, all);
                });
                Leftovers.Clear();
                foreach (var item in found)
                    Leftovers.Add(new LeftoverViewModel(this, item));
                OnLeftoverSelectionChanged();
                OnPropertyChanged(nameof(LeftoverTitle));
                OnPropertyChanged(nameof(LeftoverSummary));
                AppsChanged?.Invoke(this, EventArgs.Empty);
                await SuggestBlockAsync();
                if (Leftovers.Count == 0)
                {
                    DoneTitle = "“" + CurrentName + "”已卸载干净";
                    DoneText = "没有发现它留下的文件夹、注册表或快捷方式。";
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
                var ask = "选中的项目里有 " + unsure + " 项只是名字相近，不一定属于“" + CurrentName + "”。\n\n确定都删除吗？";
                if (MessageBox.Show(ask, "删除残留", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
            }

            Phase = UninstallPhase.Deleting;
            LeftoverCleanResult result;
            try
            {
                result = await LeftoverCleaner.DeleteAsync(chosen.Select(l => l.Item), CurrentName);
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

        /// <summary>刚卸载的软件属于名单厂商、这家还没全部拦截：给出“拦截它”的按钮。</summary>
        private async Task SuggestBlockAsync()
        {
            _suggestVendor = null;
            BlockSuggestText = null;
            var match = _current?.Vendor;
            if (match == null)
                return;
            try
            {
                await VendorIndex.Shared.RefreshStateAsync();
            }
            catch (Exception)
            {
            }
            if (match.Vendor.State == BlockState.All)
                return;
            _suggestVendor = match.Vendor;
            BlockSuggestText = "“" + CurrentName + "”是" + match.Vendor.Name + "的软件。拦截" + match.Vendor.Name + "的证书，它的安装程序就拿不到管理员权限，没法被悄悄装回来。";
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

        // ---- HiBit Uninstaller（按需下载） ----

        /// <summary>常用工具页下载或删除了 HiBit Uninstaller。</summary>
        internal void RefreshHiBit() => OnPropertyChanged(nameof(HiBitToolTip));

        private async Task RunHiBitAsync()
        {
            NoticeText = null;
            if (!HiBitTool.IsDownloaded)
            {
                var ask = "HiBit Uninstaller 是 HiBitSoft 出品的免费卸载工具（第三方软件，不是 YCBox 的一部分，YCBox 不附带它）。\n\n" +
                          "要从它的官网 " + HiBitTool.Host + " 下载便携版（约 6 MB）吗？\n" +
                          "下载后保存在 " + HiBitTool.ToolDir + "，以后直接打开。";
                if (MessageBox.Show(ask, "下载 HiBit Uninstaller", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                    return;
                _hiBitBusy = true;
                HiBitText = "正在下载…";
                CommandManager.InvalidateRequerySuggested();
                try
                {
                    var version = await HiBitTool.DownloadAsync(new Progress<int>(p => HiBitText = "正在下载 " + p + "%"));
                    StatusText = "已下载 HiBit Uninstaller " + version + "。";
                }
                catch (Exception ex)
                {
                    NoticeText = "没能下载 HiBit Uninstaller：" + Describe(ex) + "\n可以稍后再试，或者自己到 https://" + HiBitTool.Host + "/Uninstaller.html 下载。";
                    return;
                }
                finally
                {
                    _hiBitBusy = false;
                    HiBitText = HiBitIdleText;
                    OnPropertyChanged(nameof(HiBitToolTip));
                    CommandManager.InvalidateRequerySuggested();
                }
            }

            Process process;
            try
            {
                process = HiBitTool.Start();
            }
            catch (Exception ex)
            {
                NoticeText = "打不开 HiBit Uninstaller：" + ex.Message;
                return;
            }

            // 用它卸载过软件后，这里的列表就旧了：它关掉后重新读取
            if (process == null)
                return;
            HiBitText = "HiBit 运行中";
            try
            {
                await Task.Run(() => process.WaitForExit());
            }
            catch (Exception)
            {
                return;
            }
            finally
            {
                HiBitText = HiBitIdleText;
            }
            if (_phase == UninstallPhase.List)
                await StartLoad();
        }

        private static string Describe(Exception ex)
        {
            while (ex is AggregateException && ex.InnerException != null)
                ex = ex.InnerException;
            if (ex is TaskCanceledException)
                return "连接超时。";
            if (ex is System.Net.Http.HttpRequestException && ex.InnerException != null)
                return "连不上官网（" + ex.InnerException.Message + "）";
            return ex.Message;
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

        internal void ShowListPreview(IEnumerable<InstalledApp> apps)
        {
            FillApps(apps.Select(a => new InstalledAppViewModel(this, a, ShellIcons.ForProgram(a.IconFile))));
            StatusText = "软件自己登记的大小合计 38.6 GB（不含用户数据）。";
        }

        internal void ShowWaitingPreview(InstalledApp app, bool stillRegistered)
        {
            Current = Apps.FirstOrDefault(a => a.App == app) ?? new InstalledAppViewModel(this, app, ShellIcons.ForProgram(null));
            StillRegistered = stillRegistered;
            WaitText = stillRegistered
                ? "卸载程序的窗口关了，但“" + CurrentName + "”还登记在系统里。\n有的卸载程序会在后台继续运行，请稍等；如果你取消了卸载，选“卸载没有完成”。"
                : "请在卸载程序的窗口里完成卸载。它关闭后，YCBox 会自动扫描残留。";
            _waitToken++;
            Phase = UninstallPhase.Waiting;
        }

        internal void ShowLeftoversPreview(InstalledApp app, IEnumerable<Leftover> items)
        {
            Current = Apps.FirstOrDefault(a => a.App == app) ?? new InstalledAppViewModel(this, app, ShellIcons.ForProgram(null));
            Leftovers.Clear();
            foreach (var item in items)
                Leftovers.Add(new LeftoverViewModel(this, item));
            OnLeftoverSelectionChanged();
            OnPropertyChanged(nameof(LeftoverTitle));
            OnPropertyChanged(nameof(LeftoverSummary));
            Phase = UninstallPhase.Leftovers;
        }

        internal void ShowVendorPreview(Dictionary<InstalledApp, VendorMatch> matches)
        {
            foreach (var row in Apps)
                row.Vendor = matches.TryGetValue(row.App, out var m) ? m : null;
        }

        internal void ShowSuggestPreview(InstalledApp app, BlockVendor vendor)
        {
            Current = Apps.FirstOrDefault(a => a.App == app) ?? Current;
            _suggestVendor = vendor;
            BlockSuggestText = vendor == null ? null
                : "“" + CurrentName + "”是" + vendor.Name + "的软件。拦截" + vendor.Name + "的证书，它的安装程序就拿不到管理员权限，没法被悄悄装回来。";
            CommandManager.InvalidateRequerySuggested();
        }

        internal void ShowDonePreview(string title, string text, string backup)
        {
            DoneTitle = title;
            DoneText = text;
            _backupPath = backup;
            OnPropertyChanged(nameof(HasBackup));
            Phase = UninstallPhase.Done;
        }
    }
}
