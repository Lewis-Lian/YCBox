using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Printing;
using YCBox.Core.Tools;

namespace YCBox.App.ViewModels
{
    /// <summary>常用工具里的一个第三方工具。</summary>
    public sealed class ToolItemViewModel : ObservableObject
    {
        private readonly ToolsViewModel _owner;
        private bool _busy;
        private string _progressText;
        private string _statusText;
        private bool? _previewDownloaded;
        private string _previewVersion;

        internal ToolItemViewModel(ToolsViewModel owner, ToolDefinition tool)
        {
            _owner = owner;
            Tool = tool;
            PrimaryCommand = new AsyncCommand(PrimaryAsync, () => !_busy && Tool.IsSupported);
            CheckUpdateCommand = new AsyncCommand(CheckUpdateAsync, () => !_busy && IsDownloaded);
            OpenFolderCommand = new RelayCommand(_ => OpenFolder(), _ => !_busy && IsDownloaded);
            DeleteCommand = new RelayCommand(_ => Delete(), _ => !_busy && IsDownloaded);
            HomepageCommand = new RelayCommand(_ => Open(Tool.Homepage));
        }

        internal ToolDefinition Tool { get; }

        public string Name => Tool.Name;
        public string Summary => Tool.Summary;
        public string License => Tool.License;
        public string Homepage => Tool.Homepage;
        public string Initial => Tool.Name.Substring(0, 1);

        public bool IsDownloaded => _previewDownloaded ?? Tool.IsDownloaded;

        private string Version => _previewDownloaded.HasValue ? _previewVersion : Tool.DownloadedVersion;

        /// <summary>“voidtools · 已下载 1.4.1.1032”这一行。</summary>
        public string MetaText
        {
            get
            {
                var state = !Tool.IsSupported ? Tool.UnsupportedReason
                    : IsDownloaded ? "已下载" + (string.IsNullOrEmpty(Version) ? "" : " " + Version)
                    : "未下载 · " + Tool.SizeText;
                return Tool.Publisher + " · " + state;
            }
        }

        public string SignatureText => Tool.Signer == null
            ? "开发者没有给程序签名，YCBox 只认官网地址"
            : "下载后检查数字签名：" + Tool.Signer;

        public string PrimaryText => _busy ? (ProgressText ?? "请稍候…") : IsDownloaded ? "打开" : "下载";

        public bool IsBusy => _busy;

        public string ProgressText
        {
            get => _progressText;
            private set
            {
                if (SetProperty(ref _progressText, value))
                    OnPropertyChanged(nameof(PrimaryText));
            }
        }

        /// <summary>这一项最近一次操作的结果。</summary>
        public string StatusText
        {
            get => _statusText;
            private set
            {
                if (SetProperty(ref _statusText, value))
                    OnPropertyChanged(nameof(HasStatus));
            }
        }

        public bool HasStatus => !string.IsNullOrEmpty(StatusText);

        public ICommand PrimaryCommand { get; }
        public ICommand CheckUpdateCommand { get; }
        public ICommand OpenFolderCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand HomepageCommand { get; }

        internal void Refresh()
        {
            OnPropertyChanged(nameof(IsDownloaded));
            OnPropertyChanged(nameof(MetaText));
            OnPropertyChanged(nameof(PrimaryText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            if (!busy)
                ProgressText = null;
            OnPropertyChanged(nameof(IsBusy));
            Refresh();
        }

        private async Task PrimaryAsync()
        {
            if (IsDownloaded)
            {
                Launch();
                return;
            }
            var ask = Tool.Name + " 是 " + Tool.Publisher + " 的" + Tool.License + "（第三方软件，不是 YCBox 的一部分，YCBox 不附带它）。\n\n" +
                      "要从它的" + (Tool.Homepage.Contains("github") ? "官方 GitHub" : "官网") + "下载最新版吗（" + Tool.SizeText + "）？\n" +
                      "下载后保存在 " + Tool.ToolDir + "，以后直接打开。";
            if (MessageBox.Show(ask, "下载 " + Tool.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            if (await DownloadAsync())
                Launch();
        }

        private async Task<bool> DownloadAsync()
        {
            SetBusy(true);
            ProgressText = "正在下载…";
            try
            {
                var version = await Tool.DownloadAsync(new Progress<int>(p => ProgressText = p >= 99 ? "正在检查…" : "正在下载 " + p + "%"));
                StatusText = "已下载 " + Tool.Name + " " + version + "。";
                return true;
            }
            catch (Exception ex)
            {
                StatusText = "没能下载：" + ToolsViewModel.Describe(ex) + " 可以稍后再试，或者到官网自己下载。";
                return false;
            }
            finally
            {
                SetBusy(false);
                _owner.ToolsChanged();
            }
        }

        private async Task CheckUpdateAsync()
        {
            SetBusy(true);
            ProgressText = "正在检查…";
            ToolRelease latest;
            try
            {
                latest = await Tool.LatestAsync();
            }
            catch (Exception ex)
            {
                StatusText = "没能检查更新：" + ToolsViewModel.Describe(ex);
                SetBusy(false);
                return;
            }
            SetBusy(false);

            var current = Version;
            if (!ToolCatalog.IsNewer(latest.Version, current))
            {
                StatusText = "已经是最新版（" + (current ?? latest.Version) + "）。";
                return;
            }
            var ask = Tool.Name + " 有新版本 " + latest.Version + (current == null ? "" : "（已下载的是 " + current + "）") + "，要更新吗？\n\n" +
                      "更新前先关掉正在运行的 " + Tool.Name + "；它自己的设置会保留。";
            if (MessageBox.Show(ask, "更新 " + Tool.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
                await DownloadAsync();
        }

        private void Launch()
        {
            try
            {
                Tool.Start();
                StatusText = null;
            }
            catch (Exception ex)
            {
                StatusText = "打不开 " + Tool.Name + "：" + ex.Message;
            }
        }

        private void OpenFolder()
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Tool.ToolDir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                StatusText = "打不开文件夹：" + ex.Message;
            }
        }

        private void Delete()
        {
            var ask = "删除已下载的 " + Tool.Name + "（连同它自己的设置）吗？\n\n" + Tool.ToolDir + "\n\n需要时可以再下载。";
            if (MessageBox.Show(ask, "删除 " + Tool.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            try
            {
                Tool.Delete();
                StatusText = "已删除。";
            }
            catch (Exception ex)
            {
                StatusText = "没删干净：" + ex.Message + " 可能 " + Tool.Name + " 正在运行，关掉它再试。";
            }
            _owner.ToolsChanged();
        }

        internal static void Open(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception)
            {
            }
        }

        /// <summary>截图用：假装已下载 / 正在下载。</summary>
        internal void ShowPreview(bool downloaded, string version, string progress = null, string status = null)
        {
            _previewDownloaded = downloaded;
            _previewVersion = version;
            _busy = progress != null;
            _progressText = progress;
            StatusText = status;
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(ProgressText));
            Refresh();
        }
    }

    /// <summary>共享打印修复里的一项。</summary>
    public sealed class PrinterFixItemViewModel : ObservableObject
    {
        private bool _isChecked;
        private bool? _previewApplied;

        internal PrinterFixItemViewModel(PrinterFix fix, Action changed)
        {
            Fix = fix;
            _isChecked = fix.Id == PrinterFixes.SpoolerId;
            Changed = changed;
        }

        internal PrinterFix Fix { get; }
        private Action Changed { get; }

        public string Title => Fix.Title;
        public string Description => Fix.Description;
        public string Where => Fix.Where;
        public string Risk => Fix.Risk;
        public bool HasRisk => Fix.Risk != null;
        public bool IsApplicable => Fix.IsApplicable;

        public bool IsChecked
        {
            get => _isChecked && IsApplicable;
            set
            {
                if (SetProperty(ref _isChecked, value))
                    Changed();
            }
        }

        private bool IsApplied => _previewApplied ?? Fix.IsApplied;

        /// <summary>右边的小标签：本机不需要 / 已改过。</summary>
        public string Tag => !IsApplicable ? "本机不需要" : IsApplied ? "本机已改过" : null;
        public bool HasTag => Tag != null;
        public string TagToolTip => Fix.NotApplicable;

        internal void Refresh()
        {
            OnPropertyChanged(nameof(Tag));
            OnPropertyChanged(nameof(HasTag));
            OnPropertyChanged(nameof(IsChecked));
        }

        internal void ShowPreview(bool applied, bool isChecked)
        {
            _previewApplied = applied;
            _isChecked = isChecked;
            Refresh();
        }
    }

    /// <summary>常用工具页：按需下载第三方工具 + 共享打印修复。</summary>
    public sealed class ToolsViewModel : ObservableObject
    {
        private bool _printerBusy;
        private string _printerResult;
        private bool _printerResultGood;
        private bool _loaded;
        private bool? _previewBackup;

        public ToolsViewModel()
        {
            foreach (var tool in ToolCatalog.All)
                Tools.Add(new ToolItemViewModel(this, tool));
            ApplyPrinterCommand = new AsyncCommand(ApplyPrinterAsync, () => !_printerBusy && SelectedFixCount > 0);
            RestorePrinterCommand = new AsyncCommand(RestorePrinterAsync, () => !_printerBusy && HasBackup);
        }

        public ObservableCollection<ToolItemViewModel> Tools { get; } = new ObservableCollection<ToolItemViewModel>();
        public ObservableCollection<PrinterFixItemViewModel> PrinterFixes { get; } = new ObservableCollection<PrinterFixItemViewModel>();

        public ICommand ApplyPrinterCommand { get; }
        public ICommand RestorePrinterCommand { get; }

        /// <summary>HiBit Uninstaller 在软件卸载页也能下载，两边要一起刷新。</summary>
        public event EventHandler Changed;

        internal void ToolsChanged() => Changed?.Invoke(this, EventArgs.Empty);

        internal void OnShown()
        {
            foreach (var tool in Tools)
                tool.Refresh();
            if (!_loaded)
            {
                _loaded = true;
                LoadPrinterFixes();
            }
            else
            {
                foreach (var fix in PrinterFixes)
                    fix.Refresh();
            }
        }

        private void LoadPrinterFixes()
        {
            PrinterFixes.Clear();
            foreach (var fix in Core.Printing.PrinterFixes.All())
                PrinterFixes.Add(new PrinterFixItemViewModel(fix, RaisePrinter));
            RaisePrinter();
        }

        private void RaisePrinter()
        {
            OnPropertyChanged(nameof(SelectedFixCount));
            OnPropertyChanged(nameof(ApplyText));
            OnPropertyChanged(nameof(HasBackup));
            CommandManager.InvalidateRequerySuggested();
        }

        public int SelectedFixCount => PrinterFixes.Count(f => f.IsChecked);

        public string ApplyText => _printerBusy ? "正在修复…" : SelectedFixCount > 0 ? "修复选中的 " + SelectedFixCount + " 项" : "修复";

        public bool HasBackup => _previewBackup ?? Core.Printing.PrinterFixes.HasBackup;

        public bool PrinterBusy
        {
            get => _printerBusy;
            private set
            {
                if (SetProperty(ref _printerBusy, value))
                    RaisePrinter();
            }
        }

        public string PrinterResult
        {
            get => _printerResult;
            private set
            {
                if (SetProperty(ref _printerResult, value))
                    OnPropertyChanged(nameof(HasPrinterResult));
            }
        }

        public bool HasPrinterResult => !string.IsNullOrEmpty(PrinterResult);

        public bool PrinterResultGood
        {
            get => _printerResultGood;
            private set => SetProperty(ref _printerResultGood, value);
        }

        private async Task ApplyPrinterAsync()
        {
            var chosen = PrinterFixes.Where(f => f.IsChecked).ToList();
            var risky = chosen.Where(f => f.HasRisk).ToList();
            var ask = "要做这几项吗？\n\n" + string.Join("\n", chosen.Select(f => "· " + f.Title));
            if (risky.Count > 0)
                ask += "\n\n注意：\n" + string.Join("\n", risky.Select(f => "· " + f.Risk));
            ask += "\n\n" + (risky.Count > 0 ? "改之前会记下原来的设置，之后可以点“还原”改回去。" : "") + "打印服务会重启一下，正在打印的任务会中断。";
            if (MessageBox.Show(ask, "共享打印修复", MessageBoxButton.YesNo, risky.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            PrinterBusy = true;
            PrinterResult = null;
            try
            {
                var results = await Task.Run(() => Core.Printing.PrinterFixes.Apply(chosen.Select(f => f.Fix)));
                var failed = results.Where(r => r.Value != null).ToList();
                PrinterResultGood = failed.Count == 0;
                PrinterResult = failed.Count == 0
                    ? "已完成 " + results.Count + " 项。再试一次连接或打印；还不行的话重启一下电脑，并确认两台电脑都做了各自那一侧的修复。"
                    : "有 " + failed.Count + " 项没做成：\n" + string.Join("\n", failed.Select(r => "· " + r.Key.Title + "：" + r.Value));
            }
            catch (Exception ex)
            {
                PrinterResultGood = false;
                PrinterResult = "修复时出错：" + ex.Message;
            }
            finally
            {
                PrinterBusy = false;
                foreach (var fix in PrinterFixes)
                {
                    fix.IsChecked = false;
                    fix.Refresh();
                }
                RaisePrinter();
            }
        }

        private async Task RestorePrinterAsync()
        {
            if (MessageBox.Show("把 YCBox 改过的共享打印设置全部改回原来的值吗？打印服务会重启一下。", "还原共享打印设置",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            PrinterBusy = true;
            try
            {
                var error = await Task.Run(() => Core.Printing.PrinterFixes.Restore());
                PrinterResultGood = error == null;
                PrinterResult = error == null ? "已还原成原来的设置。" : "有的没能还原：\n" + error;
            }
            finally
            {
                PrinterBusy = false;
                foreach (var fix in PrinterFixes)
                    fix.Refresh();
                RaisePrinter();
            }
        }

        internal static string Describe(Exception ex)
        {
            while (ex is AggregateException && ex.InnerException != null)
                ex = ex.InnerException;
            if (ex is TaskCanceledException)
                return "连接超时。";
            if (ex is System.Net.Http.HttpRequestException && ex.InnerException != null)
                return "连不上下载网站（" + ex.InnerException.Message + "）。";
            var message = ex.Message;
            return message.EndsWith("。", StringComparison.Ordinal) ? message : message + "。";
        }

        /// <summary>截图用。</summary>
        internal void ShowPreview()
        {
            _loaded = true;
            if (PrinterFixes.Count == 0)
                LoadPrinterFixes();
            Tools[0].ShowPreview(true, "1.4.1.1032");
            Tools[1].ShowPreview(false, null, "正在下载 46%");
            Tools[2].ShowPreview(false, null);
            Tools[3].ShowPreview(true, "4.0.10", status: "已经是最新版（4.0.10）。");
            for (var i = 0; i < PrinterFixes.Count; i++)
                PrinterFixes[i].ShowPreview(applied: i == 2, isChecked: i == 0 || i == 1);
            _previewBackup = true;
            PrinterResult = null;
            RaisePrinter();
        }
    }
}
