using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Optimize;

namespace YCBox.App.ViewModels
{
    /// <summary>优化清单的一行。</summary>
    public sealed class OptimizeItemViewModel : ObservableObject
    {
        private readonly OptimizeViewModel _owner;
        private OptimizeState _state;
        private bool _hasBackup;
        private bool _isChecked;

        public OptimizeItemViewModel(OptimizeViewModel owner, OptimizeItem item, string note)
        {
            _owner = owner;
            Item = item;
            Note = note;
            ApplyCommand = new AsyncCommand(() => owner.ApplyOneAsync(this), () => !owner.IsBusy);
            RestoreCommand = new AsyncCommand(() => owner.RestoreOneAsync(this), () => !owner.IsBusy);
        }

        public OptimizeItem Item { get; }

        public string Title => Item.Title;
        public string Description => Item.Description;
        /// <summary>这个系统上要显示的注意事项。</summary>
        public string Note { get; }

        public bool HasNote => Note != null;
        public bool Recommended => Item.Recommended;

        public OptimizeState State
        {
            get => _state;
            set
            {
                if (!SetProperty(ref _state, value))
                    return;
                OnPropertyChanged(nameof(IsOptimized));
                OnPropertyChanged(nameof(IsPartial));
                OnPropertyChanged(nameof(IsNotOptimized));
                OnPropertyChanged(nameof(StateText));
                OnPropertyChanged(nameof(CanApply));
                OnPropertyChanged(nameof(CanRestore));
                OnPropertyChanged(nameof(WasReverted));
            }
        }

        /// <summary>YCBox 优化过这一项，还没还原（备份里有记录）。</summary>
        public bool HasBackup
        {
            get => _hasBackup;
            set
            {
                if (SetProperty(ref _hasBackup, value))
                {
                    OnPropertyChanged(nameof(WasReverted));
                    OnPropertyChanged(nameof(CanRestore));
                }
            }
        }

        /// <summary>YCBox 优化过，但现在的设置已经不是优化后的值（被组策略、系统更新或别的软件改回去了）。</summary>
        public bool WasReverted => _hasBackup && _state != OptimizeState.Optimized;

        /// <summary>
        /// 改过（全部或一部分）或者 YCBox 有记录就能还原：“部分优化”的行同时显示“优化”和“还原”；
        /// “已被改回”的行也能还原，写回最早的设置并清掉记录。
        /// </summary>
        public bool CanRestore => _state != OptimizeState.NotOptimized || _hasBackup;

        public bool IsOptimized => _state == OptimizeState.Optimized;
        public bool IsPartial => _state == OptimizeState.Partial;
        public bool IsNotOptimized => _state == OptimizeState.NotOptimized;

        /// <summary>还没完全优化：显示“优化”按钮；完全优化了显示“还原”。</summary>
        public bool CanApply => _state != OptimizeState.Optimized;

        public string StateText => _state == OptimizeState.Optimized ? "已优化" : _state == OptimizeState.Partial ? "部分优化" : "未优化";

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (SetProperty(ref _isChecked, value))
                    _owner.OnCheckChanged();
            }
        }

        public string EffectText => OptimizeViewModel.EffectText(Item.Effect);

        public string ToolTipText => Item.Title + "\n" + Item.Description
                                     + (Note == null ? "" : "\n注意：" + Note)
                                     + (EffectText == null ? "" : "\n" + EffectText)
                                     + "\n\n改动的注册表：\n" + string.Join("\n", Item.Settings.Select(s => s.Describe()))
                                     + "\n\n依据（" + Item.SourceLabel + "）：\n" + Item.Source;

        public ICommand ApplyCommand { get; }
        public ICommand RestoreCommand { get; }
    }

    /// <summary>左侧分类栏的一项（Key 为 null 是“全部”）。</summary>
    public sealed class OptimizeCategoryViewModel : ObservableObject
    {
        private int _count;
        private int _done;

        public OptimizeCategoryViewModel(string key, string name, string hint)
        {
            Key = key;
            Name = name;
            Hint = hint;
        }

        public string Key { get; }
        public string Name { get; }
        public string Hint { get; }
        public bool IsGroup => Key == null;

        public int Count
        {
            get => _count;
            set
            {
                if (SetProperty(ref _count, value))
                    OnPropertyChanged(nameof(CountText));
            }
        }

        /// <summary>这一类里已经优化的项数。</summary>
        public int Done
        {
            get => _done;
            set
            {
                if (SetProperty(ref _done, value))
                    OnPropertyChanged(nameof(CountText));
            }
        }

        public string CountText => _done + "/" + _count;
    }

    /// <summary>
    /// 系统优化页：读出每一项现在的状态，可以单项或勾选几项一起优化、还原。
    /// 只改注册表，改之前记下原值，还原时原样写回。
    /// </summary>
    public sealed class OptimizeViewModel : ObservableObject
    {
        private Optimizer _optimizer;
        private Version _os = Environment.OSVersion.Version;
        private bool _loaded;
        private bool _loadFailed;
        private bool _preview;
        private string _userWarning;
        private string _infoText;
        private bool _isBusy;
        private string _searchText;
        private int _filterIndex;
        private OptimizeCategoryViewModel _selectedCategory;
        private string _noticeText;
        private bool _needExplorer;
        private bool _needSignOut;
        private bool _needReboot;

        public OptimizeViewModel()
        {
            ItemsView = CollectionViewSource.GetDefaultView(Items);
            ItemsView.Filter = o => Matches((OptimizeItemViewModel)o);

            RefreshCommand = new AsyncCommand(LoadAsync, () => !IsBusy);
            SelectRecommendedCommand = new RelayCommand(_ => SelectRecommended(), _ => !IsBusy);
            ApplyCheckedCommand = new AsyncCommand(ApplyCheckedAsync, () => !IsBusy && Items.Any(i => i.IsChecked && i.CanApply));
            RestoreCheckedCommand = new AsyncCommand(RestoreCheckedAsync, () => !IsBusy && Items.Any(i => i.IsChecked && i.CanRestore));
            ClearChecksCommand = new RelayCommand(_ => ClearChecks(), _ => CheckedCount > 0);
            RestartExplorerCommand = new AsyncCommand(RestartExplorerAsync, () => !IsBusy);
        }

        public ObservableCollection<OptimizeItemViewModel> Items { get; } = new ObservableCollection<OptimizeItemViewModel>();
        public ICollectionView ItemsView { get; }
        public ObservableCollection<OptimizeCategoryViewModel> Categories { get; } = new ObservableCollection<OptimizeCategoryViewModel>();

        public ICommand RefreshCommand { get; }
        public ICommand SelectRecommendedCommand { get; }
        public ICommand ApplyCheckedCommand { get; }
        public ICommand RestoreCheckedCommand { get; }
        public ICommand ClearChecksCommand { get; }
        public ICommand RestartExplorerCommand { get; }

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(ShowCheckBar));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool ShowLoading => !_loaded && !_loadFailed;
        public bool ShowLoadFailed => !_loaded && _loadFailed;
        public bool ShowList => _loaded;

        /// <summary>YCBox 不是用登录 Windows 的账号运行的（提权时输入了另一个管理员的密码）。</summary>
        public string UserWarningText
        {
            get => _userWarning;
            private set
            {
                if (SetProperty(ref _userWarning, value))
                    OnPropertyChanged(nameof(HasUserWarning));
            }
        }

        public bool HasUserWarning => !string.IsNullOrEmpty(_userWarning);

        /// <summary>普通的提示（蓝色），出问题用 NoticeText（黄色）。</summary>
        public string InfoText
        {
            get => _infoText;
            set
            {
                if (SetProperty(ref _infoText, value))
                    OnPropertyChanged(nameof(HasInfo));
            }
        }

        public bool HasInfo => !string.IsNullOrEmpty(_infoText);

        public OptimizeCategoryViewModel SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (value == null || !SetProperty(ref _selectedCategory, value))
                    return;
                ItemsView.Refresh();
                OnListChanged();
            }
        }

        public string[] Filters { get; } = { "全部", "未优化", "已优化" };

        // ---- 基础 / 进阶 ----

        private OptimizeLevel _level = OptimizeLevel.Basic;

        public string[] Levels { get; } = { "基础优化", "进阶优化" };

        /// <summary>0 基础优化，1 进阶优化。切换时清空勾选，免得底部按钮改到看不见的项。</summary>
        public int LevelIndex
        {
            get => (int)_level;
            set
            {
                var level = value == 1 ? OptimizeLevel.Advanced : OptimizeLevel.Basic;
                if (level == _level)
                    return;
                _level = level;
                ClearChecks();
                InfoText = null;
                _selectedCategory = null;
                BuildCategories();
                OnPropertyChanged(nameof(LevelIndex));
                OnPropertyChanged(nameof(IsAdvanced));
                UpdateCounts();
            }
        }

        public bool IsAdvanced => _level == OptimizeLevel.Advanced;

        private IEnumerable<OptimizeItemViewModel> LevelItems => Items.Where(i => i.Item.Level == _level);

        public int FilterIndex
        {
            get => _filterIndex;
            set
            {
                if (SetProperty(ref _filterIndex, value))
                {
                    ItemsView.Refresh();
                    OnListChanged();
                }
            }
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                {
                    ItemsView.Refresh();
                    OnListChanged();
                }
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

        // ---- 概况 ----

        public int OptimizedCount => LevelItems.Count(i => i.IsOptimized);
        public int RemainingCount => LevelItems.Count() - OptimizedCount;

        public string SummaryText => !LevelItems.Any() ? "" : "已优化 " + OptimizedCount + " 项，还有 " + RemainingCount + " 项可以优化";

        public string SubtitleText => _selectedCategory?.Hint ?? (IsAdvanced
            ? "各有取舍，不确定时保持默认。"
            : "原设置会备份，可随时还原。");

        public bool ShowEmpty => _loaded && !Items.Any(Matches);

        public string EmptyText => !string.IsNullOrWhiteSpace(_searchText) ? "没有找到匹配的优化项。"
            : _filterIndex == 1 ? "这一类都已经优化好了。"
            : _filterIndex == 2 ? "这一类还没有优化过的项。"
            : "没有适用于本系统的项目。";

        // ---- 生效提示 ----

        public bool ShowEffectBar => _needExplorer || _needSignOut || _needReboot;
        public bool ShowRestartExplorer => _needExplorer;

        public string EffectBarText
        {
            get
            {
                var parts = new List<string>();
                if (_needExplorer)
                    parts.Add("部分设置需重启资源管理器");
                if (_needReboot)
                    parts.Add("部分设置需重启电脑");
                else if (_needSignOut)
                    parts.Add("部分设置需重新登录");
                return string.Join("；", parts) + "。";
            }
        }

        internal static string EffectText(OptimizeEffect effect)
        {
            switch (effect)
            {
                case OptimizeEffect.Explorer: return "重启资源管理器后生效。";
                case OptimizeEffect.SignOut: return "注销重新登录后生效。";
                case OptimizeEffect.Reboot: return "重启电脑后生效。";
                default: return null;
            }
        }

        // ---- 勾选 ----

        public int CheckedCount => Items.Count(i => i.IsChecked);
        public bool ShowCheckBar => _loaded && CheckedCount > 0;
        public string CheckedText => "已选 " + CheckedCount + " 项";
        public int CheckedToApply => Items.Count(i => i.IsChecked && i.CanApply);
        public string ApplyCheckedText => "优化选中的 " + CheckedToApply + " 项";
        public bool ShowRestoreChecked => Items.Any(i => i.IsChecked && i.CanRestore);

        internal void OnCheckChanged()
        {
            foreach (var name in new[]
                     {
                         nameof(CheckedCount), nameof(ShowCheckBar), nameof(CheckedText), nameof(CheckedToApply), nameof(ApplyCheckedText), nameof(ShowRestoreChecked),
                     })
                OnPropertyChanged(name);
            CommandManager.InvalidateRequerySuggested();
        }

        private void ClearChecks()
        {
            foreach (var i in Items.Where(i => i.IsChecked).ToList())
                i.IsChecked = false;
        }

        /// <summary>勾选所有还没优化的推荐项（切到“全部”分类，方便看到勾了哪些）。</summary>
        private void SelectRecommended()
        {
            LevelIndex = 0; // 推荐项都在基础优化里
            foreach (var i in Items)
                i.IsChecked = i.Recommended && i.CanApply;
            SelectedCategory = Categories.FirstOrDefault();
            FilterIndex = 0;
            InfoText = CheckedCount == 0 ? "推荐的项都已经优化好了。" : null;
        }

        // ---- 读取 ----

        /// <summary>第一次切到这一页时读出状态。</summary>
        public void OnShown()
        {
            // 读取失败时不自动重试（页面上有“重新读取”按钮）
            if (_loaded || _isBusy || _loadFailed)
                return;
            _ = LoadAsync();
        }

        private Optimizer Engine => _optimizer ?? (_optimizer = new Optimizer());

        private sealed class Snapshot
        {
            public List<OptimizeItem> Items;
            public List<OptimizeState> States;
            public List<bool> Backups;
            public string UserWarning;
        }

        private async Task LoadAsync()
        {
            IsBusy = true;
            NoticeText = null;
            InfoText = null;
            SetLoadFailed(false);
            try
            {
                var engine = Engine;
                var os = _os;
                var preview = _preview;
                var snapshot = await Task.Run(() =>
                {
                    engine.Reload();
                    var hasEdge = preview || OptimizeCatalog.EdgeInstalled();
                    // 系统升级或卸载 Edge 后不再适用的项，只要 YCBox 改过（有记录）就照样列出来，方便还原
                    var items = OptimizeCatalog.All
                        .Where(i => (i.AppliesTo(os) && (hasEdge || !i.NeedsEdge)) || engine.HasBackup(i))
                        .ToList();
                    return new Snapshot
                    {
                        Items = items,
                        States = items.Select(engine.Detect).ToList(),
                        Backups = items.Select(engine.HasBackup).ToList(),
                        UserWarning = preview ? null : SessionUser.MismatchWarning(),
                    };
                });
                var checkedIds = new HashSet<string>(Items.Where(i => i.IsChecked).Select(i => i.Item.Id));
                Items.Clear();
                for (var k = 0; k < snapshot.Items.Count; k++)
                {
                    var item = snapshot.Items[k];
                    var row = new OptimizeItemViewModel(this, item, item.NoteFor(os)) { State = snapshot.States[k], HasBackup = snapshot.Backups[k] };
                    row.IsChecked = checkedIds.Contains(item.Id);
                    Items.Add(row);
                }
                if (!preview)
                    UserWarningText = snapshot.UserWarning;
                BuildCategories();
                _loaded = true;
                OnPropertyChanged(nameof(ShowLoading));
                OnPropertyChanged(nameof(ShowLoadFailed));
                OnPropertyChanged(nameof(ShowList));
                var reverted = Items.Count(i => i.WasReverted);
                if (reverted > 0)
                    NoticeText = "有 " + reverted + " 项已被改回，可能是系统更新或其他软件所致。";
            }
            catch (Exception ex)
            {
                NoticeText = "没有读出系统设置：" + ex.Message;
                if (!_loaded)
                    SetLoadFailed(true);
            }
            finally
            {
                IsBusy = false;
            }
            UpdateCounts();
            OnCheckChanged();
        }

        private void SetLoadFailed(bool failed)
        {
            _loadFailed = failed;
            OnPropertyChanged(nameof(ShowLoading));
            OnPropertyChanged(nameof(ShowLoadFailed));
        }

        private void BuildCategories()
        {
            var keep = _selectedCategory?.Key;
            Categories.Clear();
            Categories.Add(new OptimizeCategoryViewModel(null, "全部", null));
            foreach (var c in OptimizeCatalog.CategoriesFor(_level).Where(c => Items.Any(i => i.Item.Category == c)))
                Categories.Add(new OptimizeCategoryViewModel(c, c, OptimizeCatalog.CategoryHint(c)));
            _selectedCategory = Categories.FirstOrDefault(c => c.Key == keep) ?? Categories[0];
            OnPropertyChanged(nameof(SelectedCategory));
            ItemsView.Refresh();
        }

        private bool Matches(OptimizeItemViewModel vm)
        {
            if (vm.Item.Level != _level)
                return false;
            if (_selectedCategory?.Key != null && vm.Item.Category != _selectedCategory.Key)
                return false;
            if (_filterIndex == 1 && vm.IsOptimized)
                return false;
            if (_filterIndex == 2 && !vm.IsOptimized)
                return false;
            var q = _searchText?.Trim();
            return string.IsNullOrEmpty(q)
                   || vm.Title.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                   || vm.Description.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void UpdateCounts()
        {
            foreach (var c in Categories)
            {
                var rows = LevelItems.Where(i => c.Key == null || i.Item.Category == c.Key).ToList();
                c.Count = rows.Count;
                c.Done = rows.Count(i => i.IsOptimized);
            }
            OnPropertyChanged(nameof(OptimizedCount));
            OnPropertyChanged(nameof(RemainingCount));
            OnPropertyChanged(nameof(SummaryText));
            ItemsView.Refresh();
            OnListChanged();
        }

        private void OnListChanged()
        {
            OnPropertyChanged(nameof(SubtitleText));
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(EmptyText));
        }

        // ---- 优化 / 还原 ----

        internal async Task ApplyOneAsync(OptimizeItemViewModel row)
        {
            if (row.HasNote && !await Dialog.ConfirmAsync(row.Title, row.Description + "\n\n原设置会备份，可随时还原。", "优化",
                    kind: DialogKind.Warning, detail: "注意：" + row.Note))
                return;
            await RunAsync(new[] { row }, true);
        }

        internal Task RestoreOneAsync(OptimizeItemViewModel row) => RunAsync(new[] { row }, false);

        private async Task ApplyCheckedAsync()
        {
            var rows = Items.Where(i => i.IsChecked && i.CanApply).ToList();
            if (rows.Count == 0)
                return;
            if (!await ConfirmApply(rows))
                return;
            await RunAsync(rows, true);
        }

        private static Task<bool> ConfirmApply(IList<OptimizeItemViewModel> rows)
        {
            var notes = rows.Where(r => r.HasNote).ToList();
            return Dialog.ConfirmAsync("优化 " + rows.Count + " 项设置", "原设置会备份，可在“系统优化”页还原。", "优化",
                kind: notes.Count > 0 ? DialogKind.Warning : DialogKind.Question,
                detail: notes.Count == 0 ? null : "请留意：\n" + string.Join("\n", notes.Select(r => "· " + r.Title + "：" + r.Note)));
        }

        // ---- 快速优化（首页弹出的分步对话框）用 ----

        /// <summary>重新读一遍状态（正在改的时候不读）。</summary>
        internal Task LoadForQuickStartAsync() => _isBusy ? Task.CompletedTask : LoadAsync();

        /// <summary>还没优化好的基础推荐项。</summary>
        internal IEnumerable<OptimizeItemViewModel> QuickStartRows() =>
            Items.Where(i => i.Item.Level == OptimizeLevel.Basic && i.Recommended && i.CanApply);

        /// <summary>确认后应用；取消返回 null。结果是改好的项数、没改好的项数、最费事的生效方式。</summary>
        internal async Task<(int Done, int Failed, OptimizeEffect Effect)?> ApplyForQuickStartAsync(IList<OptimizeItemViewModel> rows)
        {
            if (_isBusy || rows.Count == 0 || !await ConfirmApply(rows))
                return null;
            await RunAsync(rows, true);
            var done = rows.Where(r => r.IsOptimized).ToList();
            var effect = done.Select(r => r.Item.Effect).DefaultIfEmpty(OptimizeEffect.Immediate).Max();
            return (done.Count, rows.Count - done.Count, effect);
        }

        private async Task RestoreCheckedAsync()
        {
            var rows = Items.Where(i => i.IsChecked && i.CanRestore).ToList();
            if (rows.Count == 0)
                return;
            if (!await Dialog.ConfirmAsync("还原 " + rows.Count + " 项设置", "恢复为优化前的设置？", "还原"))
                return;
            await RunAsync(rows, false);
        }

        private sealed class RunResult
        {
            public OptimizeState State;
            public bool HasBackup;
            public string Error;
        }

        private async Task RunAsync(IList<OptimizeItemViewModel> rows, bool apply)
        {
            IsBusy = true;
            NoticeText = null;
            InfoText = null;
            var engine = Engine;
            var preview = _preview;
            var errors = new List<string>();
            try
            {
                var results = await Task.Run(() =>
                {
                    var list = new List<RunResult>();
                    foreach (var row in rows)
                    {
                        var result = new RunResult();
                        try
                        {
                            if (apply)
                                engine.Apply(row.Item);
                            else
                                engine.Restore(row.Item);
                        }
                        catch (Exception ex)
                        {
                            result.Error = row.Title + "：" + ex.Message;
                        }
                        result.State = engine.Detect(row.Item);
                        result.HasBackup = engine.HasBackup(row.Item);
                        // 写了却读出来不是优化值：被锁定或被立刻改回去了
                        if (apply && result.Error == null && result.State != OptimizeState.Optimized)
                            result.Error = row.Title + "：未生效，可能被组策略锁定";
                        list.Add(result);
                    }
                    if (!preview)
                        ShellRefresh.NotifySettingsChanged();
                    return list;
                });
                for (var k = 0; k < rows.Count; k++)
                {
                    rows[k].State = results[k].State;
                    rows[k].HasBackup = results[k].HasBackup;
                    if (results[k].Error != null)
                        errors.Add(results[k].Error);
                    else
                    {
                        rows[k].IsChecked = false;
                        Remember(rows[k].Item.Effect);
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
            if (errors.Count > 0)
                NoticeText = (apply ? "有 " + errors.Count + " 项没有改成功：" : "有 " + errors.Count + " 项没有还原成功：") + "\n" +
                             string.Join("\n", errors.Take(5)) + (errors.Count > 5 ? "\n……" : "");
            UpdateCounts();
            OnCheckChanged();
        }

        private void Remember(OptimizeEffect effect)
        {
            if (effect == OptimizeEffect.Explorer)
                _needExplorer = true;
            else if (effect == OptimizeEffect.SignOut)
                _needSignOut = true;
            else if (effect == OptimizeEffect.Reboot)
                _needReboot = true;
            OnPropertyChanged(nameof(ShowEffectBar));
            OnPropertyChanged(nameof(ShowRestartExplorer));
            OnPropertyChanged(nameof(EffectBarText));
        }

        private async Task RestartExplorerAsync()
        {
            IsBusy = true;
            try
            {
                await ShellRefresh.RestartExplorerAsync();
                _needExplorer = false;
                OnPropertyChanged(nameof(ShowEffectBar));
                OnPropertyChanged(nameof(ShowRestartExplorer));
                OnPropertyChanged(nameof(EffectBarText));
            }
            catch (Exception ex)
            {
                NoticeText = "资源管理器没能自动重新打开：" + ex.Message +
                             "\n桌面没有出现时，按 Ctrl+Shift+Esc，在“运行新任务”中输入 explorer。";
            }
            finally
            {
                IsBusy = false;
            }
        }

        // ---- 截图模式 ----

        /// <summary>用假注册表和指定的系统版本显示（不碰本机设置）。</summary>
        internal Task ShowPreviewAsync(IRegistryAccess registry, Version os, string backupFile, string userId)
        {
            _optimizer = new Optimizer(registry, backupFile, userId);
            _os = os;
            _preview = true;
            return LoadAsync();
        }

        internal void ShowLoadFailedPreview(string message)
        {
            NoticeText = "没有读出系统设置：" + message;
            SetLoadFailed(true);
        }

        internal void ShowUserWarningPreview(string process, string session) =>
            UserWarningText = process == null ? null : SessionUser.MismatchWarning(process, session);

        internal void ShowCheckedPreview(params string[] ids)
        {
            foreach (var i in Items)
                i.IsChecked = ids.Contains(i.Item.Id);
        }

        internal void ShowEffectPreview(bool explorer, bool signOut)
        {
            _needExplorer = explorer;
            _needSignOut = signOut;
            OnPropertyChanged(nameof(ShowEffectBar));
            OnPropertyChanged(nameof(ShowRestartExplorer));
            OnPropertyChanged(nameof(EffectBarText));
        }

        /// <summary>从别的页面跳过来看某一项：切到基础/进阶里它所在的一级，清掉筛选，用标题搜出来。</summary>
        internal void FocusItem(string id)
        {
            var item = OptimizeCatalog.All.FirstOrDefault(i => i.Id == id);
            if (item == null)
                return;
            LevelIndex = item.Level == OptimizeLevel.Advanced ? 1 : 0;
            FilterIndex = 0;
            SelectedCategory = Categories.FirstOrDefault();
            SearchText = item.Title;
        }

        internal void ShowCategoryPreview(string key)
        {
            if (key != null)
                LevelIndex = OptimizeCatalog.AdvancedCategories.Contains(key) ? 1 : 0;
            SelectedCategory = Categories.FirstOrDefault(c => c.Key == key) ?? Categories.FirstOrDefault();
        }
    }
}
