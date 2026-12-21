using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RogueCleanerV2;
using YCBox.App.Infrastructure;
using YCBox.Core.ShellIcons;

namespace YCBox.App.ViewModels
{
    /// <summary>右键菜单的四种数据来源（各读各的，读一次缓存起来）。</summary>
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

    /// <summary>
    /// 左边一栏的一个位置：“在文件上点右键”“右键 → 新建”等。
    /// 一个位置的项目来自一个或几个数据来源，按条件挑出来；同一项可以出现在几个位置（如文件和文件夹上都有的菜单）。
    /// </summary>
    public sealed class MenuPlace : ObservableObject
    {
        private int? _count;
        private bool _isVisible = true;

        private MenuPlace(string title)
        {
            Title = title;
            IsHeader = true;
        }

        internal MenuPlace(string key, string title, string icon, string heading, string hint, MenuSection[] sections, Func<MenuItemViewModel, bool> match)
        {
            Key = key;
            Title = title;
            Icon = Geometry.Parse(icon);
            Icon.Freeze();
            Heading = heading;
            Hint = hint;
            Sections = sections;
            Match = match;
        }

        internal static MenuPlace Header(string title) => new MenuPlace(title);

        internal string Key { get; }
        public string Title { get; }
        public Geometry Icon { get; }

        /// <summary>右边的标题，如“在文件上点右键”。</summary>
        public string Heading { get; }

        /// <summary>标题下面一句话：具体指哪里。</summary>
        public string Hint { get; }

        /// <summary>分组标题（“在哪里点右键”），不能选。</summary>
        public bool IsHeader { get; }

        internal MenuSection[] Sections { get; }
        internal Func<MenuItemViewModel, bool> Match { get; }

        /// <summary>预览里排在软件项目前面、后面的 Windows 自带项目（灰色）。以“›”结尾的画一个下级箭头。</summary>
        internal string[] SystemTop { get; set; } = new string[0];
        internal string[] SystemBottom { get; set; } = new string[0];

        /// <summary>预览里最多画几个项目；0 = 这个位置不画预览。</summary>
        internal int PreviewLimit { get; set; }

        /// <summary>预览上方的标题。</summary>
        internal string PreviewTitle { get; set; }

        /// <summary>预览下面的说明。</summary>
        internal string PreviewNote { get; set; }

        /// <summary>预览里没有软件项目时写什么。</summary>
        internal string PreviewEmpty { get; set; } = "没有软件加的项目";

        /// <summary>清单按 GroupName 再分组（此电脑 / 导航栏，高级里的各个模块）。</summary>
        internal bool GroupRows { get; set; }

        /// <summary>没有项目时整个位置不显示（“其他位置”）。</summary>
        internal bool HideWhenEmpty { get; set; }

        internal string EmptyText { get; set; } = "这里没有项目。";

        internal bool HasPreview => PreviewLimit > 0;

        /// <summary>项目数；还没读过是空白。</summary>
        public string CountText => _count?.ToString() ?? "";

        public bool IsVisible
        {
            get => _isVisible;
            private set => SetProperty(ref _isVisible, value);
        }

        internal void SetCount(int? count)
        {
            if (_count == count)
                return;
            _count = count;
            OnPropertyChanged(nameof(CountText));
            IsVisible = !HideWhenEmpty || count > 0;
        }
    }

    /// <summary>菜单预览的一行：Windows 自带项目、软件加的项目、分隔线或“还有 N 项”。</summary>
    public sealed class MenuPreviewLine
    {
        public string Text { get; set; }
        public ImageSource Icon { get; set; }
        public bool IsSystem { get; set; }
        public bool HasArrow { get; set; }
        public bool IsSeparator { get; set; }
        public bool IsNote { get; set; }
    }

    /// <summary>右键菜单的一项（上游三种条目和外壳图标统一包一层）。</summary>
    public sealed class MenuItemViewModel : ObservableObject
    {
        private readonly ContextMenuViewModel _owner;
        private ImageSource _icon;
        private string _listGroup;
        private int _listOrder;

        internal MenuItemViewModel(ContextMenuViewModel owner, MenuSection section, object entry)
        {
            _owner = owner;
            Section = section;
            Entry = entry;
            ToggleCommand = new AsyncCommand(() => owner.ToggleAsync(this), () => CanToggle && !owner.IsBusyFor(Section));
            DeleteCommand = new AsyncCommand(() => owner.DeleteAsync(this), () => CanDelete && !owner.IsBusyFor(Section));
        }

        internal MenuSection Section { get; }
        internal object Entry { get; private set; }

        public ICommand ToggleCommand { get; }
        public ICommand DeleteCommand { get; }

        private ContextMenuEntry Basic => Entry as ContextMenuEntry;
        private SpecialMenuEntry Special => Entry as SpecialMenuEntry;
        private AdvancedMenuEntry Advanced => Entry as AdvancedMenuEntry;
        private ShellIconEntry Shell => Entry as ShellIconEntry;

        internal string Id => Basic?.Id ?? Special?.Id ?? Advanced?.Id ?? Shell?.Id;

        /// <summary>“新建”里的一项：上游给的是扩展名（.docx），这里换成菜单里看到的名字（Microsoft Word 文档）。</summary>
        private bool IsShellNew => Special != null && Special.Module != null && Special.Module.StartsWith("ShellNew", StringComparison.Ordinal);

        internal string ModuleKey => Special?.Module ?? Advanced?.Module;

        /// <summary>右键菜单出现的位置（上游的叫法，如“所有文件系统对象”）。</summary>
        internal string Scene => Basic?.Scene;

        public string Name
        {
            get
            {
                if (IsShellNew)
                    return _owner.TypeNameFor(Special.Name) ?? Special.Name;
                return Basic?.Name ?? Special?.Name ?? Advanced?.Name ?? Shell?.Name;
            }
        }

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

        /// <summary>行上的“删除”只在隐藏以后出现：先关掉看看，确定不要了再删。显示着的项目在行的右键菜单里也能删。</summary>
        public bool ShowDeleteLink => CanDelete && !Enabled;

        /// <summary>位置里再分组时用的名字（此电脑 / 导航栏，高级里的模块）。</summary>
        public string GroupName
        {
            get
            {
                if (Basic != null)
                    return ContextMenuViewModel.SceneTitle(Basic.Scene);
                if (Shell != null)
                    return Shell.Place == ShellIconPlace.ThisPC ? "此电脑" : "导航栏（文件夹窗口左边一栏）";
                if (Special != null)
                    return Special.ModuleDisplay;
                return Advanced.ModuleDisplay + (string.IsNullOrWhiteSpace(Advanced.Group) ? "" : " · " + Advanced.Group);
            }
        }

        /// <summary>清单分组用：由页面按当前位置或搜索结果设置。</summary>
        public string ListGroup
        {
            get => _listGroup;
            internal set => SetProperty(ref _listGroup, value);
        }

        /// <summary>排序用：搜索结果按左边位置的顺序分组。</summary>
        public int ListOrder
        {
            get => _listOrder;
            internal set => SetProperty(ref _listOrder, value);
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
                return Basic == null ? "在右键菜单里" : ContextMenuViewModel.ScenePlain(Basic.Scene);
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
                if (IsShellNew)
                    return string.Join(" · ", new[] { Special.Name, Special.Scope }.Where(s => !string.IsNullOrWhiteSpace(s)));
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
                if (Basic != null)
                    return ContextMenuViewModel.SceneNote(Basic.Scene);
                if (IsShellNew)
                    return null;
                if (Special != null)
                    return Special.Detail;
                if (Advanced != null)
                    return Advanced.Detail;
                if (Shell != null)
                {
                    if (Shell.IsHidden)
                        return "已从" + (Shell.Place == ShellIconPlace.ThisPC ? "此电脑" : "导航栏") + "移除，打开开关可恢复";
                    if (Shell.IsBroken)
                        return "程序已卸载，图标已失效";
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
                        text.AppendLine("厂商：" + Shell.Vendor + "");
                    if (!string.IsNullOrWhiteSpace(Shell.ComponentPath))
                        text.AppendLine("组件：" + Shell.ComponentPath);
                    if (!string.IsNullOrWhiteSpace(Shell.TargetFolder))
                        text.AppendLine("指向文件夹：" + Shell.TargetFolder);
                    text.AppendLine("组件编号：" + Shell.Clsid);
                    text.AppendLine("位置：" + Shell.Location);
                    text.Append(Shell.IsHidden
                        ? "已移除，打开开关可恢复。"
                        : "关闭后备份并移除图标，不影响软件。软件更新后可能重新出现。");
                    return text.ToString();
                }
                if (Basic != null)
                {
                    if (!string.IsNullOrWhiteSpace(Basic.NameReadStatus))
                        text.AppendLine(Basic.NameReadStatus);
                    text.AppendLine("来源：" + (string.IsNullOrWhiteSpace(Basic.IdentityExplanation) ? (Basic.SoftwareName ?? "未确认") : Basic.IdentityExplanation));
                    text.AppendLine("出现在：" + ContextMenuViewModel.ScenePlain(Basic.Scene) + "（" + Basic.Scope + "）");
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
                    if (IsShellNew)
                    {
                        text.AppendLine("文件类型：" + Special.Name);
                        if (!string.IsNullOrWhiteSpace(Special.Detail))
                            text.AppendLine("新建时使用：" + Special.Detail);
                    }
                    else if (!string.IsNullOrWhiteSpace(DetailText))
                        text.AppendLine(DetailText);
                    if (!string.IsNullOrWhiteSpace(Advanced?.TitleProbeStatus))
                        text.AppendLine(Advanced.TitleProbeStatus);
                    if (!string.IsNullOrWhiteSpace(key))
                        text.AppendLine("位置：" + hive + "\\" + key);
                    if (!string.IsNullOrWhiteSpace(file))
                        text.AppendLine("文件：" + file);
                }
                text.Append(Enabled ? "隐藏后可在恢复中心还原。" : "已隐藏，打开开关可恢复。");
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

        /// <summary>重新读取后换成新的条目（同一项保留同一个对象，清单不跳动）。</summary>
        internal void Replace(object entry)
        {
            Entry = entry;
            Icon = RogueStore.ToImageSource(SoftwareIcon);
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>
    /// “右键菜单”页：调用流氓软件克星（RogueCleaner，MIT）的右键菜单服务，列出、显示/隐藏、删除右键菜单项。
    /// 左边按“在哪里点右键”分位置，右边是这个位置的清单，以及菜单现在大概长什么样的预览。
    /// 每次修改都会先备份，记录进恢复中心（和“流氓软件”页共用）。
    /// </summary>
    public sealed class ContextMenuViewModel : ObservableObject
    {
        private static readonly MenuSection[] AllSections = { MenuSection.ThirdParty, MenuSection.Special, MenuSection.Advanced, MenuSection.Shell };

        private readonly Func<Task> _openRecovery;
        private readonly Action _openClassicSetting;
        private bool _classicMenuOn;
        private readonly Dictionary<MenuSection, List<MenuItemViewModel>> _rows = new Dictionary<MenuSection, List<MenuItemViewModel>>();
        private readonly HashSet<MenuSection> _loaded = new HashSet<MenuSection>();
        private readonly HashSet<MenuSection> _loading = new HashSet<MenuSection>();
        private readonly Dictionary<MenuSection, int> _generation = AllSections.ToDictionary(s => s, s => 0);
        private readonly Dictionary<MenuSection, string> _sectionStatus = new Dictionary<MenuSection, string>();
        private readonly SemaphoreSlim _enumerateLock = new SemaphoreSlim(1, 1);
        private MenuPlace _place;
        private bool _working;
        private bool _previewMode;
        private string _searchText;
        private string _actionText;
        private string _noticeText;
        private IReadOnlyList<MenuPreviewLine> _previewLines = new MenuPreviewLine[0];
        private int _shellSystemCount;

        /// <summary>软件识别结果按条目缓存：切换显示/隐藏后重新读取列表时不用再识别一遍。</summary>
        private readonly ConcurrentDictionary<string, SoftwarePresentation> _presentations = new ConcurrentDictionary<string, SoftwarePresentation>();

        /// <summary>“新建”里文件类型的显示名（.docx → Microsoft Word 文档）。</summary>
        private readonly ConcurrentDictionary<string, string> _typeNames = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <param name="openClassicSetting">跳到系统优化里的“右键菜单恢复经典样式”（开关和备份都由系统优化负责）。</param>
        public ContextMenuViewModel(Func<Task> openRecovery, Action openClassicSetting = null)
        {
            _openRecovery = openRecovery;
            _openClassicSetting = openClassicSetting;
            OpenClassicSettingCommand = new RelayCommand(_ => _openClassicSetting?.Invoke(), _ => _openClassicSetting != null);
            Places = BuildPlaces();
            _place = Places.First(p => !p.IsHeader);
            ItemsView = CollectionViewSource.GetDefaultView(Items);
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(MenuItemViewModel.ListOrder), ListSortDirection.Ascending));
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(MenuItemViewModel.ListGroup), ListSortDirection.Ascending));
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(MenuItemViewModel.Name), ListSortDirection.Ascending));
            RefreshCommand = new AsyncCommand(RefreshAsync, () => !IsBusy && !Rules.IsUpdating);
            Rules.Updated += async (_, __) =>
            {
                // 换了规则，“是不是第三方”要重新识别
                _presentations.Clear();
                if (_loaded.Count == 0 || IsBusy)
                    return;
                await RefreshAsync();
            };
            RecoveryCommand = new AsyncCommand(() => _openRecovery(), () => !IsBusy);
            RestartExplorerCommand = new RelayCommand(_ => RestartExplorer(), _ => !IsBusy);
        }

        public ObservableCollection<MenuItemViewModel> Items { get; } = new ObservableCollection<MenuItemViewModel>();
        public ICollectionView ItemsView { get; }

        /// <summary>左边一栏：分组标题和位置。</summary>
        public IReadOnlyList<MenuPlace> Places { get; }

        /// <summary>厂商规则（和流氓软件页共用）。</summary>
        public RogueRulesViewModel Rules => RogueRulesViewModel.Shared;

        public ICommand RefreshCommand { get; }
        public ICommand RestartExplorerCommand { get; }
        public ICommand RecoveryCommand { get; }
        public ICommand OpenClassicSettingCommand { get; }

        // ---- 位置 ----

        private static readonly Dictionary<string, string[]> ScenePlaces = new Dictionary<string, string[]>
        {
            ["所有文件"] = new[] { "file" },
            ["未知文件"] = new[] { "file" },
            ["文件右键"] = new[] { "file" },
            ["所有文件系统对象"] = new[] { "file", "folder" },
            ["文件夹"] = new[] { "folder" },
            ["文件夹对象"] = new[] { "folder" },
            ["文件夹右键"] = new[] { "folder" },
            ["文件夹背景"] = new[] { "background" },
            ["桌面背景"] = new[] { "background" },
            ["文件夹空白处右键"] = new[] { "background" },
            ["快捷方式"] = new[] { "shortcut" },
            ["可执行文件"] = new[] { "program" },
            ["磁盘"] = new[] { "drive" },
            ["磁盘右键"] = new[] { "drive" },
            ["磁盘拖放"] = new[] { "drag" },
            ["文件夹拖放"] = new[] { "drag" },
        };

        private static readonly string[] OtherPlace = { "other" };

        private static string[] PlacesOf(string scene) => scene != null && ScenePlaces.TryGetValue(scene, out var places) ? places : OtherPlace;

        private static bool InPlace(MenuItemViewModel row, string key) => row.Section == MenuSection.ThirdParty && Array.IndexOf(PlacesOf(row.Scene), key) >= 0;

        /// <summary>上游的位置名换成大白话，用于分组和提示（“所有文件系统对象” → “文件和文件夹”）。</summary>
        internal static string SceneTitle(string scene)
        {
            switch (scene)
            {
                case "所有文件": return "文件";
                case "未知文件": return "没有打开方式的文件";
                case "所有文件系统对象": return "文件和文件夹";
                case "文件夹对象": return "文件夹和库";
                case "文件夹背景": return "文件夹里的空白处";
                case "桌面背景": return "桌面空白处";
                case "可执行文件": return "程序";
                case "磁盘拖放": return "右键拖到磁盘上";
                case "文件夹拖放": return "右键拖到文件夹上";
                case "文件右键":
                case "文件夹右键":
                case "文件夹空白处右键":
                case "磁盘右键":
                case "文件资源管理器右键":
                    return "Windows 11 新式菜单";
                default:
                    return string.IsNullOrWhiteSpace(scene) ? "其他位置" : scene;
            }
        }

        /// <summary>快速开始、提示框里的说法：“右键点文件时出现”。</summary>
        internal static string ScenePlain(string scene)
        {
            switch (scene)
            {
                case "磁盘拖放": return "用右键把文件拖到磁盘上时出现";
                case "文件夹拖放": return "用右键把文件拖到文件夹上时出现";
                case "文件右键": return "右键点文件时出现（Windows 11 新式菜单）";
                case "文件夹右键": return "右键点文件夹时出现（Windows 11 新式菜单）";
                case "文件夹空白处右键": return "右键点空白处时出现（Windows 11 新式菜单）";
                case "磁盘右键": return "右键点磁盘时出现（Windows 11 新式菜单）";
                case null:
                case "":
                    return "在右键菜单里";
                default:
                    return "右键点" + SceneTitle(scene) + "时出现";
            }
        }

        /// <summary>同一位置里，范围更宽或更窄的项目在名字下面补一句（只在“所有文件”这类最常见的位置上不写）。</summary>
        internal static string SceneNote(string scene)
        {
            switch (scene)
            {
                case "所有文件系统对象": return "文件和文件夹上都有";
                case "未知文件": return "只在没有默认打开程序的文件上出现";
                case "文件夹对象": return "文件夹、库等位置都有";
                case "桌面背景": return "只在桌面空白处出现";
                case "文件夹背景": return "在文件夹窗口里的空白处出现";
                case "磁盘拖放": return "右键拖到磁盘上时出现";
                case "文件夹拖放": return "右键拖到文件夹上时出现";
                case "文件右键":
                case "文件夹右键":
                case "文件夹空白处右键":
                case "磁盘右键":
                case "文件资源管理器右键":
                    return "在 Windows 11 新式菜单里";
                default:
                    return null;
            }
        }

        private static IReadOnlyList<MenuPlace> BuildPlaces()
        {
            var third = new[] { MenuSection.ThirdParty };
            var special = new[] { MenuSection.Special };
            const string commonNote = "灰色的是 Windows 自带的项目。关掉的项目不会出现在菜单里。";
            MenuPlace RightClick(string key, string title, string icon, string heading, string hint, string[] top, string[] bottom) =>
                new MenuPlace(key, title, icon, heading, hint, third, r => InPlace(r, key))
                {
                    SystemTop = top,
                    SystemBottom = bottom,
                    PreviewLimit = 6,
                    PreviewTitle = "菜单现在大概是这样",
                    PreviewNote = commonNote,
                    EmptyText = "没有软件在这里加菜单。",
                };

            return new[]
            {
                MenuPlace.Header("在哪里点右键"),
                RightClick("file", "文件", "M 4,1.5 H 9.5 L 12.5,4.5 V 14.5 H 4 Z M 9.5,1.5 V 4.5 H 12.5",
                    "在文件上点右键", "右键点任意文件时，软件加进菜单的项目。关掉后菜单里不再出现，不影响软件本身。",
                    new[] { "打开", "打开方式 ›" }, new[] { "复制", "删除", "属性" }),
                RightClick("folder", "文件夹", "M 1.5,4 A 1,1 0 0 1 2.5,3 H 6 L 7.5,4.5 H 13.5 A 1,1 0 0 1 14.5,5.5 V 12.5 A 1,1 0 0 1 13.5,13.5 H 2.5 A 1,1 0 0 1 1.5,12.5 Z",
                    "在文件夹上点右键", "右键点文件夹时，软件加进菜单的项目。",
                    new[] { "打开", "在新窗口中打开" }, new[] { "复制", "删除", "属性" }),
                RightClick("background", "空白处", "M 1.5,2.5 H 14.5 V 13.5 H 1.5 Z M 6.5,6 V 11.5 L 8,10 L 9.3,12.3 M 8,10 H 10 Z",
                    "在空白处点右键", "桌面空白处，或文件夹窗口里没有文件的地方。",
                    new[] { "查看 ›", "排序方式 ›", "刷新" }, new[] { "新建 ›", "属性" }),
                RightClick("shortcut", "快捷方式", "M 2.5,2.5 H 13.5 V 13.5 H 2.5 Z M 6,10 L 10,6 M 7,6 H 10 V 9",
                    "在快捷方式上点右键", "桌面和开始菜单里带小箭头的图标。",
                    new[] { "打开", "打开文件所在的位置" }, new[] { "复制", "删除", "属性" }),
                RightClick("program", "程序", "M 1.5,2.5 H 14.5 V 13.5 H 1.5 Z M 1.5,5.5 H 14.5",
                    "在程序上点右键", "右键点 .exe 程序文件时。",
                    new[] { "打开", "以管理员身份运行" }, new[] { "复制", "删除", "属性" }),
                RightClick("drive", "磁盘", "M 1.5,5 H 14.5 V 11 H 1.5 Z M 11,8 H 12",
                    "在磁盘上点右键", "“此电脑”里的 C 盘、D 盘、U 盘等。",
                    new[] { "打开", "在新窗口中打开" }, new[] { "格式化…", "属性" }),
                RightClick("drag", "右键拖动", "M 8,1.5 V 14.5 M 1.5,8 H 14.5 M 6,3.5 L 8,1.5 L 10,3.5 M 6,12.5 L 8,14.5 L 10,12.5 M 3.5,6 L 1.5,8 L 3.5,10 M 12.5,6 L 14.5,8 L 12.5,10",
                    "按住右键拖动文件", "用右键把文件拖到文件夹或磁盘上，松开时弹出的菜单。",
                    new[] { "复制到当前位置", "移动到当前位置", "在当前位置创建快捷方式" }, new[] { "取消" }),
                new MenuPlace("other", "其他位置", "M 2.5,4 H 13.5 M 2.5,8 H 13.5 M 2.5,12 H 13.5",
                    "其他位置", "出现在上面以外的位置的项目。", third, r => InPlace(r, "other"))
                {
                    HideWhenEmpty = true,
                    GroupRows = true,
                    EmptyText = "没有其他位置的项目。",
                },

                MenuPlace.Header("子菜单"),
                new MenuPlace("new", "新建", "M 4,1.5 H 9.5 L 12.5,4.5 V 14.5 H 4 Z M 8.25,7 V 12 M 5.75,9.5 H 10.75",
                    "右键 → 新建", "在空白处点右键，“新建”里能建的文件类型。关掉不常用的，菜单会短一些。", special,
                    r => r.Section == MenuSection.Special && r.ModuleKey == "ShellNew 新建菜单")
                {
                    SystemTop = new[] { "文件夹" },
                    PreviewLimit = 9,
                    PreviewTitle = "“新建”现在大概是这样",
                    PreviewNote = "关掉的类型不会出现在“新建”里，已有的文件不受影响。",
                    PreviewEmpty = "没有其他类型",
                    EmptyText = "“新建”里没有可以管理的项目。",
                },
                new MenuPlace("sendto", "发送到", "M 1.5,8 H 11 M 8,5 L 11,8 L 8,11 M 13.5,2.5 V 13.5",
                    "右键 → 发送到", "在文件上点右键，“发送到”里的项目。", special,
                    r => r.Section == MenuSection.Special && r.ModuleKey == "SendTo 发送到")
                {
                    PreviewLimit = 9,
                    PreviewTitle = "“发送到”现在大概是这样",
                    PreviewNote = "关掉的项目不会出现在“发送到”里。",
                    PreviewEmpty = "“发送到”是空的",
                    EmptyText = "“发送到”里没有项目。",
                },
                new MenuPlace("openwith", "打开方式", "M 2,2 H 7 V 7 H 2 Z M 9,2 H 14 V 7 H 9 Z M 2,9 H 7 V 14 H 2 Z M 9,9 H 14 V 14 H 9 Z",
                    "右键 → 打开方式", "“打开方式”里为某类文件推荐的程序，以及能出现在里面的程序。", special,
                    r => r.Section == MenuSection.Special && (r.ModuleKey == "OpenWith 打开方式" || r.ModuleKey == "OpenWith 应用程序"))
                {
                    GroupRows = true,
                    EmptyText = "“打开方式”里没有可以管理的项目。",
                },

                MenuPlace.Header("更多"),
                new MenuPlace("shell", "此电脑图标", "M 1.5,2.5 H 14.5 V 10.5 H 1.5 Z M 8,10.5 V 13.5 M 5,13.5 H 11",
                    "“此电脑”和导航栏里的图标", "网盘、云文档等软件加到“此电脑”和文件夹窗口左边一栏的图标。关掉后备份并移除。",
                    new[] { MenuSection.Shell }, r => r.Section == MenuSection.Shell)
                {
                    GroupRows = true,
                    EmptyText = "没有软件加的图标。",
                },
                new MenuPlace("advanced", "系统与高级", "M 2,4.5 H 14 M 2,11.5 H 14 M 5.5,3 V 6 M 10.5,10 V 13",
                    "系统与高级", "Win+X 菜单、Windows 11 新式菜单、IE 旧式菜单、常用附加菜单和已屏蔽的组件。不清楚作用的不要改。",
                    new[] { MenuSection.Advanced, MenuSection.Special },
                    r => r.Section == MenuSection.Advanced || (r.Section == MenuSection.Special && r.ModuleKey == "GUID 屏蔽"))
                {
                    GroupRows = true,
                },
            };
        }

        /// <summary>左边选中的位置；搜索时不选中任何位置（结果来自所有位置）。</summary>
        public MenuPlace SelectedPlace
        {
            get => IsSearching ? null : _place;
            set
            {
                if (value != null && value.IsHeader)
                {
                    // 分组标题不能选：让左边一栏退回当前位置
                    OnPropertyChanged();
                    return;
                }
                if (value == null || (value == _place && !IsSearching))
                    return;
                _place = value;
                _actionText = null;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsShellPlace));
                if (!string.IsNullOrEmpty(_searchText))
                {
                    // 在搜索结果里点了左边的位置：清掉搜索，看这个位置
                    _searchText = null;
                    OnPropertyChanged(nameof(SearchText));
                }
                ShowRows(true);
                EnsureLoaded(_place);
            }
        }

        public bool IsShellPlace => _place.Key == "shell";

        private void EnsureLoaded(MenuPlace place)
        {
            if (_previewMode)
                return;
            foreach (var section in place.Sections)
            {
                if (!_loaded.Contains(section) && !_loading.Contains(section))
                    _ = LoadAsync(section);
            }
        }

        public void OnShown()
        {
            if (_previewMode)
                return;
            // 可能刚在系统优化里开关过经典右键菜单
            RefreshPreview();
            if (!_loaded.Contains(MenuSection.ThirdParty) && !_loading.Contains(MenuSection.ThirdParty))
                _ = LoadAllAsync();
            else
                EnsureLoaded(_place);
        }

        /// <summary>先读右键菜单，再在后台读“新建/发送到”和图标，左边的数量就都有了。高级的要点进去才读。</summary>
        private async Task LoadAllAsync()
        {
            foreach (var section in _place.Sections.Concat(new[] { MenuSection.ThirdParty, MenuSection.Special, MenuSection.Shell }).Distinct().ToList())
            {
                if (!_loaded.Contains(section) && !_loading.Contains(section))
                    await LoadAsync(section);
            }
        }

        private async Task RefreshAsync()
        {
            _actionText = null;
            var sections = _loaded.Union(_place.Sections).ToList();
            foreach (var section in sections)
                await LoadAsync(section);
        }

        // ---- 搜索 ----

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                {
                    OnPropertyChanged(nameof(SelectedPlace));
                    ShowRows(true);
                }
            }
        }

        private bool IsSearching => !string.IsNullOrWhiteSpace(_searchText);

        public bool IsSearchResult => IsSearching;

        private bool MatchesSearch(MenuItemViewModel row)
        {
            var text = _searchText?.Trim();
            if (string.IsNullOrEmpty(text))
                return true;
            return Contains(row.Name, text) || Contains(row.SoftwareText, text) || Contains(row.GroupName, text) || Contains(row.DetailText, text);
        }

        private static bool Contains(string value, string text) =>
            !string.IsNullOrEmpty(value) && value.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0;

        // ---- 右边的标题、状态 ----

        public string Heading => IsSearching ? "搜索结果" : _place.Heading;

        public string Hint => IsSearching ? "在已经读取的位置里找到 " + Items.Count + " 项。点左边的位置回到清单。" : _place.Hint;

        public string StatusText
        {
            get
            {
                if (_actionText != null)
                    return _actionText;
                if (IsSearching)
                    return null;
                if (_place.Sections.Any(s => _loading.Contains(s)))
                    return _place.Sections.Select(s => _sectionStatus.TryGetValue(s, out var t) ? t : null).FirstOrDefault(t => t != null) ?? "正在读取…";
                return _sectionStatus.TryGetValue(_place.Sections[0], out var status) ? status : null;
            }
        }

        private void SetSectionStatus(MenuSection section, string text)
        {
            _sectionStatus[section] = text;
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusLine));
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
                if (Items.Count == 0)
                    return null;
                var shown = Items.Count(r => r.Enabled);
                return Items.Count + " 项 · 显示 " + shown + " · 已隐藏 " + (Items.Count - shown);
            }
        }

        /// <summary>标题下面一行：汇总 + 状态（任一为空时不留多余空格）。</summary>
        public string StatusLine => string.Join("  ", new[] { SummaryText, StatusText }.Where(t => !string.IsNullOrWhiteSpace(t)));

        public bool IsBusy => _working || _loading.Count > 0;

        /// <summary>开关、删除只在改动中或这一项所在的来源正在读取时不能点。</summary>
        internal bool IsBusyFor(MenuSection section) => _working || _loading.Contains(section);

        private bool PlaceLoading => _place.Sections.Any(s => _loading.Contains(s)) || _place.Sections.Any(s => !_loaded.Contains(s));

        public bool ShowLoading => Items.Count == 0 && (IsSearching ? false : PlaceLoading);
        public bool ShowList => Items.Count > 0;
        public bool ShowEmpty => Items.Count == 0 && !ShowLoading && (IsSearching || _place.Sections.All(s => _loaded.Contains(s)));

        public string EmptyText => IsSearching ? "没有找到“" + _searchText.Trim() + "”。" : _place.EmptyText;

        // ---- 预览 ----

        public IReadOnlyList<MenuPreviewLine> PreviewLines
        {
            get => _previewLines;
            private set => SetProperty(ref _previewLines, value);
        }

        public bool HasPreview => !IsSearching && _place.HasPreview && _place.Sections.All(s => _rows.ContainsKey(s)) && !ShowLoading;

        public string PreviewTitle => _place.PreviewTitle;

        public string PreviewNote => _place.PreviewNote + (!IsClassicMenuPlace ? ""
            : _classicMenuOn ? "已恢复经典右键菜单，这些直接显示（刚改的要重启资源管理器才生效）。"
            : "Windows 11 上，大多数要点“显示更多选项”才能看到。");

        /// <summary>这个位置的菜单在 Win11 上会被收进“显示更多选项”（右键点文件、文件夹等；“新建”在新菜单里也有）。</summary>
        private bool IsClassicMenuPlace => IsWindows11 && _place.SystemTop.Length > 0 && _place.Key != "new";

        /// <summary>Win11 还在用新右键菜单时，预览下面给一个去系统优化恢复经典菜单的链接。</summary>
        public bool ShowClassicMenuLink => HasPreview && IsClassicMenuPlace && !_classicMenuOn && _openClassicSetting != null;

        private void RefreshPreview()
        {
            if (!_previewMode)
                _classicMenuOn = YCBox.Core.Optimize.OptimizeCatalog.IsClassicMenuOn(Environment.OSVersion.Version);
            OnPropertyChanged(nameof(HasPreview));
            OnPropertyChanged(nameof(ShowClassicMenuLink));
            OnPropertyChanged(nameof(PreviewTitle));
            OnPropertyChanged(nameof(PreviewNote));
            if (!_place.HasPreview)
            {
                PreviewLines = new MenuPreviewLine[0];
                return;
            }
            var lines = new List<MenuPreviewLine>();
            foreach (var text in _place.SystemTop)
                lines.Add(SystemLine(text));
            if (lines.Count > 0)
                lines.Add(new MenuPreviewLine { IsSeparator = true });

            var shown = RowsFor(_place).Where(r => r.Enabled).OrderBy(r => r.Name, StringComparer.CurrentCulture).ToList();
            foreach (var row in shown.Take(_place.PreviewLimit))
                lines.Add(new MenuPreviewLine { Text = row.Name, Icon = row.Icon });
            if (shown.Count > _place.PreviewLimit)
                lines.Add(new MenuPreviewLine { Text = "还有 " + (shown.Count - _place.PreviewLimit) + " 项…", IsNote = true });
            if (shown.Count == 0)
                lines.Add(new MenuPreviewLine { Text = _place.PreviewEmpty, IsNote = true });

            if (_place.SystemBottom.Length > 0)
            {
                lines.Add(new MenuPreviewLine { IsSeparator = true });
                foreach (var text in _place.SystemBottom)
                    lines.Add(SystemLine(text));
            }
            PreviewLines = lines;
        }

        private static MenuPreviewLine SystemLine(string text)
        {
            var arrow = text.EndsWith(" ›", StringComparison.Ordinal);
            return new MenuPreviewLine { Text = arrow ? text.Substring(0, text.Length - 2) : text, HasArrow = arrow, IsSystem = true };
        }

        private bool IsWindows11 => (_previewMode ? _previewOs : Environment.OSVersion.Version) >= YCBox.Core.Optimize.OptimizeCatalog.Win11;

        /// <summary>截图模式用的系统版本。</summary>
        private Version _previewOs = new Version(10, 0, 22631);

        // ---- 清单 ----

        private IEnumerable<MenuItemViewModel> RowsFor(MenuPlace place) =>
            place.Sections.Distinct()
                .SelectMany(s => _rows.TryGetValue(s, out var rows) ? rows : Enumerable.Empty<MenuItemViewModel>())
                .Where(place.Match);

        private MenuPlace PrimaryPlace(MenuItemViewModel row) =>
            Places.FirstOrDefault(p => !p.IsHeader && p.Match(row)) ?? _place;

        /// <summary>按当前位置（或搜索）重新挑出清单。<paramref name="reset"/> 为 false 时只增删有变化的行，滚动位置不变。</summary>
        private void ShowRows(bool reset)
        {
            List<MenuItemViewModel> target;
            bool group;
            if (IsSearching)
            {
                target = AllSections.SelectMany(s => _rows.TryGetValue(s, out var rows) ? rows : Enumerable.Empty<MenuItemViewModel>())
                    .Where(MatchesSearch).Distinct().ToList();
                foreach (var row in target)
                {
                    var place = PrimaryPlace(row);
                    row.ListGroup = place.Title;
                    row.ListOrder = Places.ToList().IndexOf(place);
                }
                group = true;
            }
            else
            {
                target = RowsFor(_place).Distinct().ToList();
                group = _place.GroupRows;
                foreach (var row in target)
                {
                    row.ListGroup = group ? row.GroupName : null;
                    row.ListOrder = 0;
                }
            }

            var hasGroups = ItemsView.GroupDescriptions.Count > 0;
            if (group != hasGroups)
            {
                if (group)
                    ItemsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(MenuItemViewModel.ListGroup)));
                else
                    ItemsView.GroupDescriptions.Clear();
            }

            if (reset)
            {
                Items.Clear();
                foreach (var row in target)
                    Items.Add(row);
            }
            else
            {
                var keep = new HashSet<MenuItemViewModel>(target);
                for (var i = Items.Count - 1; i >= 0; i--)
                {
                    if (!keep.Contains(Items[i]))
                        Items.RemoveAt(i);
                }
                var present = new HashSet<MenuItemViewModel>(Items);
                foreach (var row in target)
                {
                    if (!present.Contains(row))
                        Items.Add(row);
                }
            }
            UpdateCounts();
            RefreshPreview();
            OnStateChanged();
        }

        private void UpdateCounts()
        {
            foreach (var place in Places)
            {
                if (place.IsHeader)
                    continue;
                // 还在第一次读取、一项都还没有时不写 0，留空
                var count = RowsFor(place).Distinct().Count();
                var loaded = place.Sections.All(s => _loaded.Contains(s) && !_loading.Contains(s));
                place.SetCount(count > 0 || loaded ? count : (int?)null);
            }
        }

        private void OnStateChanged()
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(ShowLoading));
            OnPropertyChanged(nameof(ShowList));
            OnPropertyChanged(nameof(ShowEmpty));
            OnPropertyChanged(nameof(EmptyText));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusLine));
            OnPropertyChanged(nameof(Heading));
            OnPropertyChanged(nameof(Hint));
            OnPropertyChanged(nameof(IsSearchResult));
            CommandManager.InvalidateRequerySuggested();
        }

        // ---- 读取 ----

        /// <summary>
        /// 读取一个来源。第一次读的时候，第三方菜单识别一个显示一个；再读（改过以后、刷新）时同一项沿用原来的对象，清单不跳。
        /// 几个来源不同时枚举，免得上游的服务互相干扰。
        /// </summary>
        private async Task LoadAsync(MenuSection section)
        {
            if (_previewMode)
                return;
            var generation = ++_generation[section];
            var first = !_rows.ContainsKey(section);
            _loading.Add(section);
            if (first)
                SetSectionStatus(section, "正在读取右键菜单…");
            OnStateChanged();
            var dispatcher = Application.Current.Dispatcher;
            try
            {
                List<object> entries;
                int warnings;
                await _enumerateLock.WaitAsync();
                try
                {
                    if (generation != _generation[section])
                        return;
                    (entries, warnings) = await Task.Run(() => Enumerate(RogueStore.Store, section));
                }
                finally
                {
                    _enumerateLock.Release();
                }
                if (generation != _generation[section])
                    return;

                var old = _rows.TryGetValue(section, out var previous)
                    ? previous.Where(r => r.Id != null).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First())
                    : new Dictionary<string, MenuItemViewModel>();
                MenuItemViewModel RowFor(object entry)
                {
                    var probe = new MenuItemViewModel(this, section, entry);
                    if (probe.Id != null && old.TryGetValue(probe.Id, out var existing))
                    {
                        existing.Replace(entry);
                        return existing;
                    }
                    return probe;
                }

                if (section == MenuSection.ThirdParty)
                {
                    // 第三方菜单要先识别出属于哪个软件（和上游一致：系统内置、内部技术记录都不显示）
                    var candidates = entries.Cast<ContextMenuEntry>().Where(e => !e.AdvancedOnly).ToList();
                    var rows = new List<MenuItemViewModel>();
                    if (first)
                    {
                        // 第一次：识别一个显示一个
                        _rows[section] = rows;
                        SetSectionStatus(section, "正在识别软件来源 0 / " + candidates.Count + "…");
                        var resolved = 0;
                        await Task.Run(() =>
                        {
                            foreach (var entry in candidates)
                            {
                                if (generation != _generation[section])
                                    return;
                                ApplyPresentation(entry);
                                var done = ++resolved;
                                dispatcher.BeginInvoke(new Action(() =>
                                {
                                    if (generation != _generation[section])
                                        return;
                                    if (entry.PresentationResolved && entry.IsThirdParty)
                                    {
                                        var row = new MenuItemViewModel(this, section, entry);
                                        row.RefreshPresentation();
                                        rows.Add(row);
                                        if (!IsSearching && _place.Sections.Contains(section) && _place.Match(row))
                                            Items.Add(row);
                                    }
                                    if (done % 10 == 0 || done == candidates.Count)
                                    {
                                        SetSectionStatus(section, "正在识别软件来源 " + done + " / " + candidates.Count + "…");
                                        UpdateCounts();
                                        RefreshPreview();
                                        OnStateChanged();
                                    }
                                }));
                            }
                        });
                        if (generation != _generation[section])
                            return;
                        await dispatcher.InvokeAsync(() => { });
                    }
                    else
                    {
                        // 再读：识别结果有缓存，一次换好
                        await Task.Run(() => candidates.ForEach(ApplyPresentation));
                        if (generation != _generation[section])
                            return;
                        foreach (var entry in candidates.Where(e => e.PresentationResolved && e.IsThirdParty))
                        {
                            var row = RowFor(entry);
                            row.RefreshPresentation();
                            rows.Add(row);
                        }
                        _rows[section] = rows;
                    }
                    var hidden = candidates.Count(e => e.PresentationResolved && !e.IsThirdParty);
                    SetSectionStatus(section, "另有 " + hidden + " 项 Windows 自带的菜单没有列出" + (warnings > 0 ? "；" + warnings + " 个受保护的位置读不了" : "") + "。");
                }
                else
                {
                    if (section == MenuSection.Special)
                    {
                        // “新建”里的类型名：在后台读注册表
                        var extensions = entries.OfType<SpecialMenuEntry>()
                            .Where(e => e.Module != null && e.Module.StartsWith("ShellNew", StringComparison.Ordinal))
                            .Select(e => e.Name).ToList();
                        await Task.Run(() => extensions.ForEach(e => _typeNames.GetOrAdd(e ?? "", FileTypeName)));
                        if (generation != _generation[section])
                            return;
                    }
                    var rows = entries.Select(RowFor).ToList();
                    _rows[section] = rows;
                    SetSectionStatus(section, section == MenuSection.Shell
                        ? "另有 " + _shellSystemCount + " 个 Windows 自带的图标，不能处理，没有列出。"
                        : warnings > 0 ? warnings + " 个受保护的位置读不了。" : null);
                    // 图标在后台补上
                    var list = rows.ToList();
                    _ = Task.Run(() =>
                    {
                        foreach (var row in list)
                        {
                            if (generation != _generation[section])
                                return;
                            ApplyPresentation(row.Entry);
                            dispatcher.BeginInvoke(new Action(() =>
                            {
                                row.RefreshPresentation();
                                if (_place.Sections.Contains(section))
                                    RefreshPreview();
                            }));
                        }
                    });
                }
                _loaded.Add(section);
            }
            catch (Exception ex)
            {
                Logger.Error("枚举右键菜单失败", ex);
                NoticeText = "没有读完：" + ex.Message;
                _loaded.Add(section);
                if (!_rows.ContainsKey(section))
                    _rows[section] = new List<MenuItemViewModel>();
                SetSectionStatus(section, null);
            }
            finally
            {
                if (generation == _generation[section])
                {
                    _loading.Remove(section);
                    ShowRows(false);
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

        internal string TypeNameFor(string extension) =>
            extension != null && _typeNames.TryGetValue(extension, out var name) && !string.IsNullOrWhiteSpace(name) ? name : null;

        /// <summary>
        /// “新建”菜单里显示的名字：扩展名对应的文件类型的说明（FriendlyTypeName 优先，再看默认值），和资源管理器一致。
        /// 读不到返回 null，界面显示扩展名。
        /// </summary>
        private static string FileTypeName(string extension)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(extension) || !extension.StartsWith(".", StringComparison.Ordinal))
                    return null;
                using (var ext = Registry.ClassesRoot.OpenSubKey(extension))
                {
                    var progId = ext?.GetValue("") as string;
                    if (string.IsNullOrWhiteSpace(progId))
                        return null;
                    using (var prog = Registry.ClassesRoot.OpenSubKey(progId))
                    {
                        if (prog == null)
                            return null;
                        var friendly = Indirect(prog.GetValue("FriendlyTypeName") as string);
                        if (!string.IsNullOrWhiteSpace(friendly))
                            return friendly;
                        var name = prog.GetValue("") as string;
                        return string.IsNullOrWhiteSpace(name) ? null : Indirect(name);
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string Indirect(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("@", StringComparison.Ordinal))
                return value;
            var buffer = new StringBuilder(512);
            return SHLoadIndirectString(value, buffer, buffer.Capacity, IntPtr.Zero) == 0 ? buffer.ToString() : null;
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string source, StringBuilder output, int outputSize, IntPtr reserved);

        /// <summary>导航栏的图标要重启资源管理器才会更新（任务栏和打开的文件夹窗口会闪一下）。</summary>
        private async void RestartExplorer()
        {
            if (!await Dialog.ConfirmAsync("重启资源管理器", "任务栏和文件夹窗口会短暂关闭，正在复制的文件会中断。", "重启", kind: DialogKind.Warning))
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
                SetAction("资源管理器已重启。");
            }
            catch (Exception ex)
            {
                NoticeText = "没能重启资源管理器：" + ex.Message;
            }
        }

        private void SetAction(string text)
        {
            _actionText = text;
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusLine));
        }

        internal SoftwarePresentation PresentationFor(string id) =>
            id != null && _presentations.TryGetValue(id, out var presentation) ? presentation : null;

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
                    ? "如未生效，请重启资源管理器。"
                    : "在“此电脑”按 F5 刷新。"));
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
            if (!await Dialog.ConfirmAsync("删除右键菜单“" + row.Name + "”", "删除前会备份，可在恢复中心还原。",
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
            var succeeded = false;
            try
            {
                var store = RogueStore.Store;
                var batch = await Task.Run(() => action(store));
                var failed = batch?.Results?.Where(r => r.Status == "Failed" || r.Status == "RestoreFailed").ToList() ?? new List<CleanupResult>();
                if (failed.Count > 0)
                    NoticeText = "没有成功：" + string.Join("；", failed.Select(r => r.Message).Where(m => !string.IsNullOrWhiteSpace(m)).Take(2));
                else
                    succeeded = true;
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
            // 重新读取这个来源（同一项沿用原来的行，清单不跳）。组件屏蔽、安全增强菜单会影响第三方菜单，第三方菜单也在后台重读。
            await LoadAsync(row.Section);
            if (succeeded)
                SetAction(doneText);
            if (row.Section != MenuSection.ThirdParty && _loaded.Contains(MenuSection.ThirdParty))
                _ = LoadAsync(MenuSection.ThirdParty);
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
            await LoadAsync(MenuSection.Shell);
            await LoadAsync(MenuSection.ThirdParty);
            return RowsForQuickStart();
        }

        /// <summary>已经读好的“此电脑”/导航栏图标和第三方右键菜单里能处理的项目（截图模式也用）。</summary>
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
                    "隐藏前会备份，可在“右键菜单”页恢复。", "隐藏",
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
                OnStateChanged();
            }
            if (failed.Count > 0)
                NoticeText = "没有成功：" + string.Join("、", failed.Take(3)) + (failed.Count > 3 ? " 等" : "") + "。";
            await LoadAsync(MenuSection.Shell);
            await LoadAsync(MenuSection.ThirdParty);
            return (done, failed.Count);
        }

        // ---- 截图模式 ----

        /// <summary>截图模式：放入一个来源的示例数据（不再读本机），可选跳到某个位置。</summary>
        internal void ShowPreview(MenuSection section, List<object> entries, string status, bool loading = false, string place = null,
            IDictionary<string, string> typeNames = null)
        {
            _previewMode = true;
            _generation[section]++;
            if (typeNames != null)
            {
                foreach (var pair in typeNames)
                    _typeNames[pair.Key] = pair.Value;
            }
            var rows = new List<MenuItemViewModel>();
            foreach (var entry in entries ?? new List<object>())
            {
                var row = new MenuItemViewModel(this, section, entry);
                row.RefreshPresentation();
                rows.Add(row);
            }
            _rows[section] = rows;
            _loaded.Add(section);
            if (loading)
                _loading.Add(section);
            else
                _loading.Remove(section);
            _sectionStatus[section] = status;
            _actionText = null;
            if (place != null)
                ShowPlaceForPreview(place);
            else
                ShowRows(true);
        }

        /// <summary>截图模式：假装已经恢复了经典右键菜单（或没有）。</summary>
        internal void SetClassicMenuForPreview(bool on)
        {
            _classicMenuOn = on;
            OnPropertyChanged(nameof(PreviewNote));
            OnPropertyChanged(nameof(ShowClassicMenuLink));
        }

        /// <summary>截图模式：选中一个位置，可带搜索词。</summary>
        internal void ShowPlaceForPreview(string key, string search = null)
        {
            _place = Places.First(p => p.Key == key);
            _searchText = search;
            OnPropertyChanged(nameof(SelectedPlace));
            OnPropertyChanged(nameof(IsShellPlace));
            OnPropertyChanged(nameof(SearchText));
            ShowRows(true);
        }
    }
}
