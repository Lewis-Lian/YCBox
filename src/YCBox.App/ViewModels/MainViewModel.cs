using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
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
            UpdateRulesCommand = new AsyncCommand(UpdateRulesAsync, () => !IsBusy);
            SelectAllCommand = new AsyncCommand(() => SetVisibleSelection(true), () => !IsBusy && HasItems);
            SelectNoneCommand = new AsyncCommand(() => SetVisibleSelection(false), () => !IsBusy && HasItems);

            StatusText = "扫描只读取文件信息，不会删除任何东西。";
            DriveName = SystemDriveRoot().TrimEnd('\\', ':') + " 盘";
            RefreshDrive();
            RefreshRuleInfo();
        }

        public ObservableCollection<CleanupItemViewModel> Items { get; } = new ObservableCollection<CleanupItemViewModel>();
        public ObservableCollection<CategoryViewModel> Categories { get; } = new ObservableCollection<CategoryViewModel>();
        public ICollectionView ItemsView { get; }
        public AsyncCommand ScanCommand { get; }
        public AsyncCommand CleanCommand { get; }
        public AsyncCommand UpdateRulesCommand { get; }
        public AsyncCommand SelectAllCommand { get; }
        public AsyncCommand SelectNoneCommand { get; }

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
                OnPropertyChanged(nameof(ShowList));
                OnPropertyChanged(nameof(ShowAllClean));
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
        public bool ShowList => (Phase == Phase.Results || Phase == Phase.Done) && HasItems;
        public bool HasItems => Items.Count > 0;
        public bool ShowAllClean => Phase == Phase.Done && !HasItems;
        public string ScanButtonText => Phase == Phase.Idle ? "开始扫描" : "重新扫描";
        public string WorkingTitle => Phase == Phase.Cleaning ? "正在清理" : "正在扫描";

        // ---- 系统盘“账户” ----

        public string DriveName { get; }
        public string FreeText => ScanResult.FormatBytes(_driveFree);
        public string TotalText => ScanResult.FormatBytes(_driveTotal);
        public string UsedText => ScanResult.FormatBytes(Math.Max(0, _driveTotal - _driveFree));
        public string AfterCleanText => ScanResult.FormatBytes(_driveFree + SelectedBytes);
        public bool ShowAfterClean => SelectedBytes > 0 && !IsDone;

        /// <summary>容量条三段：已用（不含本次可释放）、本次可释放、可用。</summary>
        public double BarUsed => _driveTotal <= 0 ? 1 : Math.Max(0, _driveTotal - _driveFree - SelectedBytes) / (double)_driveTotal;
        public double BarReclaim => _driveTotal <= 0 ? 0 : Math.Min(SelectedBytes, Math.Max(0, _driveTotal - _driveFree)) / (double)_driveTotal;
        public double BarFree => _driveTotal <= 0 ? 0 : _driveFree / (double)_driveTotal;

        public string FreedText => ScanResult.FormatBytes(_freedBytes);
        public string FreeBeforeText => ScanResult.FormatBytes(_freeBeforeClean);
        /// <summary>清理完成后，账户头显示“清理前 → 现在”。</summary>
        public bool ShowGain => IsDone;
        public string StampDate => DateTime.Now.ToString("yyyy.MM.dd");

        // ---- 选择 ----

        public CategoryViewModel SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (SetProperty(ref _selectedCategory, value ?? _all))
                    ItemsView.Refresh();
            }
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

        private void RefreshDrive()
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
            ItemsView.Refresh();
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ShowList));
            OnPropertyChanged(nameof(ShowAllClean));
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

        private async Task ScanAsync()
        {
            Phase = Phase.Scanning;
            NoticeText = null;
            try
            {
                foreach (var old in Items)
                    old.PropertyChanged -= OnItemChanged;
                Items.Clear();
                RebuildCategories();
                RaiseSelectionChanged();

                var progress = new Progress<string>(text => StatusText = text);
                var results = await _engine.ScanAsync(progress);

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
                    : string.Format("发现 {0} 项，共 {1}。安全的项目已勾选；标着“注意”的请看说明再决定。",
                        Items.Count, ScanResult.FormatBytes(Items.Sum(i => i.Bytes)));
            }
            catch (Exception ex)
            {
                Phase = Items.Count == 0 ? Phase.Idle : Phase.Results;
                StatusText = "扫描没有完成。";
                NoticeText = "扫描没有完成：" + ex.Message + "。请重新扫描；如果反复出现，请把这段话反馈给我们。";
            }
        }

        private async Task CleanAsync()
        {
            var selected = Items.Where(i => i.IsSelected).ToList();
            var warned = selected.Where(i => i.HasWarning).Select(i => i.FullName + "：" + i.Warning).ToList();

            var message = "将清理选中的 " + selected.Count + " 项，约 " + SelectedSizeText + "。\n删除后无法恢复，建议先关闭正在运行的软件。";
            if (warned.Count > 0)
                message += "\n\n以下项目有风险提示：\n· " + string.Join("\n· ", warned);

            if (MessageBox.Show(message, "确认清理", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                return;

            _freeBeforeClean = _driveFree;
            OnPropertyChanged(nameof(FreeBeforeText));
            NoticeText = null;
            Phase = Phase.Cleaning;
            try
            {
                var progress = new Progress<string>(text => StatusText = text);
                var summary = await _engine.CleanAsync(selected.Select(i => i.Item), progress);

                foreach (var item in selected)
                {
                    item.PropertyChanged -= OnItemChanged;
                    Items.Remove(item);
                }

                _freedBytes = summary.FreedBytes;
                OnPropertyChanged(nameof(FreedText));
                RefreshDrive();
                RebuildCategories();
                Phase = Phase.Done;
                OnPropertyChanged(nameof(ShowList));
                OnPropertyChanged(nameof(SelectedCount));
                OnPropertyChanged(nameof(SelectedBytes));
                OnPropertyChanged(nameof(SelectedSizeText));
                RaiseBalanceChanged();

                StatusText = "已释放 " + FreedText + "。正在使用的文件已自动跳过，关闭相关软件后可以再扫一次。";
                if (summary.Errors.Count > 0)
                    MessageBox.Show("有 " + summary.Errors.Count + " 个项目没有清理成功，通常是文件正在被使用：\n\n" + string.Join("\n", summary.Errors.Take(10)),
                        "部分项目已跳过", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Phase = Phase.Results;
                StatusText = "清理中断。";
                NoticeText = "清理中断：" + ex.Message + "。已删除的文件不会恢复，可以重新扫描查看剩余项目。";
            }
        }

/// <summary>仅供 --capture 截图模式使用：直接摆出某个界面状态（示例数据，不扫描、不删除）。</summary>
        internal void ShowPreview(Phase phase, System.Collections.Generic.IEnumerable<CleanupItem> items, long driveTotal, long driveFree,
            long freeBefore, long freed, string status, string notice, bool updating)
        {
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
            SetUpdating(updating);
        }

                private void SetUpdating(bool value)
        {
            _isUpdating = value;
            OnPropertyChanged(nameof(IsBusy));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            OnPropertyChanged(nameof(UpdateButtonText));
        }

        private async Task UpdateRulesAsync()
        {
            SetUpdating(true);
            NoticeText = null;
            try
            {
                StatusText = "正在从 GitHub 下载最新规则库…";
                var result = await RuleUpdater.UpdateWinapp2Async();
                RefreshRuleInfo();
                StatusText = "规则库已更新到 " + result.Version + "，共 " + result.EntryCount.ToString("N0") + " 条规则。重新扫描后生效。";
            }
            catch (Exception ex)
            {
                StatusText = "规则库没有更新，继续使用当前版本。";
                NoticeText = "规则库没有更新，继续使用当前版本（" + ex.Message + "）。请检查网络后再试。";
            }
            finally
            {
                SetUpdating(false);
            }
        }
    }
}
