using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Update;

namespace YCBox.App.ViewModels
{
    public enum UpdatePhase
    {
        Idle,
        Checking,
        UpToDate,
        Available,
        Downloading,
        Ready,
        Failed,
    }

    /// <summary>
    /// 检测更新：启动几秒后在后台查一次 GitHub Releases，有新版本就在内容区顶部显示提示条；
    /// 左侧导航底部可以手动检查。更新 = 下载便携版压缩包、校验 SHA-256，再关闭 YCBox 覆盖安装并重新打开。
    /// </summary>
    public sealed class UpdateViewModel : ObservableObject
    {
        private UpdatePhase _phase;
        private ReleaseInfo _release;
        private string _payload;
        private string _error;
        private int _progress;
        private bool _dismissed;
        private CancellationTokenSource _download;

        /// <summary>正在清理文件时不能重启安装（主界面告诉这里）。</summary>
        internal Func<bool> IsCleaning { get; set; } = () => false;

        public UpdateViewModel()
        {
            CheckCommand = new AsyncCommand(() => CheckAsync(true), () => !IsWorking);
            PrimaryCommand = new AsyncCommand(PrimaryAsync, () => ShowPrimary);
            NotesCommand = new RelayCommand(_ => OpenNotes());
            SkipCommand = new RelayCommand(_ => Skip());
            CancelDownloadCommand = new RelayCommand(_ => _download?.Cancel(), _ => _phase == UpdatePhase.Downloading);
            DismissCommand = new RelayCommand(_ => { _dismissed = true; Notify(); });
        }

        public ICommand CheckCommand { get; }
        public ICommand PrimaryCommand { get; }
        public ICommand NotesCommand { get; }
        public ICommand SkipCommand { get; }
        public ICommand DismissCommand { get; }
        public ICommand CancelDownloadCommand { get; }

        public string VersionText => "版本 " + UpdateChecker.Format(UpdateChecker.CurrentVersion);

        private bool IsWorking => _phase == UpdatePhase.Checking || _phase == UpdatePhase.Downloading || _phase == UpdatePhase.Ready;

        private string NewVersion => UpdateChecker.Format(_release?.Version);

        // ---- 左侧导航底部 ----

        public string SideLinkText
        {
            get
            {
                switch (_phase)
                {
                    case UpdatePhase.Checking: return "正在检查…";
                    case UpdatePhase.UpToDate: return "已是最新版本";
                    case UpdatePhase.Failed when _release == null: return "检查失败，重试";
                    case UpdatePhase.Idle when _release == null: return "检查更新";
                    default: return "新版本 " + NewVersion;
                }
            }
        }

        public string SideToolTip => _phase == UpdatePhase.Failed && _release == null ? _error : "从 GitHub 检查有没有新版本";

        public bool HasNewVersion => _release != null;

        // ---- 顶部提示条 ----

        public bool ShowBanner => _release != null && !_dismissed && _phase != UpdatePhase.Checking;

        public bool IsBannerError => _phase == UpdatePhase.Failed;

        public string BannerTitle
        {
            get
            {
                switch (_phase)
                {
                    case UpdatePhase.Downloading: return "正在下载新版本 " + NewVersion;
                    case UpdatePhase.Ready: return "新版本 " + NewVersion + " 已下载好";
                    case UpdatePhase.Failed: return "更新到 " + NewVersion + " 没有成功";
                    default: return "发现新版本 " + NewVersion;
                }
            }
        }

        public string BannerText
        {
            get
            {
                switch (_phase)
                {
                    case UpdatePhase.Downloading:
                        return "已下载 " + _progress + "%";
                    case UpdatePhase.Ready:
                        return "安装时 YCBox 会重启。";
                    case UpdatePhase.Failed:
                        return _error;
                    default:
                        var when = _release?.PublishedAt > DateTimeOffset.MinValue ? " · 发布于 " + _release.PublishedAt.LocalDateTime.ToString("yyyy-MM-dd") : "";
                        return _release?.Package == null
                            ? "当前 " + UpdateChecker.Format(UpdateChecker.CurrentVersion) + when + "。请到发布页下载。"
                            : "当前 " + UpdateChecker.Format(UpdateChecker.CurrentVersion) + when + "。设置和备份会保留。";
                }
            }
        }

        public string NotesToolTip => string.IsNullOrWhiteSpace(_release?.Notes) ? "在浏览器里打开发布页" : Shorten(_release.Notes);

        public bool ShowProgress => _phase == UpdatePhase.Downloading;

        public int Progress => _progress;

        public bool ShowPrimary =>
            _release?.Package != null && (_phase == UpdatePhase.Available || _phase == UpdatePhase.Ready || _phase == UpdatePhase.Failed);

        public string PrimaryText
        {
            get
            {
                switch (_phase)
                {
                    case UpdatePhase.Ready: return "重启并安装";
                    case UpdatePhase.Failed: return "重试";
                    default: return "立即更新";
                }
            }
        }

        public bool ShowSkip => _phase == UpdatePhase.Available;

        public bool ShowDismiss => _phase != UpdatePhase.Downloading;

        // ---- 流程 ----

        /// <summary>窗口打开后调用：等几秒再静悄悄地查一次，失败不打扰。顺便清掉上次更新留下的文件。</summary>
        public async void StartAutoCheck()
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            _ = Task.Run(() => UpdateInstaller.CleanupStaging(UpdateInstaller.AppDir));
            if (_phase == UpdatePhase.Idle && Infrastructure.Settings.Current.AutoCheckUpdate)
                await CheckAsync(false);
        }

        private async Task CheckAsync(bool manual)
        {
            // 已经知道有新版本：点左侧的链接只是把提示条叫回来
            if (manual && _release != null && _phase != UpdatePhase.Failed)
            {
                _dismissed = false;
                Notify();
                return;
            }

            var previous = _release;
            SetPhase(UpdatePhase.Checking);
            try
            {
                var release = await UpdateChecker.CheckAsync();
                if (!UpdateChecker.IsNewer(release, UpdateChecker.CurrentVersion))
                {
                    _release = null;
                    SetPhase(manual ? UpdatePhase.UpToDate : UpdatePhase.Idle);
                    return;
                }
                _release = release;
                // 自动检查时，用户跳过的版本不弹提示条（左侧仍显示“新版本”）
                _dismissed = !manual && string.Equals(SkippedVersion, UpdateChecker.Format(release.Version), StringComparison.Ordinal);
                SetPhase(UpdatePhase.Available);
            }
            catch (Exception ex)
            {
                _release = previous;
                _error = Describe(ex);
                SetPhase(manual ? UpdatePhase.Failed : UpdatePhase.Idle);
            }
        }

        private async Task PrimaryAsync()
        {
            if (_phase == UpdatePhase.Ready)
            {
                Install();
                return;
            }

            _progress = 0;
            _download = new CancellationTokenSource();
            var token = _download.Token;
            SetPhase(UpdatePhase.Downloading);
            try
            {
                var progress = new Progress<int>(p => { _progress = p; OnPropertyChanged(nameof(Progress)); OnPropertyChanged(nameof(BannerText)); });
                var release = _release;
                _payload = await Task.Run(() => UpdateInstaller.DownloadAsync(release, UpdateInstaller.AppDir, progress, token));
                SetPhase(UpdatePhase.Ready);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                SetPhase(UpdatePhase.Available);
            }
            catch (Exception ex)
            {
                _error = Describe(ex);
                SetPhase(UpdatePhase.Failed);
            }
        }

        private void Install()
        {
            if (IsCleaning())
            {
                _ = Dialog.AlertAsync("正在清理", "等清理完成或停止清理后，再安装新版本。");
                return;
            }
            try
            {
                UpdateInstaller.StartApply(_payload, UpdateInstaller.AppDir);
            }
            catch (Exception ex)
            {
                _error = "没能启动更新程序：" + ex.Message;
                SetPhase(UpdatePhase.Failed);
                return;
            }
            Application.Current.Shutdown();
        }

        private void OpenNotes()
        {
            var url = _release?.PageUrl?.ToString() ?? UpdateChecker.ReleasesPage;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception)
            {
                _ = Dialog.AlertAsync("没能打开浏览器", "请复制地址到浏览器打开。", detail: url);
            }
        }

        private void Skip()
        {
            if (_release == null)
                return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SkipFile));
                File.WriteAllText(SkipFile, UpdateChecker.Format(_release.Version));
            }
            catch (Exception)
            {
            }
            _dismissed = true;
            Notify();
        }

        /// <summary>设置页：跳过的版本（没有是 null）。</summary>
        public string SkippedText => SkippedVersion is string v && v.Length > 0 ? "已跳过版本 " + v + "，打开 YCBox 时不再提示它" : null;

        public bool HasSkipped => SkippedText != null;

        /// <summary>取消跳过：下次检查到这个版本还会提示。</summary>
        public ICommand ClearSkipCommand => _clearSkip ?? (_clearSkip = new RelayCommand(_ =>
        {
            try
            {
                if (File.Exists(SkipFile))
                    File.Delete(SkipFile);
            }
            catch (Exception)
            {
            }
            _dismissed = false;
            Notify();
        }));

        private ICommand _clearSkip;

        private static string SkipFile => Core.AppPaths.Data("skipped-update.txt");

        private static string SkippedVersion
        {
            get
            {
                try
                {
                    return File.Exists(SkipFile) ? File.ReadAllText(SkipFile).Trim() : null;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        private static string Describe(Exception ex)
        {
            if (ex is AggregateException agg && agg.InnerException != null)
                ex = agg.InnerException;
            if (ex is InvalidDataException)
                return ex.Message;
            if (ex is TaskCanceledException)
                return "连接 GitHub 超时，请检查网络后重试。";
            if (ex is HttpRequestException)
                return "连不上 GitHub，请检查网络后重试。";
            if (ex is UnauthorizedAccessException)
                return "没有权限写入程序文件夹，请到发布页下载。";
            return ex.Message;
        }

        private static string Shorten(string text)
        {
            text = text.Replace("\r", "").Trim();
            return text.Length <= 600 ? text : text.Substring(0, 600) + "…";
        }

        private void SetPhase(UpdatePhase phase)
        {
            _phase = phase;
            Notify();
        }

        private void Notify()
        {
            OnPropertyChanged(nameof(SideLinkText));
            OnPropertyChanged(nameof(SideToolTip));
            OnPropertyChanged(nameof(SkippedText));
            OnPropertyChanged(nameof(HasSkipped));
            OnPropertyChanged(nameof(HasNewVersion));
            OnPropertyChanged(nameof(ShowBanner));
            OnPropertyChanged(nameof(IsBannerError));
            OnPropertyChanged(nameof(BannerTitle));
            OnPropertyChanged(nameof(BannerText));
            OnPropertyChanged(nameof(NotesToolTip));
            OnPropertyChanged(nameof(ShowProgress));
            OnPropertyChanged(nameof(Progress));
            OnPropertyChanged(nameof(ShowPrimary));
            OnPropertyChanged(nameof(PrimaryText));
            OnPropertyChanged(nameof(ShowSkip));
            OnPropertyChanged(nameof(ShowDismiss));
            CommandManager.InvalidateRequerySuggested();
        }

        // ---- 截图模式 ----

        internal void ShowPreview(UpdatePhase phase, ReleaseInfo release, int progress = 0, string error = null)
        {
            _release = release;
            _progress = progress;
            _error = error;
            _dismissed = false;
            SetPhase(phase);
        }
    }
}
