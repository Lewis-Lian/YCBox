using System;
using System.Reflection;
using System.Threading.Tasks;
using YCBox.App.Infrastructure;
using YCBox.Core;
using YCBox.Core.Moving;

namespace YCBox.App.ViewModels
{
    /// <summary>软件设置面板。改动立即保存。</summary>
    public sealed class SettingsViewModel : ObservableObject
    {
        private bool _isOpen;
        private string _defaultRoot;

        public SettingsViewModel(AppSettings settings)
        {
            Settings = settings;
            CloseCommand = new AsyncCommand(() => { IsOpen = false; return Task.CompletedTask; });
            BrowseCommand = new AsyncCommand(() => { Browse(); return Task.CompletedTask; });
            UseDefaultCommand = new AsyncCommand(() => { MoveRoot = ""; return Task.CompletedTask; }, () => !string.IsNullOrWhiteSpace(Settings.MoveRoot));
        }

        public AppSettings Settings { get; }
        public AsyncCommand CloseCommand { get; }
        public AsyncCommand BrowseCommand { get; }
        public AsyncCommand UseDefaultCommand { get; }

        /// <summary>设置改了（搬家页要跟着刷新目标位置）。</summary>
        public event EventHandler Changed;

        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                if (!SetProperty(ref _isOpen, value))
                    return;
                if (value)
                {
                    _defaultRoot = null;
                    RaiseRoot();
                }
            }
        }

        /// <summary>文本框里的内容；空表示用默认位置。</summary>
        public string MoveRoot
        {
            get => Settings.MoveRoot ?? "";
            set
            {
                var trimmed = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                if (string.Equals(trimmed, Settings.MoveRoot, StringComparison.Ordinal))
                    return;
                Settings.MoveRoot = trimmed;
                Save();
                RaiseRoot();
            }
        }

        public string DefaultRoot => _defaultRoot ?? (_defaultRoot = MoveRules.DefaultRoot() ?? "");

        public string MoveRootPlaceholder => DefaultRoot.Length == 0 ? "例如 D:\\" + MoveRules.DefaultFolderName : "默认：" + DefaultRoot;

        public string MoveRootHint => DefaultRoot.Length == 0
            ? "这台电脑上没有找到系统盘以外的 NTFS 硬盘，暂时不能搬家。"
            : "留空时放在 " + DefaultRoot + "（系统盘以外可用空间最大的硬盘）。改了之后，已经搬过去的文件不会跟着移动。";

        public string MoveRootError => MoveRules.ValidateRoot(Settings.EffectiveMoveRoot);
        public bool HasMoveRootError => MoveRootError != null && (Settings.MoveRoot != null || DefaultRoot.Length > 0);

        public bool DeleteBackupAfterMove
        {
            get => Settings.DeleteBackupAfterMove;
            set
            {
                if (Settings.DeleteBackupAfterMove == value)
                    return;
                Settings.DeleteBackupAfterMove = value;
                Save();
                OnPropertyChanged();
            }
        }

        public string VersionText
        {
            get
            {
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                return "YCBox " + version.ToString(3) + " · 免费开源（MIT 许可）";
            }
        }

        private void Browse()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
                   {
                       Description = "选择搬家的目标文件夹（会在里面按原来的路径存放）",
                       ShowNewFolderButton = true,
                   })
            {
                var current = Settings.EffectiveMoveRoot;
                if (!string.IsNullOrEmpty(current))
                    dialog.SelectedPath = System.IO.Directory.Exists(current) ? current : System.IO.Path.GetPathRoot(current);
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                    return;
                var path = dialog.SelectedPath;
                // 选的是盘符根目录时自动加上 YCBoxMoving，免得文件散在根目录
                if (System.IO.Path.GetPathRoot(path) == path)
                    path = System.IO.Path.Combine(path, MoveRules.DefaultFolderName);
                MoveRoot = path;
            }
        }

        private void Save()
        {
            try
            {
                Settings.Save();
            }
            catch (Exception)
            {
                // 保存失败下次启动用默认值，不影响这次使用
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void RaiseRoot()
        {
            OnPropertyChanged(nameof(MoveRoot));
            OnPropertyChanged(nameof(DefaultRoot));
            OnPropertyChanged(nameof(MoveRootPlaceholder));
            OnPropertyChanged(nameof(MoveRootHint));
            OnPropertyChanged(nameof(MoveRootError));
            OnPropertyChanged(nameof(HasMoveRootError));
        }
    }
}
