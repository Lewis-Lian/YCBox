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
using YCBox.App.Infrastructure;
using YCBox.Core.Startup;

namespace YCBox.App.ViewModels
{
    /// <summary>左栏的一类启动项：名称、已启用 / 总数。</summary>
    public sealed class StartupGroupViewModel : ObservableObject
    {
        private int _count;
        private int _enabled;

        public StartupGroupViewModel(string name, StartupKind? kind, string explain)
        {
            Name = name;
            Kind = kind;
            Explain = explain;
        }

        public string Name { get; }

        /// <summary>null 表示“全部”。</summary>
        public StartupKind? Kind { get; }

        public string Explain { get; }

        public int Count
        {
            get => _count;
            set
            {
                if (SetProperty(ref _count, value))
                    OnPropertyChanged(nameof(CountText));
            }
        }

        public int EnabledCount
        {
            get => _enabled;
            set
            {
                if (SetProperty(ref _enabled, value))
                    OnPropertyChanged(nameof(CountText));
            }
        }

        /// <summary>“已启用 / 总数”，例如 6 / 9。</summary>
        public string CountText => EnabledCount + " / " + Count;
    }

    /// <summary>清单里的一个启动项。</summary>
    public sealed class StartupItemViewModel : ObservableObject
    {
        private readonly StartupViewModel _owner;

        public StartupItemViewModel(StartupViewModel owner, StartupItem item, ImageSource icon)
        {
            _owner = owner;
            Item = item;
            Icon = icon;
            ToggleCommand = new RelayCommand(_ => _owner.Toggle(this), _ => !_owner.IsLoading);
            DeleteCommand = new RelayCommand(_ => _owner.Delete(this), _ => CanDelete && !_owner.IsLoading);
            RevealCommand = new RelayCommand(_ => _owner.Reveal(this), _ => CanReveal);
            CopyCommand = new RelayCommand(_ => _owner.CopyCommandLine(this));
            ManageCommand = new RelayCommand(_ => _owner.OpenManager(this));
        }

        public StartupItem Item { get; }
        private ImageSource _icon;

        /// <summary>先显示通用图标，真正的图标在后台取到后替换。</summary>
        public ImageSource Icon
        {
            get => _icon;
            set => SetProperty(ref _icon, value);
        }

        public string Name => Item.DisplayName;

        /// <summary>发布者 · 位置。</summary>
        public string Detail => (Item.Publisher ?? "未知发布者") + " · " + Item.LocationText;

        public string Command => Item.Command;

        public string ToolTipText
        {
            get
            {
                var lines = new List<string> { Item.Command };
                if (!string.IsNullOrEmpty(Item.Description))
                    lines.Add(Item.Description);
                if (Item.FileMissing)
                    lines.Add("程序文件已经不存在，软件可能已经卸载。");
                return string.Join("\n", lines);
            }
        }

        public bool IsOn => Item.Enabled;
        public string StateText => IsOn ? "已启用" : "已禁用";
        public string ToggleName => ToggleVerb + " " + Name;
        public string ToggleVerb => IsOn ? "禁用" : "启用";

        public bool IsMissing => Item.FileMissing;
        public bool HasKeep => Item.KeepAdvice != null;
        public string KeepAdvice => Item.KeepAdvice;
        public bool IsUpdater => !HasKeep && !IsMissing && Item.IsUpdater;
        public bool CanDelete => Item.CanDelete;
        public bool CanReveal => !IsMissing && Item.FilePath != null;

        /// <summary>右键菜单里“打开任务计划程序 / 服务”的文字；注册表和启动文件夹没有。</summary>
        public string ManageText => Item.Kind == StartupKind.Task ? "打开任务计划程序" : Item.Kind == StartupKind.Service ? "打开“服务”" : null;
        public bool HasManage => ManageText != null;

        public string GroupName => StartupViewModel.KindName(Item.Kind);
        public int GroupRank => (int)Item.Kind;

        public ICommand ToggleCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand RevealCommand { get; }
        public ICommand CopyCommand { get; }
        public ICommand ManageCommand { get; }

        internal void RaiseStateChanged()
        {
            OnPropertyChanged(nameof(IsOn));
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(ToggleName));
            OnPropertyChanged(nameof(ToggleVerb));
        }
    }

    /// <summary>“启动项”页：注册表、启动文件夹、计划任务、服务里开机自动运行的程序。</summary>
    public sealed class StartupViewModel : ObservableObject
    {
        private bool _isLoading;
        private bool _hasLoaded;
        private int _iconGeneration;
        private string _noticeText;
        private string _statusText = "改动在下次开机时生效。禁用不会卸载软件，随时可以重新启用。";
        private string _bootText;
        private StartupGroupViewModel _selectedGroup;

        public StartupViewModel()
        {
            Groups.Add(new StartupGroupViewModel("全部", null, "开机时自动运行的程序。禁用后软件本身不受影响，需要时手动打开就行。"));
            Groups.Add(new StartupGroupViewModel(KindName(StartupKind.Run), StartupKind.Run,
                "登录 Windows 后自动打开的软件，大多在右下角托盘里。和任务管理器“启动”页是同一个开关。"));
            Groups.Add(new StartupGroupViewModel(KindName(StartupKind.Task), StartupKind.Task,
                "开机或登录时由任务计划程序运行，多是软件的自动更新。Windows 自己的任务没有列出。"));
            Groups.Add(new StartupGroupViewModel(KindName(StartupKind.Service), StartupKind.Service,
                "开机就在后台运行的软件服务，Windows 自带的服务没有列出。禁用是改为“手动”：开机不再自己运行，软件用到时仍能启动它。"));
            _selectedGroup = Groups[0];

            ItemsView = CollectionViewSource.GetDefaultView(Items);
            ItemsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(StartupItemViewModel.GroupName)));
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(StartupItemViewModel.GroupRank), ListSortDirection.Ascending));
            ItemsView.SortDescriptions.Add(new SortDescription(nameof(StartupItemViewModel.Name), ListSortDirection.Ascending));
            ItemsView.Filter = o => SelectedGroup?.Kind == null || ((StartupItemViewModel)o).Item.Kind == SelectedGroup.Kind;

            RefreshCommand = new AsyncCommand(RefreshAsync, () => !IsLoading);
        }

        /// <summary>注册表和启动文件夹合在一起叫“开机启动”，和任务管理器一致。</summary>
        internal static string KindName(StartupKind kind)
        {
            switch (kind)
            {
                case StartupKind.Task:
                    return "计划任务";
                case StartupKind.Service:
                    return "服务";
                default:
                    return "开机启动";
            }
        }

        public ObservableCollection<StartupItemViewModel> Items { get; } = new ObservableCollection<StartupItemViewModel>();
        public ICollectionView ItemsView { get; }
        public ObservableCollection<StartupGroupViewModel> Groups { get; } = new ObservableCollection<StartupGroupViewModel>();
        public AsyncCommand RefreshCommand { get; }

        public StartupGroupViewModel SelectedGroup
        {
            get => _selectedGroup;
            set
            {
                if (!SetProperty(ref _selectedGroup, value ?? Groups[0]))
                    return;
                ItemsView.Refresh();
                OnPropertyChanged(nameof(GroupTitle));
                OnPropertyChanged(nameof(GroupExplain));
                OnPropertyChanged(nameof(VisibleCount));
                OnPropertyChanged(nameof(ShowGroupEmpty));
            }
        }

        public string GroupTitle => SelectedGroup.Name;
        public string GroupExplain => SelectedGroup.Explain;
        public int VisibleCount => SelectedGroup.Kind == null ? Items.Count : Items.Count(i => i.Item.Kind == SelectedGroup.Kind);

        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                if (!SetProperty(ref _isLoading, value))
                    return;
                OnPropertyChanged(nameof(ShowList));
                OnPropertyChanged(nameof(EnabledText));
                OnPropertyChanged(nameof(RefreshText));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>第一次读完之前显示“正在读取”。</summary>
        public bool ShowLoading => IsLoading && !_hasLoaded;
        public bool ShowList => _hasLoaded;
        public bool ShowGroupEmpty => _hasLoaded && VisibleCount == 0;
        public string RefreshText => IsLoading ? "正在读取…" : "重新读取";

        public int EnabledCount => Items.Count(i => i.IsOn);
        public int DisabledCount => Items.Count - EnabledCount;

        /// <summary>账户头的比例条：已启用 / 已禁用。</summary>
        public double OnRatio => Items.Count == 0 ? 1 : EnabledCount / (double)Items.Count;
        public double OffRatio => Items.Count == 0 ? 0 : DisabledCount / (double)Items.Count;

        /// <summary>账户头上的大数字。</summary>
        public string EnabledText => _hasLoaded ? EnabledCount.ToString() : "—";

        public string TabText => "启动项";

        public string BootText
        {
            get => _bootText;
            private set
            {
                if (SetProperty(ref _bootText, value))
                    OnPropertyChanged(nameof(HasBootText));
            }
        }

        public bool HasBootText => !string.IsNullOrEmpty(BootText);

        private string _bootWhenText;

        /// <summary>开机用时的说明（鼠标停留时显示）。</summary>
        public string BootWhenText
        {
            get => _bootWhenText;
            private set => SetProperty(ref _bootWhenText, value);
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

        public bool HasNotice => !string.IsNullOrEmpty(NoticeText);

        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        /// <summary>切到这一页时，第一次自动读取。</summary>
        public void OnShown()
        {
            if (!_hasLoaded && !IsLoading)
            {
                var _ = RefreshAsync();
            }
        }

        private async Task RefreshAsync()
        {
            IsLoading = true;
            OnPropertyChanged(nameof(ShowLoading));
            NoticeText = null;
            try
            {
                var bootTask = Task.Run(() => BootTime.ReadLatest());
                var loaded = await Task.Run(() => StartupManager.Scan());
                var generic = ShellIcons.ForProgram(null);
                var generation = ++_iconGeneration;
                Fill(loaded.Select(item => new StartupItemViewModel(this, item, generic)));
                IconLoader.LoadInBackground(Items.ToList(), i => i.Item.FilePath, (i, icon) => i.Icon = icon, () => generation == _iconGeneration);
                SetBoot(await bootTask);
                StatusText = DisabledCount > 0
                    ? "已禁用 " + DisabledCount + " 项。改动在下次开机时生效，随时可以重新启用。"
                    : "改动在下次开机时生效。禁用不会卸载软件，随时可以重新启用。";
            }
            catch (Exception ex)
            {
                NoticeText = "没有读完启动项：" + ex.Message + "。请点“重新读取”再试。";
            }
            finally
            {
                IsLoading = false;
                OnPropertyChanged(nameof(ShowLoading));
            }
        }

        private void Fill(IEnumerable<StartupItemViewModel> items)
        {
            Items.Clear();
            foreach (var item in items)
                Items.Add(item);
            _hasLoaded = true;
            Recount();
            OnPropertyChanged(nameof(ShowList));
            OnPropertyChanged(nameof(ShowLoading));
        }

        private void SetBoot(BootTime boot)
        {
            BootWhenText = boot == null ? null : "Windows 记录的最近一次开机：" + boot.When.ToString("yyyy.MM.dd HH:mm") + "。从开机到桌面可以正常使用。";
            BootText = boot == null ? null : Math.Round(boot.Duration.TotalSeconds).ToString("0");
        }

        private void Recount()
        {
            foreach (var group in Groups)
            {
                var items = group.Kind == null ? Items.ToList() : Items.Where(i => i.Item.Kind == group.Kind).ToList();
                group.Count = items.Count;
                group.EnabledCount = items.Count(i => i.IsOn);
            }
            OnPropertyChanged(nameof(EnabledCount));
            OnPropertyChanged(nameof(DisabledCount));
            OnPropertyChanged(nameof(EnabledText));
            OnPropertyChanged(nameof(OnRatio));
            OnPropertyChanged(nameof(OffRatio));
            OnPropertyChanged(nameof(VisibleCount));
            OnPropertyChanged(nameof(ShowGroupEmpty));
        }

        internal void Toggle(StartupItemViewModel vm)
        {
            var enable = !vm.IsOn;
            if (!enable && !Confirm(vm))
                return;
            NoticeText = null;
            try
            {
                try
                {
                    StartupManager.SetEnabled(vm.Item, enable);
                }
                catch (StartupAccountException ex)
                {
                    var ask = ex.Message + "\n\n" +
                              "原账户已经不在，这个任务现在其实运行不了。可以把它的运行账户改成你当前的账户，再" + (enable ? "启用" : "禁用") + "它。\n" +
                              (enable ? "启用后它会以你的账户运行。" : "禁用后它不会运行；以后重新启用，会以你的账户运行。") + "\n\n要这样做吗？";
                    if (MessageBox.Show(ask, (enable ? "启用" : "禁用") + "计划任务", MessageBoxButton.YesNo, MessageBoxImage.Question,
                            MessageBoxResult.No) != MessageBoxResult.Yes)
                    {
                        StatusText = "“" + vm.Name + "”没有改动。";
                        return;
                    }
                    StartupManager.SetEnabled(vm.Item, enable, fixTaskAccount: true);
                }
                StatusText = (enable ? "已启用“" : "已禁用“") + vm.Name + "”，下次开机生效。";
            }
            catch (StartupException ex)
            {
                NoticeText = ex.Message;
            }
            vm.RaiseStateChanged();
            Recount();
        }

        /// <summary>建议保留的项目和服务在禁用前多问一句。</summary>
        private static bool Confirm(StartupItemViewModel vm)
        {
            string message = null;
            if (vm.HasKeep)
                message = "“" + vm.Name + "”是" + vm.KeepAdvice.TrimEnd('。') + "。\n\n仍要禁用吗？";
            else if (vm.Item.Kind == StartupKind.Service)
                message = "“" + vm.Name + "”会改为手动启动：开机时不再自动运行，用到它的软件仍然可以启动它。\n\n个别软件（如虚拟机、显卡面板）可能需要手动打开一次才能正常工作。确定吗？";
            if (message == null)
                return true;
            return MessageBox.Show(message, "禁用启动项", MessageBoxButton.YesNo, vm.HasKeep ? MessageBoxImage.Warning : MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        internal void Delete(StartupItemViewModel vm)
        {
            var message = "删除失效的启动项“" + vm.Name + "”？\n\n它要运行的程序已经不存在了：\n" + vm.Item.FilePath + "\n\n这条记录留着没有用，删除后不能恢复。";
            if (MessageBox.Show(message, "删除启动项", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            NoticeText = null;
            try
            {
                StartupManager.Delete(vm.Item);
                Items.Remove(vm);
                Recount();
                StatusText = "已删除失效的启动项“" + vm.Name + "”。";
            }
            catch (StartupException ex)
            {
                NoticeText = ex.Message;
            }
        }

        internal void Reveal(StartupItemViewModel vm)
        {
            try
            {
                Process.Start("explorer.exe", "/select,\"" + vm.Item.FilePath + "\"");
            }
            catch (Exception ex)
            {
                NoticeText = "打不开文件位置：" + ex.Message;
            }
        }

        internal void CopyCommandLine(StartupItemViewModel vm)
        {
            try
            {
                Clipboard.SetText(vm.Command ?? "");
                StatusText = "已复制“" + vm.Name + "”的命令行。";
            }
            catch (Exception)
            {
                NoticeText = "剪贴板被其他程序占用，请稍后再试。";
            }
        }

        internal void OpenManager(StartupItemViewModel vm)
        {
            try
            {
                Process.Start(new ProcessStartInfo("mmc.exe", vm.Item.Kind == StartupKind.Task ? "taskschd.msc" : "services.msc") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                NoticeText = "打不开：" + ex.Message;
            }
        }

        /// <summary>仅供 --capture 截图模式使用：直接摆出示例数据。</summary>
        internal void ShowPreview(IEnumerable<StartupItem> items, string bootText, string notice, bool loading)
        {
            Fill(items.Select(i => new StartupItemViewModel(this, i, ShellIcons.ForProgram(i.FilePath))));
            if (loading)
            {
                _hasLoaded = false;
                OnPropertyChanged(nameof(ShowList));
                OnPropertyChanged(nameof(EnabledText));
            }
            IsLoading = loading;
            OnPropertyChanged(nameof(ShowLoading));
            BootText = bootText;
            BootWhenText = bootText == null ? null : "Windows 记录的最近一次开机：2026.12.15 08:41。从开机到桌面可以正常使用。";
            NoticeText = notice;
            StatusText = "已禁用 " + DisabledCount + " 项。改动在下次开机时生效，随时可以重新启用。";
        }
    }
}
