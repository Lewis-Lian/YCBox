using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using FluentCleaner.Models;
using YCBox.App.Infrastructure;
using YCBox.Core;

namespace YCBox.App.ViewModels
{
    /// <summary>设置页“数据与备份”的一行。</summary>
    public sealed class DataFolderViewModel : ObservableObject
    {
        private readonly SettingsViewModel _owner;
        private string _sizeText = "正在统计…";
        private long _bytes;

        internal DataFolderViewModel(SettingsViewModel owner, DataFolder folder)
        {
            _owner = owner;
            Folder = folder;
            OpenCommand = new RelayCommand(_ => SettingsViewModel.OpenFolder(folder.OpenPath));
            ClearCommand = new AsyncCommand(() => owner.ClearAsync(this), () => folder.CanClear && _bytes > 0 && !owner.IsBusy);
        }

        internal DataFolder Folder { get; }
        public string Title => Folder.Title;
        public string Description => Folder.Description;
        public bool CanClear => Folder.CanClear;
        public bool IsRogueBackups => Folder.Key == "rogue-backups";
        public ICommand OpenCommand { get; }
        public ICommand ClearCommand { get; }

        public string SizeText
        {
            get => _sizeText;
            private set => SetProperty(ref _sizeText, value);
        }

        internal void SetSize(long bytes)
        {
            _bytes = bytes;
            SizeText = bytes == 0 ? "没有数据" : ScanResult.FormatBytes(bytes);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// 设置页：常规（启动页面、窗口）、更新、规则与名单、数据与备份、关于。
    /// 只放 YCBox 自己有的东西；改了马上保存。
    /// </summary>
    public sealed class SettingsViewModel : ObservableObject
    {
        public const string Repository = "https://github.com/Lewis-Lian/YCBox";

        private readonly MainViewModel _main;
        private bool _rulesBusy;
        private string _winappStatus;
        private string _certStatus;
        private string _rogueStatus;
        private string _dataStatus;
        private bool _dataBusy;

        public SettingsViewModel(MainViewModel main)
        {
            _main = main;
            foreach (var folder in DataFolders.All())
                Folders.Add(new DataFolderViewModel(this, folder));

            UpdateWinappCommand = new AsyncCommand(UpdateWinappAsync, () => !_rulesBusy && !_main.IsBusy);
            UpdateCertCommand = new AsyncCommand(UpdateCertAsync, () => !_rulesBusy && !_main.CertBlock.IsBusy);
            UpdateRogueCommand = new AsyncCommand(UpdateRogueAsync, () => !_rulesBusy && _main.Rogue.Rules.UpdateCommand.CanExecute(null));
            UpdateAllCommand = new AsyncCommand(() => UpdateAllAsync(false), () => !_rulesBusy && !_main.IsBusy && !_main.CertBlock.IsBusy);
            OpenDataRootCommand = new RelayCommand(_ => OpenFolder(DataFolders.Root));
            RefreshDataCommand = new AsyncCommand(RefreshSizesAsync, () => !IsBusy);
            OpenRecoveryCommand = new AsyncCommand(async () => { _main.IsRogueTab = true; await _main.Rogue.OpenRecoveryAsync(); });
            OpenUrlCommand = new RelayCommand(url => OpenUrl(url as string));
            OpenNoticesCommand = new RelayCommand(_ => OpenNotices());
            _main.Rogue.Rules.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RogueRulesViewModel.SourceText))
                    OnPropertyChanged(nameof(RogueRulesText));
            };
        }

        private static AppSettings S => Settings.Current;

        // ---- 常规 ----

        /// <summary>下拉框按左侧导航的顺序排：首页在最前面（它在设置里存的编号是 7），深度清理（12）、系统优化（10）在垃圾清理后面，打印修复（9）、常用工具（8）、办公应用（11）在最后，见 AppSettings.StartPage。</summary>
        public IReadOnlyList<string> Pages { get; } = new[] { "首页", "垃圾清理", "深度清理", "系统优化", "空间分析", "启动项", "软件卸载", "软件拦截", "流氓软件", "右键菜单", "打印修复", "常用工具", "办公应用" };

        /// <summary>下拉框第 i 项在设置里存的编号。</summary>
        private static readonly int[] PageValues =
        {
            AppSettings.HomePage, 0, AppSettings.DeepCleanPage, AppSettings.OptimizePage, 1, 2, 3, 4, 5, 6, AppSettings.PrinterPage, AppSettings.ToolsPage, AppSettings.AppsPage,
        };

        /// <summary>下拉框里的序号。</summary>
        public int StartPage
        {
            get => Math.Max(0, Array.IndexOf(PageValues, S.StartPage));
            set
            {
                if (value < 0 || value >= Pages.Count)
                    return;
                var page = PageValues[value];
                if (page == S.StartPage)
                    return;
                S.StartPage = page;
                Settings.Save();
                OnPropertyChanged();
            }
        }

        public bool RememberWindow
        {
            get => S.RememberWindow;
            set
            {
                if (value == S.RememberWindow)
                    return;
                S.RememberWindow = value;
                if (!value)
                    S.WindowLeft = S.WindowTop = S.WindowWidth = S.WindowHeight = null;
                Settings.Save();
                OnPropertyChanged();
            }
        }

        // ---- 更新 ----

        public UpdateViewModel Update => _main.Update;

        public bool AutoCheckUpdate
        {
            get => S.AutoCheckUpdate;
            set
            {
                if (value == S.AutoCheckUpdate)
                    return;
                S.AutoCheckUpdate = value;
                Settings.Save();
                OnPropertyChanged();
            }
        }

        // ---- 规则与名单 ----

        public ICommand UpdateWinappCommand { get; }
        public ICommand UpdateCertCommand { get; }
        public ICommand UpdateRogueCommand { get; }
        public ICommand UpdateAllCommand { get; }

        public string WinappText => _main.RuleInfoText;
        public string CertText => _main.CertBlock.ListSourceText;
        public string RogueRulesText => _main.Rogue.Rules.SourceText;

        public string WinappStatus { get => _winappStatus; private set => SetProperty(ref _winappStatus, value); }
        public string CertStatus { get => _certStatus; private set => SetProperty(ref _certStatus, value); }
        public string RogueStatus { get => _rogueStatus; private set => SetProperty(ref _rogueStatus, value); }

        public bool AutoUpdateRules
        {
            get => S.AutoUpdateRules;
            set
            {
                if (value == S.AutoUpdateRules)
                    return;
                S.AutoUpdateRules = value;
                Settings.Save();
                OnPropertyChanged();
                OnPropertyChanged(nameof(AutoRulesText));
            }
        }

        public string AutoRulesText =>
            "每 7 天自动更新一次。" +
            (S.LastRulesUpdate.HasValue ? "上次自动更新：" + S.LastRulesUpdate.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm") + "。" : "");

        private void SetRulesBusy(bool busy)
        {
            _rulesBusy = busy;
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task<bool> UpdateWinappAsync()
        {
            SetRulesBusy(true);
            WinappStatus = "正在更新…";
            try
            {
                var ok = await _main.UpdateRulesAsync();
                WinappStatus = _main.NoticeText ?? _main.StatusText;
                return ok;
            }
            finally
            {
                OnPropertyChanged(nameof(WinappText));
                SetRulesBusy(false);
            }
        }

        private async Task<bool> UpdateCertAsync()
        {
            SetRulesBusy(true);
            CertStatus = "正在更新…";
            try
            {
                var ok = await _main.CertBlock.UpdateListAsync();
                CertStatus = _main.CertBlock.NoticeText ?? _main.CertBlock.StatusText;
                return ok;
            }
            finally
            {
                OnPropertyChanged(nameof(CertText));
                SetRulesBusy(false);
            }
        }

        private async Task<bool> UpdateRogueAsync()
        {
            SetRulesBusy(true);
            RogueStatus = "正在更新…";
            try
            {
                var ok = await _main.Rogue.Rules.UpdateAsync();
                RogueStatus = _main.Rogue.Rules.ResultText;
                return ok;
            }
            finally
            {
                OnPropertyChanged(nameof(RogueRulesText));
                SetRulesBusy(false);
            }
        }

        /// <summary>依次更新三套规则；auto 是启动时的自动更新（哪个页面在忙就跳过哪个）。返回是否全部更新成功。</summary>
        internal async Task<bool> UpdateAllAsync(bool auto)
        {
            var ok = true;
            ok &= (!auto || !_main.IsBusy) && await UpdateWinappAsync();
            ok &= (!auto || !_main.CertBlock.IsBusy) && await UpdateCertAsync();
            ok &= (!auto || _main.Rogue.Rules.UpdateCommand.CanExecute(null)) && await UpdateRogueAsync();
            return ok;
        }

        /// <summary>打开 YCBox 后调用：开了“自动更新规则”且到期了，就等一会儿在后台更新。</summary>
        public async void StartAutoRulesUpdate()
        {
            if (!S.RulesUpdateDue(DateTimeOffset.Now))
                return;
            await Task.Delay(TimeSpan.FromSeconds(30));
            if (_rulesBusy || !S.RulesUpdateDue(DateTimeOffset.Now))
                return;
            // 先记下尝试过：没成功的隔天再试，不会每次打开都重试
            S.LastRulesAttempt = DateTimeOffset.Now;
            Settings.Save();
            try
            {
                if (!await UpdateAllAsync(true))
                    return;
                S.LastRulesUpdate = DateTimeOffset.Now;
                Settings.Save();
                OnPropertyChanged(nameof(AutoRulesText));
            }
            catch (Exception)
            {
                // 失败的原因已经显示在各自的页面里
            }
        }

        // ---- 数据与备份 ----

        public ObservableCollection<DataFolderViewModel> Folders { get; } = new ObservableCollection<DataFolderViewModel>();
        public string DataRoot => DataFolders.Root;

        public string DataHint => AppPaths.IsPortable
            ? "数据在程序文件夹的 Data 中，工具在 Tools 中，可整体复制到别处使用。"
            : "程序文件夹不可写，数据暂存于此。";
        public ICommand OpenDataRootCommand { get; }
        public ICommand RefreshDataCommand { get; }
        public ICommand OpenRecoveryCommand { get; }

        public bool IsBusy => _dataBusy;

        public string DataStatus { get => _dataStatus; private set => SetProperty(ref _dataStatus, value); }

        /// <summary>切到设置页时：统计各项大小、刷新规则日期。</summary>
        internal void OnShown()
        {
            OnPropertyChanged(nameof(WinappText));
            OnPropertyChanged(nameof(CertText));
            OnPropertyChanged(nameof(RogueRulesText));
            OnPropertyChanged(nameof(AutoRulesText));
            _ = RefreshSizesAsync();
        }

        private async Task RefreshSizesAsync()
        {
            var rows = Folders.ToList();
            var sizes = await Task.Run(() => rows.Select(r => DataFolders.Size(r.Folder)).ToList());
            for (var i = 0; i < rows.Count; i++)
                rows[i].SetSize(sizes[i]);
            DataStatus = "共占用 " + ScanResult.FormatBytes(sizes.Sum()) + "。";
        }

        internal async Task ClearAsync(DataFolderViewModel row)
        {
            var text = "清除“" + row.Title + "”（" + row.SizeText + "）？" + (row.Folder.ClearWarning != null ? "\n\n" + row.Folder.ClearWarning : "");
            if (!await Dialog.ConfirmAsync("清除数据", text, "清除", kind: DialogKind.Warning, danger: true))
                return;
            _dataBusy = true;
            CommandManager.InvalidateRequerySuggested();
            try
            {
                var failed = await Task.Run(() => DataFolders.Clear(row.Folder));
                await RefreshSizesAsync();
                DataStatus = failed == 0 ? "已清除：" + row.Title + "。" : "“" + row.Title + "”有 " + failed + " 处正在使用，未删除。";
            }
            finally
            {
                _dataBusy = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        internal static void OpenFolder(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                    return;
                if (!Directory.Exists(path) && !File.Exists(path))
                    path = Directory.Exists(Path.GetDirectoryName(path)) ? Path.GetDirectoryName(path) : DataFolders.Root;
                Directory.CreateDirectory(DataFolders.Root);
                if (File.Exists(path))
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
                else
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception)
            {
            }
        }

        // ---- 关于 ----

        public ICommand OpenUrlCommand { get; }
        public ICommand OpenNoticesCommand { get; }

        private static void OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.Ordinal))
                return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception)
            {
            }
        }

        private static void OpenNotices()
        {
            var file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "THIRD-PARTY-NOTICES.md");
            if (File.Exists(file))
                OpenFolder(file);
            else
                OpenUrl(Repository + "/blob/main/THIRD-PARTY-NOTICES.md");
        }
    }
}
