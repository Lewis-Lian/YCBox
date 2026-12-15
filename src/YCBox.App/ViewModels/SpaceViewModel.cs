using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using FluentCleaner.Models;
using YCBox.App.Controls;
using YCBox.App.Infrastructure;
using YCBox.Core.Space;

namespace YCBox.App.ViewModels
{
    /// <summary>可选的分析位置：本机磁盘，或用户选的文件夹。</summary>
    public sealed class SpaceLocation
    {
        public SpaceLocation(string label, string path)
        {
            Label = label;
            Path = path;
        }

        public string Label { get; }
        public string Path { get; }
        public override string ToString() => Label;
    }

    /// <summary>右侧列表的一行。</summary>
    public sealed class SpaceRowViewModel
    {
        public SpaceRowViewModel(SpaceNode node, long parentSize, int branch, bool showPath)
        {
            Node = node;
            var share = parentSize > 0 ? (double)node.Size / parentSize : 0;
            Ratio = share;
            PercentText = share >= 0.001 ? share.ToString("P1") : "<0.1%";
            Swatch = branch >= 0 ? new SolidColorBrush(SpaceTreemap.BranchColor(branch)) : null;
            Hint = node.IsSmallFiles ? null : SpaceHints.For(node.FullPath);
            Detail = showPath ? node.Parent?.FullPath
                : node.IsSmallFiles ? "小于 1 MB 的文件合计"
                : node.IsDirectory ? (node.Denied ? "没有权限读取" : node.FileCount.ToString("N0") + " 个文件")
                : null;
        }

        public SpaceNode Node { get; }
        public string Name => Node.Name;
        public string SizeText => ScanResult.FormatBytes(Node.Size);
        public string PercentText { get; }
        public double Ratio { get; }
        public double RestRatio => 1 - Ratio;
        public Brush Swatch { get; }
        public bool HasSwatch => Swatch != null;
        public string Detail { get; }
        public bool HasDetail => !string.IsNullOrEmpty(Detail);
        public SpaceHint Hint { get; }
        public bool HasHint => Hint != null;
        public string HintText => Hint?.Text;
        public bool HintIsKeep => Hint?.Kind == HintKind.Keep;
        public bool HintIsCleanable => Hint?.Kind == HintKind.Cleanable;
        public bool CanOpen => Node.IsDirectory && Node.HasChildren;
    }

    public sealed class SpaceViewModel : ObservableObject
    {
        private CancellationTokenSource _cts;
        private bool _isScanning;
        private string _progressText;
        private string _summaryText;
        private string _noticeText;
        private SpaceNode _root;
        private SpaceNode _folder;
        private SpaceNode _selected;
        private SpaceLocation _location;
        private bool _showLargest;

        public SpaceViewModel()
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                        continue;
                    var root = drive.RootDirectory.FullName;
                    var system = string.Equals(root, SpaceHints.SystemRoot, StringComparison.OrdinalIgnoreCase);
                    var label = root.TrimEnd('\\') + (system ? "（系统盘）" : "") + "　已用 " + ScanResult.FormatBytes(drive.TotalSize - drive.AvailableFreeSpace)
                                + " / " + ScanResult.FormatBytes(drive.TotalSize);
                    Locations.Add(new SpaceLocation(label, root));
                }
                catch (Exception)
                {
                    // 读不到的盘不列出
                }
            }
            _location = Locations.FirstOrDefault(l => string.Equals(l.Path, SpaceHints.SystemRoot, StringComparison.OrdinalIgnoreCase))
                        ?? Locations.FirstOrDefault();

            ScanCommand = new AsyncCommand(ScanAsync, () => !IsScanning && Location != null);
            StopCommand = new AsyncCommand(() => { _cts?.Cancel(); return Task.CompletedTask; }, () => IsScanning);
            ChooseFolderCommand = new AsyncCommand(ChooseFolderAsync, () => !IsScanning);
            UpCommand = new AsyncCommand(() => { Open(Folder?.Parent); return Task.CompletedTask; }, () => Folder?.Parent != null);
            RevealCommand = new AsyncCommand(() => { Reveal(Selected); return Task.CompletedTask; }, () => Selected != null);
            OpenCommand = new RelayCommand(p => Open(p as SpaceNode ?? (p as SpaceRowViewModel)?.Node));
            ToggleLargestCommand = new AsyncCommand(() => { ShowLargest = !ShowLargest; return Task.CompletedTask; }, () => HasResult);
        }

        public ObservableCollection<SpaceLocation> Locations { get; } = new ObservableCollection<SpaceLocation>();
        public ObservableCollection<SpaceNode> Breadcrumbs { get; } = new ObservableCollection<SpaceNode>();
        public ObservableCollection<SpaceRowViewModel> Rows { get; } = new ObservableCollection<SpaceRowViewModel>();

        public AsyncCommand ScanCommand { get; }
        public AsyncCommand StopCommand { get; }
        public AsyncCommand ChooseFolderCommand { get; }
        public AsyncCommand UpCommand { get; }
        public AsyncCommand RevealCommand { get; }
        public ICommand OpenCommand { get; }
        public AsyncCommand ToggleLargestCommand { get; }

        public SpaceLocation Location
        {
            get => _location;
            set => SetProperty(ref _location, value);
        }

        public bool IsScanning
        {
            get => _isScanning;
            private set
            {
                if (!SetProperty(ref _isScanning, value))
                    return;
                OnPropertyChanged(nameof(IsIdle));
                OnPropertyChanged(nameof(ShowResult));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool HasResult => _root != null;
        public bool IsIdle => !IsScanning && !HasResult;
        public bool ShowResult => !IsScanning && HasResult;

        public string ProgressText
        {
            get => _progressText;
            private set => SetProperty(ref _progressText, value);
        }

        public string SummaryText
        {
            get => _summaryText;
            private set => SetProperty(ref _summaryText, value);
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

        public string ScanButtonText => HasResult ? "重新分析" : "开始分析";

        /// <summary>方块图当前显示的文件夹。</summary>
        public SpaceNode Folder
        {
            get => _folder;
            private set
            {
                if (!SetProperty(ref _folder, value))
                    return;
                RebuildBreadcrumbs();
                RebuildRows();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>选中的节点（方块图和列表同步）。</summary>
        public SpaceNode Selected
        {
            get => _selected;
            set
            {
                if (!SetProperty(ref _selected, value))
                    return;
                OnPropertyChanged(nameof(SelectedRow));
                OnPropertyChanged(nameof(SelectedTitle));
                OnPropertyChanged(nameof(SelectedDetail));
                OnPropertyChanged(nameof(HasSelection));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public SpaceRowViewModel SelectedRow
        {
            get => Rows.FirstOrDefault(r => r.Node == Selected);
            set
            {
                if (value != null)
                    Selected = value.Node;
            }
        }

        public bool HasSelection => Selected != null;
        public string SelectedTitle => Selected == null ? null : Selected.IsSmallFiles ? Selected.FullPath + "（" + Selected.Name + "）" : Selected.FullPath;

        public string SelectedDetail
        {
            get
            {
                if (Selected == null)
                    return "单击方块或列表查看详情，双击文件夹进入下一层。";
                var text = ScanResult.FormatBytes(Selected.Size);
                if (Selected.IsDirectory)
                    text += " · " + Selected.FileCount.ToString("N0") + " 个文件";
                var hint = Selected.IsSmallFiles ? null : SpaceHints.For(Selected.FullPath);
                return hint == null ? text : text + " · " + hint.Text;
            }
        }

        public bool ShowLargest
        {
            get => _showLargest;
            set
            {
                if (!SetProperty(ref _showLargest, value))
                    return;
                OnPropertyChanged(nameof(ListTitle));
                OnPropertyChanged(nameof(LargestButtonText));
                RebuildRows();
            }
        }

        public string ListTitle => ShowLargest ? "最大的 100 个文件" : "当前文件夹";
        public string LargestButtonText => ShowLargest ? "看当前文件夹" : "看最大的文件";

        // ----

        private async Task ScanAsync()
        {
            var location = Location;
            if (location == null)
                return;
            _cts = new CancellationTokenSource();
            NoticeText = null;
            IsScanning = true;
            ProgressText = "准备中…";
            try
            {
                var progress = new Progress<SpaceScanProgress>(p =>
                    ProgressText = "已找到 " + p.Files.ToString("N0") + " 个文件，共 " + ScanResult.FormatBytes(p.Bytes) + "\n" + (p.Current ?? ""));
                var result = await SpaceScanner.ScanAsync(location.Path, progress, _cts.Token);
                ApplyResult(result);
            }
            catch (OperationCanceledException)
            {
                NoticeText = "已停止分析。";
            }
            catch (Exception ex)
            {
                NoticeText = "分析没有完成：" + ex.Message;
            }
            finally
            {
                IsScanning = false;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void ApplyResult(SpaceScanResult result)
        {
            _root = result.Root;
            _root.Name = _root.FullPath.TrimEnd('\\');
            OnPropertyChanged(nameof(HasResult));
            OnPropertyChanged(nameof(IsIdle));
            OnPropertyChanged(nameof(ShowResult));
            OnPropertyChanged(nameof(ScanButtonText));
            _showLargest = false;
            OnPropertyChanged(nameof(ShowLargest));
            OnPropertyChanged(nameof(ListTitle));
            OnPropertyChanged(nameof(LargestButtonText));
            _folder = null;
            Folder = _root;
            Selected = null;

            SummaryText = "共 " + result.Files.ToString("N0") + " 个文件，" + ScanResult.FormatBytes(_root.Size)
                          + "，用时 " + result.Elapsed.TotalSeconds.ToString("0.0") + " 秒"
                          + (result.DeniedFolders > 0 ? "；" + result.DeniedFolders + " 个文件夹没有权限读取，未计入" : "")
                          + "。大小按文件实际大小统计，硬链接（如 WinSxS）可能重复计算。";
        }

        private void Open(SpaceNode node)
        {
            if (node == null)
                return;
            if (node.IsDirectory && node.HasChildren)
            {
                if (ShowLargest)
                {
                    _showLargest = false;
                    OnPropertyChanged(nameof(ShowLargest));
                    OnPropertyChanged(nameof(ListTitle));
                    OnPropertyChanged(nameof(LargestButtonText));
                }
                Folder = node;
                Selected = null;
            }
            else
            {
                // 文件：跳到它所在的文件夹并选中
                if (node.Parent != null && node.Parent != Folder)
                    Folder = node.Parent;
                Selected = node;
            }
        }

        private void RebuildBreadcrumbs()
        {
            Breadcrumbs.Clear();
            if (Folder == null)
                return;
            foreach (var n in Folder.Ancestors().Reverse())
                Breadcrumbs.Add(n);
        }

        private void RebuildRows()
        {
            Rows.Clear();
            if (_root == null || Folder == null)
                return;
            if (ShowLargest)
            {
                var largest = SpaceScanner.LargestFiles(_root, 100);
                var max = largest.Count == 0 ? 0 : largest[0].Size;
                foreach (var f in largest)
                    Rows.Add(new SpaceRowViewModel(f, max, -1, showPath: true));
            }
            else if (Folder.Children != null)
            {
                var i = 0;
                foreach (var child in Folder.Children)
                {
                    if (child.Size <= 0 && !child.Denied)
                        continue;
                    Rows.Add(new SpaceRowViewModel(child, Folder.Size, i++, showPath: false));
                }
            }
            OnPropertyChanged(nameof(SelectedRow));
        }

        private static void Reveal(SpaceNode node)
        {
            if (node == null)
                return;
            try
            {
                if (node.IsSmallFiles || node.Parent == null)
                    Process.Start("explorer.exe", "\"" + node.FullPath + "\"");
                else
                    Process.Start("explorer.exe", "/select,\"" + node.FullPath + "\"");
            }
            catch (Exception)
            {
                // 打不开就算了，不影响分析
            }
        }

        private Task ChooseFolderAsync()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "选择要分析的文件夹",
                ShowNewFolderButton = false,
            })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrEmpty(dialog.SelectedPath))
                    return Task.CompletedTask;
                var existing = Locations.FirstOrDefault(l => string.Equals(l.Path, dialog.SelectedPath, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    existing = new SpaceLocation(dialog.SelectedPath, dialog.SelectedPath);
                    Locations.Add(existing);
                }
                Location = existing;
            }
            return ScanAsync();
        }

        /// <summary>仅供 --capture 截图模式：直接摆出分析结果（示例数据）。</summary>
        internal void ShowPreview(SpaceScanResult result, SpaceNode folder, SpaceNode selected, bool largest, bool scanning, string progress)
        {
            if (result != null)
                ApplyResult(result);
            if (folder != null)
                Folder = folder;
            if (largest)
                ShowLargest = true;
            Selected = selected;
            IsScanning = scanning;
            ProgressText = progress;
        }
    }
}
