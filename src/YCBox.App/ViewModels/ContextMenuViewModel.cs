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
using YCBox.Core.ShellIcons;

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

        /// <summary>外壳图标：软件加到“此电脑”和导航栏里的图标。</summary>
        Shell,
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
        private ShellIconEntry Shell => Entry as ShellIconEntry;

        internal string Id => Basic?.Id ?? Special?.Id ?? Advanced?.Id ?? Shell?.Id;

        public string Name => Basic?.Name ?? Special?.Name ?? Advanced?.Name ?? Shell?.Name;

        public bool Enabled => Shell != null ? !Shell.IsHidden : Basic?.Enabled ?? Special?.Enabled ?? Advanced?.Enabled ?? false;

        public bool ReadOnly => Shell != null ? false : Basic?.ReadOnly ?? Special?.ReadOnly ?? Advanced?.ReadOnly ?? true;

        /// <summary>外壳图标：注册的程序已经不在了（卸载后留下的）。</summary>
        public bool IsBroken => Shell != null && Shell.IsBroken && !Shell.IsHidden;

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
                if (Shell != null)
                    return Shell.Place == ShellIconPlace.ThisPC ? "此电脑" : "导航栏（资源管理器左侧）";
                if (Special != null)
                    return Special.ModuleDisplay;
                return Advanced.ModuleDisplay + (string.IsNullOrWhiteSpace(Advanced.Group) ? "" : " · " + Advanced.Group);
            }
        }

        /// <summary>“此电脑”或资源管理器左边一栏里的图标（不是右键菜单）。</summary>
        internal bool IsShellIcon => Shell != null;

        /// <summary>快速优化里用的通俗说明：出现在哪里、哪个软件加的。</summary>
        internal string PlainWhere
        {
            get
            {
                if (Shell != null)
                    return Shell.Place == ShellIconPlace.ThisPC ? "在“此电脑”里" : "在资源管理器左边一栏";
                var scene = Basic?.Scene;
                return string.IsNullOrWhiteSpace(scene) ? "在右键菜单里" : "右键点“" + scene + "”时出现";
            }
        }

        /// <summary>加这一项的软件；认不出是 null。</summary>
        internal string PlainOwner
        {
            get
            {
                if (Shell != null)
                {
                    var presentation = _owner.PresentationFor(Shell.Id);
                    return Shell.Vendor ?? (presentation != null && presentation.Confidence == "Confirmed" ? presentation.SoftwareName : null);
                }
                var software = Basic?.SoftwareName ?? Special?.SoftwareName ?? Advanced?.SoftwareName;
                return string.IsNullOrWhiteSpace(software) || software == "正在识别…" ? null : software;
            }
        }

        public string SoftwareText
        {
            get
            {
                if (Shell != null)
                {
                    var presentation = _owner.PresentationFor(Shell.Id);
                    var owner = Shell.Vendor
                                ?? (presentation != null && presentation.Confidence == "Confirmed" ? presentation.SoftwareName : null)
                                ?? "来源未确认";
                    return owner + " · " + Shell.ScopeText;
                }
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
                if (Shell != null)
                {
                    if (Shell.IsHidden)
                        return "已从" + (Shell.Place == ShellIconPlace.ThisPC ? "此电脑" : "导航栏") + "移除，备份在 YCBox 里，打开开关就能恢复";
                    if (Shell.IsBroken)
                        return "程序已经不在了，这是卸载后留下的图标";
                    return Shell.TargetFolder ?? Shell.ComponentPath;
                }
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
                if (Shell != null)
                {
                    text.AppendLine("出现在：" + GroupName + "（" + Shell.ScopeText + "）");
                    if (Shell.Vendor != null)
                        text.AppendLine("厂商：" + Shell.Vendor + "（按流氓软件克星的厂商规则识别）");
                    if (!string.IsNullOrWhiteSpace(Shell.ComponentPath))
                        text.AppendLine("组件：" + Shell.ComponentPath);
                    if (!string.IsNullOrWhiteSpace(Shell.TargetFolder))
                        text.AppendLine("指向文件夹：" + Shell.TargetFolder);
                    text.AppendLine("组件编号：" + Shell.Clsid);
                    text.AppendLine("位置：" + Shell.Location);
                    text.Append(Shell.IsHidden
                        ? "当前已移除，打开开关按备份恢复。"
                        : "关掉开关会先备份再移除，只是不再显示这个图标，不会卸载软件，也不会动网盘里的文件。\n软件更新或重新登录后可能会把图标再加回来。");
                    return text.ToString();
                }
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

        internal System.Drawing.Image SoftwareIcon => Basic?.SoftwareIcon ?? Special?.SoftwareIcon ?? Advanced?.SoftwareIcon
                                                       ?? (Shell != null ? _owner.PresentationFor(Shell.Id)?.Icon ?? SoftwarePresentationResolver.PlaceholderIcon : null);

        internal void RefreshPresentation()
        {
            Icon = RogueStore.ToImageSource(SoftwareIcon);
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(SoftwareText));
            OnPropertyChanged(nameof(DetailText));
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
            RestartExplorerCommand = new RelayCommand(_ => RestartExplorer(), _ => !IsBusy);
        }

        public ObservableCollection<MenuItemViewModel> Items { get; } = new ObservableCollection<MenuItemViewModel>();
        public ICollectionView ItemsView { get; }

        /// <summary>厂商规则（和流氓软件页共用）。</summary>
        public RogueRulesViewModel Rules => RogueRulesViewModel.Shared;

        public ICommand RefreshCommand { get; }
        public ICommand RestartExplorerCommand { get; }
        public ICommand RecoveryCommand { get; }

        public bool IsBusy => _loading || _working;
        public bool ShowLoading => _loading && Items.Count == 0;
        public bool ShowList => Items.Count > 0;
        public bool ShowEmpty => !_loading && Items.Count == 0 && _loaded.Contains(_section);

        public string EmptyText =>
            _section == MenuSection.ThirdParty ? "没有发现第三方软件加的右键菜单。"
            : _section == MenuSection.Shell ? "“此电脑”和导航栏里没有第三方软件加的图标。"
            : "这个分区没有项目。";

        // ---- 分区 ----

        /// <summary>分区页签：0 第三方，1 新建/发送到/打开方式，2 系统与高级。</summary>
        public int SectionIndex
        {
            get => (int)_section;
            set
            {
                if (value >= 0 && value <= 3)
                    SetSection((MenuSection)value);
            }
        }

        public bool IsThirdPartySection { get => _section == MenuSection.ThirdParty; set { if (value) SetSection(MenuSection.ThirdParty); } }
        public bool IsSpecialSection { get => _section == MenuSection.Special; set { if (value) SetSection(MenuSection.Special); } }
        public bool IsAdvancedSection { get => _section == MenuSection.Advanced; set { if (value) SetSection(MenuSection.Advanced); } }
        public bool IsShellSection => _section == MenuSection.Shell;

        public string SectionHint
        {
            get
            {
                switch (_section)
                {
                    case MenuSection.Special:
                        return "右键“新建”里的文件类型、“发送到”里的目标、“打开方式”里的程序，以及被屏蔽的右键组件。";
                    case MenuSection.Shell:
                        return "软件加到“此电脑”和资源管理器左侧导航栏里的图标（网盘、云文档等）。Windows 自带的不显示。关掉开关会先备份再移除，不会卸载软件，也不会动网盘里的文件。";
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
            OnPropertyChanged(nameof(IsShellSection));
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
                    StatusText = section == MenuSection.Shell
                        ? "已隐藏 " + _shellSystemCount + " 个 Windows 自带的图标（不能处理）。"
                        : warnings > 0 ? warnings + " 个受保护的位置读不了。" : null;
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

        private (List<object> Entries, int Warnings) Enumerate(DataStore store, MenuSection section)
        {
            YCBox.Core.Rogue.RogueRules.EnsureLoaded();
            switch (section)
            {
                case MenuSection.Shell:
                {
                    var icons = new ShellIconService().Enumerate(out var system);
                    _shellSystemCount = system;
                    return (icons.Cast<object>().ToList(), 0);
                }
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

        /// <summary>导航栏的图标要重启资源管理器才会更新（任务栏和打开的文件夹窗口会闪一下）。</summary>
        private async void RestartExplorer()
        {
            if (!await Dialog.ConfirmAsync("重启资源管理器", "任务栏和打开的文件夹窗口会关掉再重新出现，正在复制的文件会中断。", "重启", kind: DialogKind.Warning))
                return;
            try
            {
                foreach (var process in System.Diagnostics.Process.GetProcessesByName("explorer"))
                {
                    using (process)
                    {
                        try
                        {
                            process.Kill();
                            process.WaitForExit(5000);
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                // Windows 一般会自己把资源管理器拉起来；没拉起来就手动启动
                System.Threading.Thread.Sleep(1500);
                if (System.Diagnostics.Process.GetProcessesByName("explorer").Length == 0)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                StatusText = "资源管理器已重启。";
            }
            catch (Exception ex)
            {
                NoticeText = "没能重启资源管理器：" + ex.Message;
            }
        }

        internal SoftwarePresentation PresentationFor(string id) =>
            id != null && _presentations.TryGetValue(id, out var presentation) ? presentation : null;

        private int _shellSystemCount;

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
                    case ShellIconEntry shell:
                        _presentations.GetOrAdd(shell.Id, _ => SoftwarePresentationResolver.Resolve(new SoftwarePresentationEvidence
                        {
                            DeclaredName = shell.Name,
                            IconValue = shell.IconValue,
                            FilePath = shell.ComponentPath,
                            Clsid = shell.Clsid,
                            TechnicalLocation = shell.Location,
                        }));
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
            if (row.Entry is ShellIconEntry shell)
            {
                await MutateAsync(row, store =>
                {
                    var service = new ShellIconService();
                    if (enable)
                        service.Restore(shell);
                    else
                        service.Hide(shell);
                    return null;
                }, (enable ? "已恢复：" : "已移除：") + row.Name + "。" + (shell.Place == ShellIconPlace.NavigationPane
                    ? "导航栏没变的话，点“重启资源管理器”。"
                    : "此电脑窗口按 F5 刷新就能看到。"));
                return;
            }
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
            if (!await Dialog.ConfirmAsync("删除右键菜单“" + row.Name + "”", "完整的注册表项会先备份到恢复中心，删除后也可以还原。\n只是想暂时不显示的话，关掉开关就行。",
                    "删除", kind: DialogKind.Warning, danger: true))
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
                if (!(ex is InvalidOperationException))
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

        // ---- 快速开始 ----

        /// <summary>快速开始默认勾选：软件已经卸载、点不开的图标，以及流氓软件规则认出厂商的“此电脑”/导航栏图标。</summary>
        internal static bool IsQuickStartDefault(MenuItemViewModel row) =>
            row.Entry is ShellIconEntry shell && !shell.IsHidden && (shell.IsBroken || !string.IsNullOrEmpty(shell.Vendor));

        /// <summary>快速开始能处理的：还显示着、可以关掉的（Windows 自带的本来就不列出）。</summary>
        internal static bool IsQuickStartCandidate(MenuItemViewModel row) => row.Enabled && row.CanToggle;

        /// <summary>快速开始：读取“此电脑”/导航栏图标和第三方右键菜单（重新读，不用缓存），返回能处理的项目。</summary>
        internal async Task<List<MenuItemViewModel>> LoadForQuickStartAsync()
        {
            _loaded.Clear();
            _rows.Clear();
            var result = new List<MenuItemViewModel>();
            foreach (var section in new[] { MenuSection.Shell, MenuSection.ThirdParty })
            {
                await LoadAsync(section);
                if (_rows.TryGetValue(section, out var rows))
                    result.AddRange(rows.Where(IsQuickStartCandidate));
            }
            return result;
        }

        /// <summary>截图模式用：已经摆好的示例数据里能处理的项目。</summary>
        internal List<MenuItemViewModel> RowsForQuickStart() =>
            new[] { MenuSection.Shell, MenuSection.ThirdParty }
                .SelectMany(s => _rows.TryGetValue(s, out var rows) ? rows : new List<MenuItemViewModel>())
                .Where(IsQuickStartCandidate).ToList();

        /// <summary>快速开始：确认后隐藏这些项目（都先备份），返回 (成功, 失败) 个数；用户取消返回 null。</summary>
        internal async Task<(int Done, int Failed)?> HideForQuickStartAsync(IList<MenuItemViewModel> rows)
        {
            if (rows.Count == 0)
                return null;
            if (!await Dialog.ConfirmAsync("隐藏 " + rows.Count + " 个图标和菜单",
                    "只是不再显示，不会卸载软件，也不会动网盘里的文件。隐藏前会先备份，以后可以在“右键菜单”页重新打开。", "隐藏",
                    detail: string.Join("、", rows.Take(8).Select(r => r.Name)) + (rows.Count > 8 ? " 等" : "")))
                return null;

            _working = true;
            NoticeText = null;
            OnStateChanged();
            var done = 0;
            var failed = new List<string>();
            try
            {
                var store = RogueStore.Store;
                var items = rows.Select(r => (r.Name, r.Entry)).ToList();
                await Task.Run(() =>
                {
                    var shells = new ShellIconService();
                    foreach (var (name, entry) in items)
                    {
                        try
                        {
                            if (entry is ShellIconEntry shell)
                            {
                                shells.Hide(shell);
                                done++;
                                continue;
                            }
                            CleanupBatch batch;
                            switch (entry)
                            {
                                case ContextMenuEntry basic: batch = new ContextMenuMutationService(store).SetEnabled(basic, false); break;
                                case SpecialMenuEntry special: batch = new SpecialContextMenuMutationService(store).SetEnabled(special, false); break;
                                default: batch = new AdvancedContextMenuMutationService(store).SetEnabled((AdvancedMenuEntry)entry, false); break;
                            }
                            if (batch?.Results?.Any(r => r.Status == "Failed" || r.Status == "RestoreFailed") == true)
                                failed.Add(name);
                            else
                                done++;
                        }
                        catch (Exception ex)
                        {
                            if (!(ex is InvalidOperationException))
                                Logger.Error("快速开始：隐藏右键菜单失败", ex);
                            failed.Add(name);
                        }
                    }
                });
            }
            finally
            {
                _working = false;
                _loaded.Clear();
                _rows.Clear();
                OnStateChanged();
            }
            if (failed.Count > 0)
                NoticeText = "没有成功：" + string.Join("、", failed.Take(3)) + (failed.Count > 3 ? " 等" : "") + "。";
            await LoadAsync(_section);
            return (done, failed.Count);
        }

        // ---- 截图模式 ----

        internal void ShowPreview(MenuSection section, List<object> entries, string status, bool loading = false)
        {
            _generation++;
            _section = section;
            OnPropertyChanged(nameof(IsThirdPartySection));
            OnPropertyChanged(nameof(IsSpecialSection));
            OnPropertyChanged(nameof(IsAdvancedSection));
            OnPropertyChanged(nameof(IsShellSection));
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
