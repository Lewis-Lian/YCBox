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
        private bool _isDeleting;
        private SpaceNode _confirmTarget;
        private string _lastAction;
        private double? _progressFraction;
        private int _revision;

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
                    var label = root.TrimEnd('\\') + (system ? " 系统盘" : "") + "　已用 " + ScanResult.FormatBytes(drive.TotalSize - drive.AvailableFreeSpace)
                                + "，共 " + ScanResult.FormatBytes(drive.TotalSize);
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
            RequestDeleteCommand = new AsyncCommand(() => { ConfirmTarget = Selected; return Task.CompletedTask; }, () => CanDelete);
            CancelDeleteCommand = new AsyncCommand(() => { ConfirmTarget = null; return Task.CompletedTask; });
            RecycleCommand = new AsyncCommand(() => DeleteAsync(toRecycleBin: true), () => ConfirmTarget != null && !IsDeleting);
            DeletePermanentlyCommand = new AsyncCommand(() => DeleteAsync(toRecycleBin: false), () => ConfirmTarget != null && !IsDeleting);
        }

        /// <summary>删除后磁盘空间变了（让账户头刷新余额）。</summary>
        public event EventHandler DiskChanged;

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
        public AsyncCommand RequestDeleteCommand { get; }
        public AsyncCommand CancelDeleteCommand { get; }
        public AsyncCommand RecycleCommand { get; }
        public AsyncCommand DeletePermanentlyCommand { get; }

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
                OnPropertyChanged(nameof(ProgressUnknown));
                RaiseDeleteState();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool HasResult => _root != null;
        public bool IsIdle => !IsScanning && !HasResult;
        public bool ShowResult => !IsScanning && HasResult;

        /// <summary>快速扫描时的进度（0~1）；不知道总量时为 null，进度条来回移动。</summary>
        public double ProgressValue => (_progressFraction ?? 0) * 100;
        public bool ProgressUnknown => IsScanning && _progressFraction == null;

        private void SetFraction(double? value)
        {
            _progressFraction = value;
            OnPropertyChanged(nameof(ProgressValue));
            OnPropertyChanged(nameof(ProgressUnknown));
        }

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
                _lastAction = null;
                RaiseDeleteState();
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
                    return _lastAction ?? "单击方块或列表查看详情，双击文件夹进入下一层。";
                var text = ScanResult.FormatBytes(Selected.Size);
                if (Selected.IsDirectory)
                    text += " · " + Selected.FileCount.ToString("N0") + " 个文件";
                var extra = DeleteBlockReason ?? (Selected.IsSmallFiles ? null : SpaceHints.For(Selected.FullPath)?.Text);
                return extra == null ? text : text + " · " + extra;
            }
        }

        /// <summary>选中项不能删除时，详情用琥珀色。</summary>
        public bool SelectedDetailIsWarning => DeleteBlockReason != null;

        // ---- 删除 ----

        /// <summary>选中项不能删除的原因；可以删除为 null。</summary>
        public string DeleteBlockReason
        {
            get
            {
                if (Selected == null)
                    return null;
                if (Selected.IsSmallFiles)
                    return "这是多个小文件的合计，请在资源管理器里打开后删除具体文件。";
                if (Selected.Parent == null)
                    return "不能删除正在分析的整个位置。";
                return SpaceProtection.BlockReason(Selected.FullPath);
            }
        }

        public bool CanDelete => Selected != null && !IsScanning && !IsDeleting && DeleteBlockReason == null;

        public bool IsDeleting
        {
            get => _isDeleting;
            private set
            {
                if (!SetProperty(ref _isDeleting, value))
                    return;
                OnPropertyChanged(nameof(ConfirmButtonsEnabled));
                RaiseDeleteState();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool ConfirmButtonsEnabled => !IsDeleting;

        /// <summary>正在确认删除的项目（显示确认面板）。</summary>
        public SpaceNode ConfirmTarget
        {
            get => _confirmTarget;
            private set
            {
                if (!SetProperty(ref _confirmTarget, value))
                    return;
                OnPropertyChanged(nameof(IsConfirming));
                OnPropertyChanged(nameof(ConfirmTitle));
                OnPropertyChanged(nameof(ConfirmPath));
                OnPropertyChanged(nameof(ConfirmSize));
                OnPropertyChanged(nameof(ConfirmHint));
                OnPropertyChanged(nameof(HasConfirmHint));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsConfirming => ConfirmTarget != null;
        public string ConfirmTitle => ConfirmTarget == null ? null : (ConfirmTarget.IsDirectory ? "删除文件夹“" : "删除文件“") + ConfirmTarget.Name + "”？";
        public string ConfirmPath => ConfirmTarget?.FullPath;

        public string ConfirmSize => ConfirmTarget == null ? null
            : ConfirmTarget.IsDirectory
                ? ScanResult.FormatBytes(ConfirmTarget.Size) + "，" + ConfirmTarget.FileCount.ToString("N0") + " 个文件"
                : ScanResult.FormatBytes(ConfirmTarget.Size);

        public string ConfirmHint => ConfirmTarget == null ? null : SpaceHints.For(ConfirmTarget.FullPath)?.Text;
        public bool HasConfirmHint => !string.IsNullOrEmpty(ConfirmHint);

        /// <summary>方块图在树被修改后重新布局。</summary>
        public int Revision
        {
            get => _revision;
            private set => SetProperty(ref _revision, value);
        }

        private void RaiseDeleteState()
        {
            OnPropertyChanged(nameof(SelectedDetail));
            OnPropertyChanged(nameof(SelectedDetailIsWarning));
            OnPropertyChanged(nameof(CanDelete));
        }

        private async Task DeleteAsync(bool toRecycleBin)
        {
            var node = ConfirmTarget;
            if (node == null || IsDeleting)
                return;
            IsDeleting = true;
            NoticeText = null;
            var name = node.Name;
            var size = node.Size;
            try
            {
                var result = await SpaceDeleter.DeleteAsync(node.FullPath, toRecycleBin);
                ConfirmTarget = null;

                if (result.Aborted)
                {
                    NoticeText = "已取消删除。";
                    return;
                }

                // 更新树：删干净了就去掉；还剩一部分就重新扫描这一处
                SpaceNode remaining = null;
                if (!result.Completed)
                {
                    remaining = node.IsDirectory
                        ? (await Task.Run(() => SpaceScanner.Scan(node.FullPath, null, CancellationToken.None))).Root
                        : node;
                }
                if (remaining != node)
                    SpaceTree.Replace(node, remaining);
                var freed = size - (remaining?.Size ?? 0);

                if (Folder == null || !Folder.Ancestors().Contains(_root))
                    _folder = _root;
                _selected = null;
                OnPropertyChanged(nameof(Selected));
                OnPropertyChanged(nameof(SelectedRow));
                OnPropertyChanged(nameof(SelectedTitle));
                OnPropertyChanged(nameof(HasSelection));
                RebuildBreadcrumbs();
                RebuildRows();
                Revision++;

                if (result.Completed)
                {
                    _lastAction = toRecycleBin
                        ? "已把“" + name + "”移到回收站（" + ScanResult.FormatBytes(freed) + "）。清空回收站后才会腾出空间。"
                        : "已删除“" + name + "”，腾出 " + ScanResult.FormatBytes(freed) + "。";
                }
                else
                {
                    _lastAction = "删除了 " + ScanResult.FormatBytes(Math.Max(0, freed)) + "。";
                    NoticeText = "“" + name + "”有 " + Math.Max(1, result.Failed) + " 处没能删除，通常是文件正在被使用。关掉相关软件后可以再删一次。"
                                 + (result.FirstError == null ? "" : "（" + result.FirstError + "）");
                }
                RaiseDeleteState();
                DiskChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                ConfirmTarget = null;
                NoticeText = "删除没有完成：" + ex.Message;
            }
            finally
            {
                IsDeleting = false;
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
                SetFraction(null);
                var progress = new Progress<SpaceScanProgress>(p =>
                {
                    if (!IsScanning)
                        return;
                    SetFraction(p.Fraction);
                    ProgressText = p.Fraction != null
                        ? "快速模式：" + p.Current + "\n已读到 " + p.Files.ToString("N0") + " 条记录"
                        : "已找到 " + p.Files.ToString("N0") + " 个文件，共 " + ScanResult.FormatBytes(p.Bytes) + "\n" + (p.Current ?? "");
                });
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
            Revision++;

            SummaryText = "共 " + result.Files.ToString("N0") + " 个文件，" + ScanResult.FormatBytes(_root.Size)
                          + "，用时 " + result.Elapsed.TotalSeconds.ToString("0.0") + " 秒"
                          + (result.UsedMft
                              ? "（快速模式：直接读取 NTFS 文件总表，硬链接只算一次）。"
                              : (result.DeniedFolders > 0 ? "；" + result.DeniedFolders + " 个文件夹没有权限读取，未计入" : "")
                                + "。硬链接（如 WinSxS）可能重复计算。");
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
                // 百分比按整个分析范围算，和方块图一致
                foreach (var f in SpaceScanner.LargestFiles(_root, 100))
                    Rows.Add(new SpaceRowViewModel(f, _root.Size, -1, showPath: true));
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
        internal void ShowPreview(SpaceScanResult result, SpaceNode folder, SpaceNode selected, bool largest, bool scanning, string progress,
            double? fraction = null, bool confirm = false)
        {
            SetFraction(fraction);
            ConfirmTarget = null;
            if (result != null)
                ApplyResult(result);
            if (folder != null)
                Folder = folder;
            ShowLargest = largest;
            Selected = selected;
            IsScanning = scanning;
            ProgressText = progress;
            if (confirm)
                ConfirmTarget = selected;
        }
    }
}
