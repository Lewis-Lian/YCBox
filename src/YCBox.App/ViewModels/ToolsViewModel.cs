using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Tools;

namespace YCBox.App.ViewModels
{
    /// <summary>常用工具里的一个第三方工具。</summary>
    public sealed class ToolItemViewModel : ObservableObject
    {
        private bool _busy;
        private string _progressText;
        private string _statusText;
        private bool? _previewDownloaded;
        private string _previewVersion;

        internal ToolItemViewModel(ToolDefinition tool)
        {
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
            Refresh();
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

    /// <summary>常用工具页：按需下载第三方工具。</summary>
    public sealed class ToolsViewModel : ObservableObject
    {
        public ToolsViewModel()
        {
            ToolCatalog.MigrateOldDownloads();
            ToolCatalog.PreferMirror = Settings.Current.ToolsPreferMirror;
            foreach (var tool in ToolCatalog.All)
                Tools.Add(new ToolItemViewModel(tool));
            OpenRootCommand = new RelayCommand(_ => OpenRoot());
        }

        public ObservableCollection<ToolItemViewModel> Tools { get; } = new ObservableCollection<ToolItemViewModel>();

        /// <summary>程序文件夹里的 Tools，页面上给用户看。</summary>
        public string FolderText => "下载的工具放在 " + ToolCatalog.Root;

        public ICommand OpenRootCommand { get; }

        /// <summary>GitHub 上的工具先从国内镜像下载。</summary>
        public bool PreferMirror
        {
            get => ToolCatalog.PreferMirror;
            set
            {
                if (ToolCatalog.PreferMirror == value)
                    return;
                ToolCatalog.PreferMirror = value;
                Settings.Current.ToolsPreferMirror = value;
                Settings.Save();
                OnPropertyChanged();
            }
        }

        private static void OpenRoot()
        {
            try
            {
                System.IO.Directory.CreateDirectory(ToolCatalog.Root);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + ToolCatalog.Root + "\"") { UseShellExecute = true });
            }
            catch (Exception)
            {
            }
        }

        internal void OnShown()
        {
            foreach (var tool in Tools)
                tool.Refresh();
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
            Tools[0].ShowPreview(true, "1.4.1.1032");
            Tools[1].ShowPreview(false, null, "正在下载 46%");
            Tools[2].ShowPreview(false, null);
            Tools[3].ShowPreview(true, "4.0.10", status: "已经是最新版（4.0.10）。");
        }
    }
}
