using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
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
    /// <summary>右键菜单页的三个分区。</summary>
    public enum MenuSection
    {
        /// <summary>第三方软件加的右键菜单（系统自带的不显示）。</summary>
        ThirdParty,

        /// <summary>新建、发送到、打开方式、组件屏蔽。</summary>
        Special,

        /// <summary>Win+X 菜单、Win11 现代菜单、IE 旧式菜单、安全增强菜单。</summary>
        Advanced,
    }

    /// <summary>右键菜单的一项（上游三种条目统一包一层）。</summary>
    public sealed class MenuItemViewModel : ObservableObject
    {
        private readonly ContextMenuViewModel _owner;
        private ImageSource _icon;

        internal MenuItemViewModel(ContextMenuViewModel owner, MenuSection section, object entry)
        {
            _owner = owner;
            Section = section;
            Entry = entry;
            ToggleCommand = new AsyncCommand(() => owner.ToggleAsync(this), () => CanToggle && !owner.IsBusy);
            DeleteCommand = new AsyncCommand(() => owner.DeleteAsync(this), () => CanDelete && !owner.IsBusy);
        }

        internal MenuSection Section { get; }
        internal object Entry { get; }

        public ICommand ToggleCommand { get; }
        public ICommand DeleteCommand { get; }

        private ContextMenuEntry Basic => Entry as ContextMenuEntry;
        private SpecialMenuEntry Special => Entry as SpecialMenuEntry;
        private AdvancedMenuEntry Advanced => Entry as AdvancedMenuEntry;

        internal string Id => Basic?.Id ?? Special?.Id ?? Advanced?.Id;

        public string Name => Basic?.Name ?? Special?.Name ?? Advanced?.Name;

        public bool Enabled => Basic?.Enabled ?? Special?.Enabled ?? Advanced?.Enabled ?? false;

        public bool ReadOnly => Basic?.ReadOnly ?? Special?.ReadOnly ?? Advanced?.ReadOnly ?? true;

        public bool CanToggle => !ReadOnly;

        /// <summary>和上游各窗体的“删除”按钮条件一致。</summary>
        public bool CanDelete
        {
            get
            {
                if (Basic != null)
                    return !Basic.ReadOnly;
                if (Special != null)
                    return !Special.ReadOnly && Special.Module != "OpenWith 应用程序";
                if (Advanced != null)
                    return Advanced.Module == "WinX 快捷菜单" || Advanced.Module == "IE 旧式菜单" || (Advanced.Module == "安全增强菜单" && Advanced.Enabled);
                return false;
            }
        }

        /// <summary>分组：出现的位置（第三方）或模块（其他两区）。</summary>
        public string GroupName
        {
            get
            {
                if (Basic != null)
                    return string.IsNullOrWhiteSpace(Basic.Scene) ? "其他位置" : Basic.Scene;
                if (Special != null)
                    return Special.ModuleDisplay;
                return Advanced.ModuleDisplay + (string.IsNullOrWhiteSpace(Advanced.Group) ? "" : " · " + Advanced.Group);
            }
        }

        public string SoftwareText
        {
            get
            {
                var software = Basic?.SoftwareName ?? Special?.SoftwareName ?? Advanced?.SoftwareName;
                if (string.IsNullOrWhiteSpace(software) || software == "正在识别…")
                    software = Basic != null ? "正在识别…" : null;
                var scope = Basic?.Scope ?? Special?.Scope ?? Advanced?.Scope;
                return string.Join(" · ", new[] { software, scope }.Where(s => !string.IsNullOrWhiteSpace(s)));
            }
        }

        public string DetailText
        {
            get
            {
                if (Special != null)
                    return Special.Detail;
                if (Advanced != null)
                    return Advanced.Detail;
                return null;
            }
        }

        public bool HasDetail => !string.IsNullOrWhiteSpace(DetailText);

        public string StateText => ReadOnly ? "只读" : Enabled ? "显示" : "隐藏";

        /// <summary>开关样式（StartupSwitch）用的。</summary>
        public bool IsOn => Enabled;

        public string ToggleName => (Enabled ? "隐藏 " : "显示 ") + Name;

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
                text.AppendLine(Name);
                if (Basic != null)
                {
                    if (!string.IsNullOrWhiteSpace(Basic.NameReadStatus))
                        text.AppendLine(Basic.NameReadStatus);
                    text.AppendLine("来源：" + (string.IsNullOrWhiteSpace(Basic.IdentityExplanation) ? (Basic.SoftwareName ?? "未确认") : Basic.IdentityExplanation));
                    text.AppendLine("出现在：" + Basic.Scene + "（" + Basic.Scope + "）");
                    text.AppendLine("类型：" + ChineseDisplayText.ContextMenuType(Basic.Type));
                    if (!string.IsNullOrWhiteSpace(Basic.Command))
                        text.AppendLine("命令：" + Basic.Command);
                    if (!string.IsNullOrWhiteSpace(Basic.Clsid))
                        text.AppendLine("组件编号：" + Basic.Clsid);
                    text.AppendLine("位置：" + Basic.TechnicalLocation);
                    if (Basic.ReadOnly)
                        text.AppendLine("只读：" + Basic.ReadOnlyReason);
                }
                else
                {
                    var hive = Special?.Hive ?? Advanced?.Hive;
                    var key = Special?.SubKey ?? Advanced?.SubKey;
                    var file = Special?.FilePath ?? Advanced?.FilePath;
                    if (!string.IsNullOrWhiteSpace(DetailText))
                        text.AppendLine(DetailText);
                    if (!string.IsNullOrWhiteSpace(Advanced?.TitleProbeStatus))
                        text.AppendLine(Advanced.TitleProbeStatus);
                    if (!string.IsNullOrWhiteSpace(key))
                        text.AppendLine("位置：" + hive + "\\" + key);
                    if (!string.IsNullOrWhiteSpace(file))
                        text.AppendLine("文件：" + file);
                }
                text.Append(Enabled ? "隐藏后只是不在右键里出现，不会卸载软件；可以在恢复中心还原。" : "当前已隐藏，打开开关就会重新出现。");
                return text.ToString();
            }
        }

        internal System.Drawing.Image SoftwareIcon => Basic?.SoftwareIcon ?? Special?.SoftwareIcon ?? Advanced?.SoftwareIcon;

        internal void RefreshPresentation()
        {
            Icon = RogueStore.ToImageSource(SoftwareIcon);
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(SoftwareText));
            OnPropertyChanged(nameof(ToolTip));
        }
    }

    /// <summary>
    /// “右键菜单”页：调用流氓软件克星（RogueCleaner，MIT）的右键菜单服务，列出、显示/隐藏、删除右键菜单项。
    /// 每次修改都会先备份，记录进恢复中心（和“流氓软件”页共用）。
    /// </summary>
    public sealed class ContextMenuViewModel : ObservableObject
    {
        private readonly Func<Task> _openRecovery;
        private MenuSection _section = MenuSection.ThirdParty;
        private readonly HashSet<MenuSection> _loaded = new HashSet<MenuSection>();
        private bool _loading;
        private bool _working;
        private string _searchText;
        private string _statusText;
        private string _noticeText;
        private int _generation;
        private readonly Dictionary<MenuSection, List<MenuItemViewModel>> _rows = new Dictionary<MenuSection, List<MenuItemViewModel>>();

        /// <summary>软件识别结果按条目缓存：切换显示/隐藏后重新读取列表时不用再识别一遍。</summary>
        private readonly ConcurrentDictionary<string, SoftwarePresentation> _presentations = new ConcurrentDictionary<string, SoftwarePresentation>();

        public ContextMenuViewModel(Func<Task> openRecovery)
        {
            _openRecovery = openRecovery;
            ItemsView = CollectionViewSource.GetDefaultView(Items);
            ItemsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(MenuItemViewModel.GroupName)));
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(MenuItemViewModel.GroupName), ListSortDirection.Ascending));
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(MenuItemViewModel.Name), ListSortDirection.Ascending));
            ItemsView.Filter = o => MatchesSearch((MenuItemViewModel)o);
            RefreshCommand = new AsyncCommand(() => LoadAsync(_section), () => !IsBusy && !Rules.IsUpdating);
            Rules.Updated += async (_, __) =>
            {
                // 换了规则，“是不是第三方”要重新识别
                _presentations.Clear();
                if (_loaded.Count == 0 || IsBusy)
                    return;
                _loaded.Clear();
                _rows.Clear();
                await LoadAsync(_section);
            };
            RecoveryCommand = new AsyncCommand(() => _openRecovery(), () => !IsBusy);
        }

        public ObservableCollection<MenuItemViewModel> Items { get; } = new ObservableCollection<MenuItemViewModel>();
        public ICollectionView ItemsView { get; }

        /// <summary>厂商规则（和流氓软件页共用）。</summary>
        public RogueRulesViewModel Rules => RogueRulesViewModel.Shared;

        public ICommand RefreshCommand { get; }
        public ICommand RecoveryCommand { get; }

        public bool IsBusy => _loading || _working;
        public bool ShowLoading => _loading && Items.Count == 0;
        public bool ShowList => Items.Count > 0;
        public bool ShowEmpty => !_loading && Items.Count == 0 && _loaded.Contains(_section);

        public string EmptyText =>
            _section == MenuSection.ThirdParty ? "没有发现第三方软件加的右键菜单。" : "这个分区没有项目。";

        // ---- 分区 ----

        /// <summary>分区页签：0 第三方，1 新建/发送到/打开方式，2 系统与高级。</summary>
        public int SectionIndex
        {
            get => (int)_section;
            set
            {
                if (value >= 0 && value <= 2)
                    SetSection((MenuSection)value);
            }
        }

        public bool IsThirdPartySection { get => _section == MenuSection.ThirdParty; set { if (value) SetSection(MenuSection.ThirdParty); } }
        public bool IsSpecialSection { get => _section == MenuSection.Special; set { if (value) SetSection(MenuSection.Special); } }
        public bool IsAdvancedSection { get => _section == MenuSection.Advanced; set { if (value) SetSection(MenuSection.Advanced); } }

        public string SectionHint
        {
            get
            {
                switch (_section)
                {
                    case MenuSection.Special:
                        return "右键“新建”里的文件类型、“发送到”里的目标、“打开方式”里的程序，以及被屏蔽的右键组件。";
                    case MenuSection.Advanced:
                        return "Win+X 菜单、Windows 11 的新式右键菜单、IE 旧式菜单，以及可以一键加上的实用菜单（如“管理员取得所有权”）。";
                    default:
                        return "第三方软件加的右键菜单。系统自带的菜单不显示，避免误关。关掉开关只是不在右键里出现，不会卸载软件。";
                }
            }
        }

        private void SetSection(MenuSection section)
        {
            if (_section == section)
                return;
            _section = section;
            OnPropertyChanged(nameof(IsThirdPartySection));
            OnPropertyChanged(nameof(IsSpecialSection));
            OnPropertyChanged(nameof(IsAdvancedSection));
            OnPropertyChanged(nameof(SectionIndex));
            OnPropertyChanged(nameof(SectionHint));
            OnPropertyChanged(nameof(EmptyText));
            ShowRows();
            if (!_loaded.Contains(section))
                _ = LoadAsync(section);
        }

        public void OnShown()
        {
            if (!_loaded.Contains(_section) && !_loading)
                _ = LoadAsync(_section);
        }

        // ---- 搜索 ----

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                    ItemsView.Refresh();
            }
        }

        private bool MatchesSearch(MenuItemViewModel row)
        {
            var text = _searchText?.Trim();
            if (string.IsNullOrEmpty(text))
                return true;
            return Contains(row.Name, text) || Contains(row.SoftwareText, text) || Contains(row.GroupName, text) || Contains(row.DetailText, text);
        }

        private static bool Contains(string value, string text) =>
            !string.IsNullOrEmpty(value) && value.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0;

        // ---- 状态 ----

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

        public bool HasNotice => !string.IsNullOrEmpty(_noticeText);

        public string SummaryText
        {
            get
            {
                var shown = Items.Count(r => r.Enabled);
                return Items.Count + " 项 · 显示 " + shown + " · 已隐藏 " + (Items.Count - shown);
            }
        }

        private void OnStateChanged()
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(ShowLoading));
            OnPropertyChanged(nameof(ShowList));
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(SummaryText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void ShowRows()
        {
            Items.Clear();
            if (_rows.TryGetValue(_section, out var rows))
            {
                foreach (var row in rows)
                    Items.Add(row);
            }
            OnStateChanged();
        }

        // ---- 读取 ----

        private async Task LoadAsync(MenuSection section)
        {
            _loading = true;
            NoticeText = null;
            var generation = ++_generation;
            if (section == _section)
            {
                Items.Clear();
                StatusText = "正在读取当前用户、所有用户以及 32/64 位的右键菜单…";
            }
            OnStateChanged();
            try
            {
                var store = RogueStore.Store;
                var (entries, warnings) = await Task.Run(() => Enumerate(store, section));
                if (generation != _generation)
                    return;
                var rows = new List<MenuItemViewModel>();
                _rows[section] = rows;
                _loaded.Add(section);
                if (section == _section)
                    Items.Clear();

                if (section == MenuSection.ThirdParty)
                {
                    // 第三方菜单要先识别出属于哪个软件，识别一个显示一个（和上游一致：系统内置、内部技术记录都不显示）
                    var candidates = entries.Cast<ContextMenuEntry>().Where(e => !e.AdvancedOnly).ToList();
                    StatusText = "正在识别软件来源 0 / " + candidates.Count + "…";
                    var dispatcher = Application.Current.Dispatcher;
                    var resolved = 0;
                    await Task.Run(() =>
                    {
                        foreach (var entry in candidates)
                        {
                            if (generation != _generation)
                                return;
                            ApplyPresentation(entry);
                            var done = ++resolved;
                            dispatcher.BeginInvoke(new Action(() =>
                            {
                                if (generation != _generation)
                                    return;
                                if (entry.PresentationResolved && entry.IsThirdParty)
                                {
                                    var row = new MenuItemViewModel(this, section, entry);
                                    row.RefreshPresentation();
                                    rows.Add(row);
                                    if (section == _section)
                                        Items.Add(row);
                                }
                                if (done % 10 == 0 || done == candidates.Count)
                                    StatusText = "正在识别软件来源 " + done + " / " + candidates.Count + "…";
                                OnPropertyChanged(nameof(SummaryText));
                                OnPropertyChanged(nameof(ShowList));
                                OnPropertyChanged(nameof(ShowLoading));
                            }));
                        }
                    });
                    if (generation != _generation)
                        return;
                    await dispatcher.InvokeAsync(() => { });
                    var hidden = candidates.Count(e => e.PresentationResolved && !e.IsThirdParty);
                    StatusText = "已隐藏 " + hidden + " 项系统自带的菜单" + (warnings > 0 ? "；" + warnings + " 个受保护的位置读不了" : "") + "。";
                }
                else
                {
                    foreach (var entry in entries)
                    {
                        var row = new MenuItemViewModel(this, section, entry);
                        rows.Add(row);
                        if (section == _section)
                            Items.Add(row);
                    }
                    StatusText = warnings > 0 ? warnings + " 个受保护的位置读不了。" : null;
                    // 图标在后台补上
                    var dispatcher = Application.Current.Dispatcher;
                    var list = rows.ToList();
                    _ = Task.Run(() =>
                    {
                        foreach (var row in list)
                        {
                            if (generation != _generation)
                                return;
                            ApplyPresentation(row.Entry);
                            dispatcher.BeginInvoke(new Action(row.RefreshPresentation));
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                Logger.Error("枚举右键菜单失败", ex);
                NoticeText = "没有读完：" + ex.Message;
                _loaded.Add(section);
            }
            finally
            {
                if (generation == _generation)
                {
                    _loading = false;
                    OnStateChanged();
                }
            }
        }

        private static (List<object> Entries, int Warnings) Enumerate(DataStore store, MenuSection section)
        {
            YCBox.Core.Rogue.RogueRules.EnsureLoaded();
            switch (section)
            {
                case MenuSection.Special:
                {
                    var inventory = new SpecialMenuInventoryService(store).Enumerate();
                    return (inventory.Entries.Cast<object>().ToList(), inventory.Warnings?.Count ?? 0);
                }
                case MenuSection.Advanced:
                {
                    var inventory = new AdvancedMenuInventoryService(store).Enumerate();
                    return (inventory.Entries.Cast<object>().ToList(), inventory.Warnings?.Count ?? 0);
                }
                default:
                {
                    var inventory = new ContextMenuDiscoveryService(store).Enumerate(true);
                    return (inventory.Entries.Cast<object>().ToList(), inventory.Warnings?.Count ?? 0);
                }
            }
        }

        private void ApplyPresentation(object entry)
        {
            try
            {
                switch (entry)
                {
                    case ContextMenuEntry basic:
                        basic.ApplyPresentation(_presentations.GetOrAdd(basic.Id, _ => SoftwarePresentationResolver.Resolve(basic.PresentationEvidence())));
                        break;
                    case SpecialMenuEntry special:
                        special.ApplyPresentation(_presentations.GetOrAdd(special.Id, _ => SoftwarePresentationResolver.Resolve(special.PresentationEvidence())));
                        break;
                    case AdvancedMenuEntry advanced:
                        advanced.ApplyPresentation(_presentations.GetOrAdd(advanced.Id, _ => SoftwarePresentationResolver.Resolve(advanced.PresentationEvidence())));
                        break;
                }
            }
            catch (Exception)
            {
            }
        }

        // ---- 修改 ----

        internal async Task ToggleAsync(MenuItemViewModel row)
        {
            var enable = !row.Enabled;
            await MutateAsync(row, store =>
            {
                switch (row.Entry)
                {
                    case ContextMenuEntry basic: return new ContextMenuMutationService(store).SetEnabled(basic, enable);
                    case SpecialMenuEntry special: return new SpecialContextMenuMutationService(store).SetEnabled(special, enable);
                    default: return new AdvancedContextMenuMutationService(store).SetEnabled((AdvancedMenuEntry)row.Entry, enable);
                }
            }, (enable ? "已显示：" : "已隐藏：") + row.Name + "。可以在恢复中心还原。");
        }

        internal async Task DeleteAsync(MenuItemViewModel row)
        {
            if (MessageBox.Show("删除右键菜单“" + row.Name + "”？\n\n完整的注册表项会先备份到恢复中心，删除后也可以还原。\n只是想暂时不显示的话，关掉开关就行。",
                    "删除右键菜单", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            await MutateAsync(row, store =>
            {
                switch (row.Entry)
                {
                    case ContextMenuEntry basic: return new ContextMenuMutationService(store).Delete(basic);
                    case SpecialMenuEntry special: return new SpecialContextMenuMutationService(store).Delete(special);
                    default: return new AdvancedContextMenuMutationService(store).Delete((AdvancedMenuEntry)row.Entry);
                }
            }, "已删除：" + row.Name + "。可以在恢复中心还原。");
        }

        private async Task MutateAsync(MenuItemViewModel row, Func<DataStore, CleanupBatch> action, string doneText)
        {
            _working = true;
            NoticeText = null;
            OnStateChanged();
            try
            {
                var store = RogueStore.Store;
                var batch = await Task.Run(() => action(store));
                var failed = batch?.Results?.Where(r => r.Status == "Failed" || r.Status == "RestoreFailed").ToList() ?? new List<CleanupResult>();
                if (failed.Count > 0)
                    NoticeText = "没有成功：" + string.Join("；", failed.Select(r => r.Message).Where(m => !string.IsNullOrWhiteSpace(m)).Take(2));
                else
                    StatusText = doneText;
            }
            catch (Exception ex)
            {
                Logger.Error("修改右键菜单失败", ex);
                NoticeText = "没有成功：" + ex.Message;
            }
            finally
            {
                _working = false;
            }
            // 重新读取这个分区（识别结果有缓存，很快）；其他分区下次进入时重新读
            var keep = _section;
            _loaded.Clear();
            _rows.Clear();
            var status = StatusText;
            await LoadAsync(row.Section);
            if (NoticeText == null)
                StatusText = status;
            if (keep != _section)
                ShowRows();
        }

        // ---- 截图模式 ----

        internal void ShowPreview(MenuSection section, List<object> entries, string status, bool loading = false)
        {
            _generation++;
            _section = section;
            OnPropertyChanged(nameof(IsThirdPartySection));
            OnPropertyChanged(nameof(IsSpecialSection));
            OnPropertyChanged(nameof(IsAdvancedSection));
            OnPropertyChanged(nameof(SectionIndex));
            OnPropertyChanged(nameof(SectionHint));
            OnPropertyChanged(nameof(EmptyText));
            var rows = new List<MenuItemViewModel>();
            foreach (var entry in entries ?? new List<object>())
            {
                var row = new MenuItemViewModel(this, section, entry);
                row.RefreshPresentation();
                rows.Add(row);
            }
            _rows[section] = rows;
            _loaded.Add(section);
            _loading = loading;
            StatusText = status;
            ShowRows();
        }
    }
}
