using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using RogueCleanerV2;
using YCBox.App.Infrastructure;

namespace YCBox.App.ViewModels
{
    public enum RoguePhase
    {
        Idle,
        Scanning,
        Results,
        Cleaning,
    }

    /// <summary>扫描结果的一行（包一层上游的 Finding）。</summary>
    public sealed class FindingRowViewModel : ObservableObject
    {
        private readonly RogueViewModel _owner;
        private ImageSource _icon;

        internal FindingRowViewModel(RogueViewModel owner, Finding finding)
        {
            _owner = owner;
            Finding = finding;
        }

        internal Finding Finding { get; }

        public bool CanCheck => Finding.CanClean;

        public bool IsChecked
        {
            get => Finding.Selected;
            set
            {
                if (!Finding.CanClean || Finding.Selected == value)
                    return;
                Finding.Selected = value;
                OnPropertyChanged();
                _owner.OnSelectionChanged();
            }
        }

        public string Title => string.IsNullOrWhiteSpace(Finding.CompactTitle) ? Finding.UserVisibleName : Finding.CompactTitle;

        public string SoftwareText
        {
            get
            {
                var name = string.IsNullOrWhiteSpace(Finding.SoftwareName) ? "正在识别…" : Finding.SoftwareName;
                var vendor = Finding.Vendor;
                return string.IsNullOrWhiteSpace(vendor) || name.IndexOf(vendor, StringComparison.OrdinalIgnoreCase) >= 0 ? name : name + " · " + vendor;
            }
        }

        public string LocationText => Finding.CompactLocation;
        public string ImpactText => Finding.CompactImpact;
        public string ActionShort => Finding.CompactAction;

        /// <summary>高 / 中 / 低 / 仅提示。</summary>
        public string RiskText => Finding.RiskDisplay;

        public string RiskLabel => Finding.CanClean ? Finding.Risk + "风险" : "仅提示";

        public bool IsHigh => Finding.CanClean && Finding.Risk == "高";
        public bool IsMedium => Finding.CanClean && Finding.Risk == "中";
        public bool IsLow => Finding.CanClean && Finding.Risk == "低";
        public bool IsReportOnly => !Finding.CanClean;

        public ImageSource Icon
        {
            get => _icon;
            private set => SetProperty(ref _icon, value);
        }

        public string ToolTip
        {
            get
            {
                var text = new StringBuilder();
                text.AppendLine(Finding.UserVisibleName);
                if (!string.IsNullOrWhiteSpace(Finding.UserImpact))
                    text.AppendLine("影响：" + Finding.UserImpact);
                text.AppendLine("处理方式：" + Finding.ActionText);
                text.AppendLine(Finding.SelectionHint);
                if (!string.IsNullOrWhiteSpace(Finding.IdentityExplanation))
                    text.AppendLine("来源：" + Finding.IdentityExplanation);
                if (!string.IsNullOrWhiteSpace(Finding.TechnicalLocation))
                    text.AppendLine("位置：" + Finding.TechnicalLocation);
                if (!string.IsNullOrWhiteSpace(Finding.Evidence))
                    text.Append("证据：" + Shorten(Finding.Evidence, 300));
                return text.ToString().TrimEnd();
            }
        }

        internal void RefreshPresentation()
        {
            Icon = RogueStore.ToImageSource(Finding.SoftwareIcon);
            OnPropertyChanged(nameof(SoftwareText));
            OnPropertyChanged(nameof(ToolTip));
        }

        internal void RefreshChecked() => OnPropertyChanged(nameof(IsChecked));

        internal static string Shorten(string text, int max) =>
            string.IsNullOrEmpty(text) || text.Length <= max ? text : text.Substring(0, max) + "…";
    }

    /// <summary>恢复中心里的一个批次。</summary>
    public sealed class RecoveryBatchViewModel
    {
        internal RecoveryBatchViewModel(CleanupBatch batch)
        {
            Batch = batch;
            var results = batch.Results ?? new List<CleanupResult>();
            var done = results.Count(r => r.Status == "Done");
            var failed = results.Count(r => r.Status == "Failed" || r.Status == "RestoreFailed");
            var launched = results.Count(r => r.Status == "Launched");
            Title = FormatTime(batch.CreatedAt, batch.Id);
            Summary = "共 " + results.Count + " 项，成功 " + done + (launched > 0 ? "，弹出卸载器 " + launched : "") + (failed > 0 ? "，失败 " + failed : "");
            Results = results.Select(r => new RecoveryResultViewModel(r)).ToList();
        }

        internal CleanupBatch Batch { get; }
        public string Title { get; }
        public string Summary { get; }
        public IReadOnlyList<RecoveryResultViewModel> Results { get; }

        private static string FormatTime(string createdAt, string id) =>
            DateTime.TryParse(createdAt, out var when) ? when.ToString("yyyy-MM-dd HH:mm:ss") : (createdAt ?? id);
    }

    public sealed class RecoveryResultViewModel
    {
        internal RecoveryResultViewModel(CleanupResult result)
        {
            Title = ChineseDisplayText.ContextMenuName(result.Title);
            if (string.IsNullOrWhiteSpace(Title))
                Title = result.Title;
            StatusText = ChineseDisplayText.CleanupStatus(result.Status);
            IsFailed = result.Status == "Failed" || result.Status == "RestoreFailed";
            Detail = string.Join(" · ", new[] { result.Vendor, result.Category }.Where(s => !string.IsNullOrWhiteSpace(s)));
            ToolTip = string.Join("\n", new[] { result.Message, result.TechnicalLocation }.Where(s => !string.IsNullOrWhiteSpace(s)));
        }

        public string Title { get; }
        public string StatusText { get; }
        public bool IsFailed { get; }
        public string Detail { get; }
        public string ToolTip { get; }
    }

    /// <summary>
    /// “流氓软件”页：调用流氓软件克星（RogueCleaner，MIT）扫描右键菜单、开机启动、服务、计划任务、浏览器插件、文件关联和捆绑组件，
    /// 勾选后先备份再处理，处理后自动复扫；恢复中心可按批次还原。
    /// </summary>
    public sealed class RogueViewModel : ObservableObject
    {
        public const string FilterAll = "全部";
        public const string FilterStartup = "启动项";
        public const string FilterContext = "右键";
        public const string FilterDiagnose = "诊断";

        private RoguePhase _phase = RoguePhase.Idle;
        private string _statusText = "扫描只读取注册表、服务和计划任务，不会改动任何东西。";
        private string _stageText;
        private string _filter = FilterAll;
        private bool _showRecovery;
        private RecoveryBatchViewModel _selectedBatch;
        private bool _recoveryBusy;
        private string _recoveryStatus;
        private int _generation;

        public RogueViewModel()
        {
            ItemsView = CollectionViewSource.GetDefaultView(Items);
            ItemsView.Filter = o => Matches(((FindingRowViewModel)o).Finding, _filter);

            ScanCommand = new AsyncCommand(ScanAsync, () => !IsBusy && !Rules.IsUpdating);
            Rules.Updated += (_, __) =>
            {
                if (_phase == RoguePhase.Results && Items.Count > 0)
                    StatusText = "规则已更新，点“重新扫描”用新规则再查一遍。";
            };
            CleanCommand = new AsyncCommand(CleanAsync, () => !IsBusy && SelectedCount > 0);
            SelectCleanableCommand = new RelayCommand(_ => SetAll(f => f.BulkSelectable), _ => !IsBusy && Items.Count > 0);
            SelectLowCommand = new RelayCommand(_ => SetAll(f => f.BulkSelectable && f.Risk == "低"), _ => !IsBusy && Items.Count > 0);
            SelectNoneCommand = new RelayCommand(_ => SetAll(f => false), _ => !IsBusy && Items.Count > 0);
            OpenReportsCommand = new RelayCommand(_ => OpenFolder(RogueStore.Store.Reports));

            OpenRecoveryCommand = new AsyncCommand(OpenRecoveryAsync, () => !IsBusy);
            CloseRecoveryCommand = new RelayCommand(_ => ShowRecovery = false, _ => !_recoveryBusy);
            RestoreBatchCommand = new AsyncCommand(RestoreBatchAsync, () => !_recoveryBusy && SelectedBatch != null && SelectedBatch.Results.Count > 0);
            DeleteBatchCommand = new AsyncCommand(DeleteBatchAsync, () => !_recoveryBusy && SelectedBatch != null);
            CleanupOldCommand = new AsyncCommand(CleanupOldAsync, () => !_recoveryBusy && Batches.Count > 0);
            OpenBackupsCommand = new RelayCommand(_ => OpenFolder(SelectedBatch?.Batch.Path ?? RogueStore.Store.Backups));
        }

        public ObservableCollection<FindingRowViewModel> Items { get; } = new ObservableCollection<FindingRowViewModel>();
        public ICollectionView ItemsView { get; }
        public ObservableCollection<RecoveryBatchViewModel> Batches { get; } = new ObservableCollection<RecoveryBatchViewModel>();

        /// <summary>厂商规则（和右键菜单页共用）。</summary>
        public RogueRulesViewModel Rules => RogueRulesViewModel.Shared;

        public ICommand ScanCommand { get; }
        public ICommand CleanCommand { get; }
        public ICommand SelectCleanableCommand { get; }
        public ICommand SelectLowCommand { get; }
        public ICommand SelectNoneCommand { get; }
        public ICommand OpenReportsCommand { get; }
        public ICommand OpenRecoveryCommand { get; }
        public ICommand CloseRecoveryCommand { get; }
        public ICommand RestoreBatchCommand { get; }
        public ICommand DeleteBatchCommand { get; }
        public ICommand CleanupOldCommand { get; }
        public ICommand OpenBackupsCommand { get; }

        public RoguePhase Phase
        {
            get => _phase;
            private set
            {
                if (!SetProperty(ref _phase, value))
                    return;
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(ShowIdle));
                OnPropertyChanged(nameof(ShowProgress));
                OnPropertyChanged(nameof(ShowResults));
                OnPropertyChanged(nameof(ShowEmpty));
                OnPropertyChanged(nameof(ShowFooter));
                OnPropertyChanged(nameof(ProgressTitle));
                OnPropertyChanged(nameof(ScanButtonText));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsBusy => _phase == RoguePhase.Scanning || _phase == RoguePhase.Cleaning;
        public bool ShowIdle => _phase == RoguePhase.Idle && !_showRecovery;
        public bool ShowProgress => IsBusy && !_showRecovery;
        public bool ShowResults => _phase == RoguePhase.Results && Items.Count > 0 && !_showRecovery;
        public bool ShowEmpty => _phase == RoguePhase.Results && Items.Count == 0 && !_showRecovery;
        public bool ShowFooter => ShowResults;

        public string ProgressTitle => _phase == RoguePhase.Cleaning ? "正在处理：先备份，再动手，最后复核" : "正在扫描流氓软件的痕迹";
        public string ScanButtonText => _phase == RoguePhase.Idle ? "开始扫描" : "重新扫描";

        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        public string StageText
        {
            get => _stageText;
            private set => SetProperty(ref _stageText, value);
        }

        // ---- 分类 ----

        public string Filter
        {
            get => _filter;
            set
            {
                if (!SetProperty(ref _filter, value ?? FilterAll))
                    return;
                ItemsView.Refresh();
                OnPropertyChanged(nameof(IsFilterAll));
                OnPropertyChanged(nameof(IsFilterStartup));
                OnPropertyChanged(nameof(IsFilterContext));
                OnPropertyChanged(nameof(IsFilterDiagnose));
            }
        }

        /// <summary>分类页签：0 全部，1 启动项，2 右键与文件关联，3 组件诊断。</summary>
        public int FilterIndex
        {
            get => _filter == FilterStartup ? 1 : _filter == FilterContext ? 2 : _filter == FilterDiagnose ? 3 : 0;
            set
            {
                Filter = value == 1 ? FilterStartup : value == 2 ? FilterContext : value == 3 ? FilterDiagnose : FilterAll;
                OnPropertyChanged();
            }
        }

        public bool IsFilterAll { get => _filter == FilterAll; set { if (value) Filter = FilterAll; } }
        public bool IsFilterStartup { get => _filter == FilterStartup; set { if (value) Filter = FilterStartup; } }
        public bool IsFilterContext { get => _filter == FilterContext; set { if (value) Filter = FilterContext; } }
        public bool IsFilterDiagnose { get => _filter == FilterDiagnose; set { if (value) Filter = FilterDiagnose; } }

        public string AllTabText => "全部 " + Items.Count;
        public string StartupTabText => "启动项 " + Items.Count(r => Matches(r.Finding, FilterStartup));
        public string ContextTabText => "右键与文件关联 " + Items.Count(r => Matches(r.Finding, FilterContext));
        public string DiagnoseTabText => "组件诊断 " + Items.Count(r => Matches(r.Finding, FilterDiagnose));

        /// <summary>和上游 MainForm.CategoryMatches 一致。</summary>
        internal static bool Matches(Finding finding, string filter)
        {
            if (finding == null || string.IsNullOrEmpty(filter) || filter == FilterAll)
                return true;
            var category = finding.Category ?? string.Empty;
            if (filter == FilterStartup)
                return ContainsAny(category, "启动", "后台服务", "计划任务", "定时拉起");
            if (filter == FilterContext)
                return ContainsAny(category, "右键", "资源管理器", "文件关联", "打开方式", "此电脑");
            if (filter == FilterDiagnose)
                return ContainsAny(category, "弹窗", "捆绑", "守护", "正在运行", "浏览器插件", "卸载入口");
            return true;
        }

        private static bool ContainsAny(string value, params string[] needles) =>
            needles.Any(n => value.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);

        // ---- 汇总 ----

        public int SelectedCount => Items.Count(r => r.Finding.Selected && r.Finding.CanClean);

        public string SummaryText
        {
            get
            {
                var high = Items.Count(r => r.IsHigh);
                var medium = Items.Count(r => r.IsMedium);
                var low = Items.Count(r => r.IsLow);
                var reportOnly = Items.Count(r => r.IsReportOnly);
                return "共 " + Items.Count + " 项 · 可清理 " + (high + medium + low) + "（高 " + high + " / 中 " + medium + " / 低 " + low + "）· 仅提示 " + reportOnly;
            }
        }

        public string SelectedText => "已选 " + SelectedCount + " 项";

        public string SelectedDetail
        {
            get
            {
                var selected = Items.Where(r => r.Finding.Selected && r.Finding.CanClean).ToList();
                if (selected.Count == 0)
                    return "勾选要处理的项目。“仅提示”的项目不能勾选。";
                var high = selected.Count(r => r.IsHigh);
                return "其中高风险 " + high + " 项。处理前会先备份，可以在恢复中心还原。";
            }
        }

        internal void OnSelectionChanged()
        {
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(SelectedText));
            OnPropertyChanged(nameof(SelectedDetail));
            CommandManager.InvalidateRequerySuggested();
        }

        private void OnItemsChanged()
        {
            ItemsView.Refresh();
            OnPropertyChanged(nameof(ShowResults));
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(ShowFooter));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(AllTabText));
            OnPropertyChanged(nameof(StartupTabText));
            OnPropertyChanged(nameof(ContextTabText));
            OnPropertyChanged(nameof(DiagnoseTabText));
            OnSelectionChanged();
        }

        private void SetAll(Func<Finding, bool> rule)
        {
            foreach (var row in Items)
            {
                row.Finding.Selected = row.Finding.CanClean && rule(row.Finding);
                row.RefreshChecked();
            }
            OnSelectionChanged();
        }

        // ---- 快速开始 ----

        /// <summary>快速开始默认勾选的项目：低风险、而且可以批量处理（不是打开卸载器的）。和上游“选低风险”一致。</summary>
        internal static bool IsQuickStartSafe(Finding finding) => finding.BulkSelectable && finding.Risk == "低";

        /// <summary>上一次处理完成了几项；还没处理过或者用户取消了是 -1。</summary>
        internal int LastCleanedCount { get; private set; } = -1;

        /// <summary>快速开始：扫描完只勾选低风险项目。</summary>
        internal async Task ScanForQuickStartAsync()
        {
            if (IsBusy)
                return;
            await ScanAsync();
            SetAll(IsQuickStartSafe);
        }

        /// <summary>快速开始：只处理勾选的低风险项目。用户在流氓软件页勾过的中、高风险项目这里不碰。</summary>
        internal Task CleanForQuickStartAsync()
        {
            if (IsBusy)
                return Task.CompletedTask;
            foreach (var row in Items)
            {
                if (row.Finding.Selected && !IsQuickStartSafe(row.Finding))
                {
                    row.Finding.Selected = false;
                    row.RefreshChecked();
                }
            }
            OnSelectionChanged();
            return SelectedCount == 0 ? Task.CompletedTask : CleanAsync();
        }

        // ---- 扫描 ----

        private sealed class StageSink : IProgressSink
        {
            private readonly Action<string> _stage;
            public StageSink(Action<string> stage) { _stage = stage; }
            public void Stage(string text) => _stage(text);
            public void Finding(Finding finding) { }
        }

        private async Task ScanAsync()
        {
            Phase = RoguePhase.Scanning;
            StageText = "准备扫描…";
            var watch = Stopwatch.StartNew();
            try
            {
                var dispatcher = Application.Current.Dispatcher;
                var sink = new StageSink(text => dispatcher.BeginInvoke(new Action(() => StageText = text)));
                var (findings, warnings) = await Task.Run(() =>
                {
                    YCBox.Core.Rogue.RogueRules.EnsureLoaded();
                    var engine = new ScannerEngine();
                    var result = engine.ScanAll(sink);
                    return (result, engine.Warnings);
                });
                Fill(findings);
                StatusText = "扫描完成，用时 " + watch.Elapsed.TotalSeconds.ToString("0.0") + " 秒，发现 " + findings.Count + " 项" +
                             (warnings.Count > 0 ? "；" + warnings.Count + " 个受保护的位置读不了" : "") + "。";
            }
            catch (Exception ex)
            {
                Logger.Error("扫描失败", ex);
                Fill(new List<Finding>());
                StatusText = "扫描失败：" + ex.Message;
            }
            Phase = RoguePhase.Results;
        }

        private void Fill(List<Finding> findings)
        {
            UserWhitelistStore.Apply(RogueStore.Store, findings);
            var generation = ++_generation;
            Items.Clear();
            foreach (var finding in findings)
                Items.Add(new FindingRowViewModel(this, finding));
            OnItemsChanged();

            // 软件名和图标识别较慢，放到后台逐个补上
            var rows = Items.ToList();
            var dispatcher = Application.Current.Dispatcher;
            Task.Run(() =>
            {
                foreach (var row in rows)
                {
                    if (generation != _generation)
                        return;
                    try
                    {
                        row.Finding.ApplyPresentation(SoftwarePresentationResolver.Resolve(row.Finding.PresentationEvidence()));
                    }
                    catch (Exception)
                    {
                    }
                    dispatcher.BeginInvoke(new Action(row.RefreshPresentation));
                }
            });
        }

        // ---- 处理 ----

        private async Task CleanAsync()
        {
            var selected = Items.Where(r => r.Finding.Selected && r.Finding.CanClean).Select(r => r.Finding).ToList();
            if (selected.Count == 0)
                return;
            var high = selected.Count(f => f.Risk == "高");
            var uninstallers = selected.Count(f => f.ActionKind == "InvokeUninstaller");
            var ask = "准备处理 " + selected.Count + " 项，其中高风险 " + high + " 项。\n\n" +
                      (uninstallers > 0 ? "其中 " + uninstallers + " 项会打开这个附带产品自己的卸载器，由你在卸载器里确认；不会卸载主程序。\n\n" : "") +
                      "会先备份、再处理、最后复核并重新扫描。处理后可以在“恢复中心”还原。继续吗？";
            LastCleanedCount = -1;
            if (MessageBox.Show(ask, "确认处理", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            Phase = RoguePhase.Cleaning;
            StageText = "正在备份并处理 " + selected.Count + " 项…";
            try
            {
                var store = RogueStore.Store;
                var dispatcher = Application.Current.Dispatcher;
                var sink = new StageSink(text => dispatcher.BeginInvoke(new Action(() => StageText = "复扫：" + text)));
                var (batch, refreshed) = await Task.Run(() =>
                {
                    var result = new CleanerEngine(store).Clean(selected);
                    var rescan = new ScannerEngine().ScanAll(sink);
                    return (result, rescan);
                });
                Fill(refreshed);
                var results = batch.Results ?? new List<CleanupResult>();
                var done = results.Count(r => r.Status == "Done");
                var launched = results.Count(r => r.Status == "Launched");
                var failed = results.Count(r => r.Status == "Failed" || r.Status == "RestoreFailed");
                LastCleanedCount = done + launched;
                StatusText = "已处理 " + done + " 项" + (launched > 0 ? "，打开了 " + launched + " 个卸载器" : "") +
                             (failed > 0 ? "，" + failed + " 项没有成功（复扫后仍在列表里）" : "") + "。已自动重新扫描，可在恢复中心还原。";
            }
            catch (Exception ex)
            {
                Logger.Error("清理失败", ex);
                StatusText = "处理失败：" + ex.Message;
                MessageBox.Show(ex.Message, "处理失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            Phase = RoguePhase.Results;
        }

        // ---- 恢复中心 ----

        public bool ShowRecovery
        {
            get => _showRecovery;
            set
            {
                if (!SetProperty(ref _showRecovery, value))
                    return;
                OnPropertyChanged(nameof(ShowIdle));
                OnPropertyChanged(nameof(ShowProgress));
                OnPropertyChanged(nameof(ShowResults));
                OnPropertyChanged(nameof(ShowEmpty));
                OnPropertyChanged(nameof(ShowFooter));
                OnPropertyChanged(nameof(ShowMain));
                OnPropertyChanged(nameof(PageTitle));
            }
        }

        public bool ShowMain => !_showRecovery;

        public string PageTitle => _showRecovery ? "恢复中心" : "流氓软件";

        public RecoveryBatchViewModel SelectedBatch
        {
            get => _selectedBatch;
            set
            {
                if (!SetProperty(ref _selectedBatch, value))
                    return;
                OnPropertyChanged(nameof(HasBatches));
                OnPropertyChanged(nameof(BatchHeader));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool HasBatches => Batches.Count > 0;
        public bool NoBatches => Batches.Count == 0;

        public string BatchHeader => SelectedBatch == null ? "" : "批次 " + SelectedBatch.Title + " · " + SelectedBatch.Summary;

        public string RecoveryStatus
        {
            get => _recoveryStatus;
            private set => SetProperty(ref _recoveryStatus, value);
        }

        /// <summary>右键菜单页也用这个入口打开恢复中心。</summary>
        public async Task OpenRecoveryAsync()
        {
            ShowRecovery = true;
            RecoveryStatus = "每次清理、右键菜单的显示/隐藏/删除都会生成一个批次。恢复成功的批次会自动删除。";
            await ReloadBatchesAsync(null);
        }

        private async Task ReloadBatchesAsync(string keepId)
        {
            List<CleanupBatch> batches;
            try
            {
                batches = await Task.Run(() => new CleanerEngine(RogueStore.Store).LoadBatches());
            }
            catch (Exception ex)
            {
                batches = new List<CleanupBatch>();
                RecoveryStatus = "读取恢复记录失败：" + ex.Message;
            }
            Batches.Clear();
            foreach (var batch in batches)
                Batches.Add(new RecoveryBatchViewModel(batch));
            SelectedBatch = Batches.FirstOrDefault(b => b.Batch.Id == keepId) ?? Batches.FirstOrDefault();
            OnPropertyChanged(nameof(HasBatches));
            OnPropertyChanged(nameof(NoBatches));
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task RunRecovery(Func<Task> action)
        {
            _recoveryBusy = true;
            CommandManager.InvalidateRequerySuggested();
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Logger.Error("恢复中心操作失败", ex);
                RecoveryStatus = "操作失败：" + ex.Message;
            }
            finally
            {
                _recoveryBusy = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private Task RestoreBatchAsync() => RunRecovery(async () =>
        {
            var batch = SelectedBatch?.Batch;
            if (batch == null)
                return;
            if (MessageBox.Show("恢复这个批次（" + SelectedBatch.Title + "）？\n\n会导入备份的注册表、把隔离的文件移回原处，并还原服务和计划任务的状态。",
                    "确认恢复", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            var store = RogueStore.Store;
            var result = await Task.Run(() =>
            {
                var cleaner = new CleanerEngine(store);
                var r = cleaner.RestoreBatch(batch);
                if (r.AllSucceeded)
                    cleaner.DeleteBatchRecord(batch);
                else
                    cleaner.RewriteBatchManifest(batch);
                return r;
            });
            await ReloadBatchesAsync(result.AllSucceeded ? null : batch.Id);
            RecoveryStatus = result.AllSucceeded
                ? "已恢复 " + result.Succeeded + " 项，这个批次的记录已删除。建议重新扫描确认。"
                : "恢复成功 " + result.Succeeded + " 项，失败 " + result.Failed + " 项（失败的保留在批次里，可以再试）。" +
                  string.Join("；", result.Messages.Take(3));
        });

        private Task DeleteBatchAsync() => RunRecovery(async () =>
        {
            var batch = SelectedBatch?.Batch;
            if (batch == null)
                return;
            var store = RogueStore.Store;
            var size = await Task.Run(() => new CleanerEngine(store).GetBatchStorageBytes(batch));
            if (MessageBox.Show("永久删除这个恢复批次（" + SelectedBatch.Title + "，占用 " + FormatBytes(size) + "）？\n\n删除后不能再用它恢复。",
                    "删除恢复记录", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            await Task.Run(() => new CleanerEngine(store).DeleteBatchRecord(batch));
            await ReloadBatchesAsync(null);
            RecoveryStatus = "已删除这个恢复批次。";
        });

        private Task CleanupOldAsync() => RunRecovery(async () =>
        {
            var store = RogueStore.Store;
            var all = Batches.Select(b => b.Batch).ToList();
            var (candidates, bytes) = await Task.Run(() =>
            {
                var cleaner = new CleanerEngine(store);
                var old = cleaner.FindOldBatchRecords(all, DateTime.Now, 20, 30);
                return (old, old.Sum(b => cleaner.GetBatchStorageBytes(b)));
            });
            if (candidates.Count == 0)
            {
                RecoveryStatus = "没有需要清理的旧记录：最近 30 天的记录全部保留，并且始终保留最新 20 个批次。";
                return;
            }
            if (MessageBox.Show("永久删除 " + candidates.Count + " 个旧恢复批次，释放 " + FormatBytes(bytes) + "？\n\n最近 30 天的记录全部保留，并且始终保留最新 20 个批次。",
                    "清理旧记录", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            var failed = await Task.Run(() =>
            {
                var cleaner = new CleanerEngine(store);
                var errors = 0;
                foreach (var batch in candidates)
                {
                    try
                    {
                        cleaner.DeleteBatchRecord(batch);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error("清理旧恢复记录失败：" + batch.Id, ex);
                        errors++;
                    }
                }
                return errors;
            });
            await ReloadBatchesAsync(SelectedBatch?.Batch.Id);
            RecoveryStatus = "已删除 " + (candidates.Count - failed) + " 个旧批次" + (failed > 0 ? "，" + failed + " 个没删掉" : "") + "。";
        });

        private static string FormatBytes(long bytes) =>
            bytes < 1024 * 1024 ? (bytes / 1024.0).ToString("0.0") + " KB" : (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";

        private static void OpenFolder(string path)
        {
            try
            {
                System.IO.Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception)
            {
            }
        }

        // ---- 截图模式 ----

        internal void ShowPreview(RoguePhase phase, List<Finding> findings, string status, string stage = null)
        {
            _generation++;
            Items.Clear();
            foreach (var finding in findings ?? new List<Finding>())
            {
                var row = new FindingRowViewModel(this, finding);
                Items.Add(row);
                row.RefreshPresentation();
            }
            OnItemsChanged();
            if (status != null)
                StatusText = status;
            StageText = stage;
            ShowRecovery = false;
            Phase = phase;
        }

        internal void ShowRecoveryPreview(List<CleanupBatch> batches, string status)
        {
            ShowRecovery = true;
            Batches.Clear();
            foreach (var batch in batches)
                Batches.Add(new RecoveryBatchViewModel(batch));
            SelectedBatch = Batches.FirstOrDefault();
            OnPropertyChanged(nameof(HasBatches));
            OnPropertyChanged(nameof(NoBatches));
            RecoveryStatus = status;
        }
    }
}
