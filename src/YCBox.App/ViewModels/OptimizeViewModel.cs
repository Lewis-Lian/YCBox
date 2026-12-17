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
        private bool _isChecked;

        public OptimizeItemViewModel(OptimizeViewModel owner, OptimizeItem item)
        {
            _owner = owner;
            Item = item;
            ApplyCommand = new AsyncCommand(() => owner.ApplyOneAsync(this), () => !owner.IsBusy);
            RestoreCommand = new AsyncCommand(() => owner.RestoreOneAsync(this), () => !owner.IsBusy);
        }

        public OptimizeItem Item { get; }

        public string Title => Item.Title;
        public string Description => Item.Description;
        public string Note => Item.Note;
        public bool HasNote => Item.Note != null;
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
            }
        }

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
                                     + (Item.Note == null ? "" : "\n注意：" + Item.Note)
                                     + (EffectText == null ? "" : "\n" + EffectText)
                                     + "\n\n改动的注册表：\n" + string.Join("\n", Item.Settings.Select(s => s.Describe()));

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
            RestoreCheckedCommand = new AsyncCommand(RestoreCheckedAsync, () => !IsBusy && Items.Any(i => i.IsChecked && i.State != OptimizeState.NotOptimized));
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

        public bool ShowLoading => !_loaded;
        public bool ShowList => _loaded;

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

        public int OptimizedCount => Items.Count(i => i.IsOptimized);
        public int RemainingCount => Items.Count - OptimizedCount;

        public string SummaryText => Items.Count == 0 ? "" : "已优化 " + OptimizedCount + " 项，还有 " + RemainingCount + " 项可以优化";

        public string SubtitleText => _selectedCategory?.Hint ?? "只改注册表，改之前记下原来的设置，随时可以还原。";

        public bool ShowEmpty => _loaded && !Items.Any(Matches);

        public string EmptyText => !string.IsNullOrWhiteSpace(_searchText) ? "没有找到匹配的优化项。"
            : _filterIndex == 1 ? "这一类都已经优化好了。"
            : _filterIndex == 2 ? "这一类还没有优化过的项。"
            : "这一类没有适用于这个系统的优化项。";

        // ---- 生效提示 ----

        public bool ShowEffectBar => _needExplorer || _needSignOut || _needReboot;
        public bool ShowRestartExplorer => _needExplorer;

        public string EffectBarText
        {
            get
            {
                var parts = new List<string>();
                if (_needExplorer)
                    parts.Add("部分设置要重启资源管理器才生效（任务栏会闪一下，打开的文件夹窗口会关掉）");
                if (_needReboot)
                    parts.Add("部分设置要重启电脑后生效");
                else if (_needSignOut)
                    parts.Add("部分设置要注销重新登录后生效");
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
        public bool ShowRestoreChecked => Items.Any(i => i.IsChecked && i.State != OptimizeState.NotOptimized);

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
            foreach (var i in Items)
                i.IsChecked = i.Recommended && i.CanApply;
            SelectedCategory = Categories.FirstOrDefault();
            FilterIndex = 0;
            if (CheckedCount == 0)
                NoticeText = "推荐的项都已经优化好了。";
        }

        // ---- 读取 ----

        /// <summary>第一次切到这一页时读出状态。</summary>
        public void OnShown()
        {
            if (_loaded || _isBusy)
                return;
            _ = LoadAsync();
        }

        private Optimizer Engine => _optimizer ?? (_optimizer = new Optimizer());

        private async Task LoadAsync()
        {
            IsBusy = true;
            NoticeText = null;
            try
            {
                var engine = Engine;
                var items = OptimizeCatalog.For(_os);
                var states = await Task.Run(() => items.Select(engine.Detect).ToList());
                var checkedIds = new HashSet<string>(Items.Where(i => i.IsChecked).Select(i => i.Item.Id));
                Items.Clear();
                for (var k = 0; k < items.Count; k++)
                {
                    var row = new OptimizeItemViewModel(this, items[k]) { State = states[k] };
                    row.IsChecked = checkedIds.Contains(items[k].Id);
                    Items.Add(row);
                }
                BuildCategories();
                _loaded = true;
                OnPropertyChanged(nameof(ShowLoading));
                OnPropertyChanged(nameof(ShowList));
            }
            catch (Exception ex)
            {
                NoticeText = "没有读出系统设置：" + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
            UpdateCounts();
            OnCheckChanged();
        }

        private void BuildCategories()
        {
            var keep = _selectedCategory?.Key;
            Categories.Clear();
            Categories.Add(new OptimizeCategoryViewModel(null, "全部", null));
            foreach (var c in OptimizeCatalog.Categories.Where(c => Items.Any(i => i.Item.Category == c)))
                Categories.Add(new OptimizeCategoryViewModel(c, c, OptimizeCatalog.CategoryHint(c)));
            _selectedCategory = Categories.FirstOrDefault(c => c.Key == keep) ?? Categories[0];
            OnPropertyChanged(nameof(SelectedCategory));
            ItemsView.Refresh();
        }

        private bool Matches(OptimizeItemViewModel vm)
        {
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
                var rows = Items.Where(i => c.Key == null || i.Item.Category == c.Key).ToList();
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
            if (row.HasNote && MessageBox.Show("“" + row.Title + "”\n\n" + row.Description + "\n\n注意：" + row.Note + "\n\n确定要改吗？以后可以随时还原。",
                    "系统优化", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            await RunAsync(new[] { row }, true);
        }

        internal Task RestoreOneAsync(OptimizeItemViewModel row) => RunAsync(new[] { row }, false);

        private async Task ApplyCheckedAsync()
        {
            var rows = Items.Where(i => i.IsChecked && i.CanApply).ToList();
            if (rows.Count == 0)
                return;
            var notes = rows.Where(r => r.HasNote).ToList();
            var message = "优化选中的 " + rows.Count + " 项？\n\n改之前会记下原来的设置，以后可以随时还原。";
            if (notes.Count > 0)
                message += "\n\n请留意：\n" + string.Join("\n", notes.Select(r => "· " + r.Title + "：" + r.Note));
            if (MessageBox.Show(message, "系统优化", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            await RunAsync(rows, true);
        }

        private async Task RestoreCheckedAsync()
        {
            var rows = Items.Where(i => i.IsChecked && i.State != OptimizeState.NotOptimized).ToList();
            if (rows.Count == 0)
                return;
            if (MessageBox.Show("把选中的 " + rows.Count + " 项还原成优化前的设置？", "系统优化", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            await RunAsync(rows, false);
        }

        private async Task RunAsync(IList<OptimizeItemViewModel> rows, bool apply)
        {
            IsBusy = true;
            NoticeText = null;
            var engine = Engine;
            var errors = new List<string>();
            try
            {
                var results = await Task.Run(() =>
                {
                    var list = new List<KeyValuePair<OptimizeState, string>>();
                    foreach (var row in rows)
                    {
                        string error = null;
                        try
                        {
                            if (apply)
                                engine.Apply(row.Item);
                            else
                                engine.Restore(row.Item);
                        }
                        catch (Exception ex)
                        {
                            error = row.Title + "：" + ex.Message;
                        }
                        list.Add(new KeyValuePair<OptimizeState, string>(engine.Detect(row.Item), error));
                    }
                    ShellRefresh.NotifySettingsChanged();
                    return list;
                });
                for (var k = 0; k < rows.Count; k++)
                {
                    rows[k].State = results[k].Key;
                    if (results[k].Value != null)
                        errors.Add(results[k].Value);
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
                NoticeText = "没能重启资源管理器：" + ex.Message + "。注销重新登录也一样会生效。";
            }
            finally
            {
                IsBusy = false;
            }
        }

        // ---- 截图模式 ----

        /// <summary>用假注册表和指定的系统版本显示（不碰本机设置）。</summary>
        internal Task ShowPreviewAsync(IRegistryAccess registry, Version os, string backupFile)
        {
            _optimizer = new Optimizer(registry, backupFile);
            _os = os;
            return LoadAsync();
        }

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

        internal void ShowCategoryPreview(string key) => SelectedCategory = Categories.FirstOrDefault(c => c.Key == key) ?? Categories.FirstOrDefault();
    }
}
