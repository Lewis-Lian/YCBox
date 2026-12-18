using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using FluentCleaner.Models;
using YCBox.App.Infrastructure;
using YCBox.Core.Imaging;

namespace YCBox.App.Apps
{
    /// <summary>图片压缩 / 格式转换：一批图片改质量、改尺寸、改格式，可以限制文件大小（报名网站常要求）。</summary>
    public sealed class ImageToolViewModel : ObservableObject
    {
        private bool _isBusy;
        private double _progress;
        private string _progressText;
        private string _notice;
        private string _resultText;
        private bool _resultOk;
        private string _lastOutput;
        private CancellationTokenSource _cancel;

        private int _formatIndex;
        private int _quality = 80;
        private int _resizeIndex;
        private string _maxSideText = "1920";
        private string _percentText = "50";
        private bool _limitSize;
        private string _maxKbText = "200";
        private bool _saveToSource = true;
        private string _customFolder;

        public ImageToolViewModel()
        {
            Files.CollectionChanged += (s, e) =>
            {
                OnPropertyChanged(nameof(HasFiles));
                OnPropertyChanged(nameof(NoFiles));
                OnPropertyChanged(nameof(FileCountText));
            };
            AddFilesCommand = new RelayCommand(_ => PickFiles(), _ => !IsBusy);
            ClearCommand = new RelayCommand(_ => { Files.Clear(); ResultText = null; }, _ => !IsBusy && HasFiles);
            StartCommand = new AsyncCommand(StartAsync, () => !IsBusy && HasFiles);
            StopCommand = new RelayCommand(_ => _cancel?.Cancel(), _ => IsBusy);
            ChooseFolderCommand = new RelayCommand(_ => ChooseFolder(), _ => !IsBusy);
            UseSourceFolderCommand = new RelayCommand(_ => SaveToSource = true, _ => !IsBusy);
            OpenOutputCommand = new RelayCommand(_ => Shell.Reveal(_lastOutput), _ => !string.IsNullOrEmpty(_lastOutput));
            DismissNoticeCommand = new RelayCommand(_ => Notice = null);
        }

        public ObservableCollection<PdfFileItem> Files { get; } = new ObservableCollection<PdfFileItem>();
        public bool HasFiles => Files.Count > 0;
        public bool NoFiles => !HasFiles;
        public string FileCountText => "共 " + Files.Count + " 张图片";

        public ICommand AddFilesCommand { get; }
        public ICommand ClearCommand { get; }
        public AsyncCommand StartCommand { get; }
        public ICommand StopCommand { get; }
        public ICommand ChooseFolderCommand { get; }
        public ICommand UseSourceFolderCommand { get; }
        public ICommand OpenOutputCommand { get; }
        public ICommand DismissNoticeCommand { get; }

        public string Notice
        {
            get => _notice;
            set
            {
                if (SetProperty(ref _notice, value))
                    OnPropertyChanged(nameof(HasNotice));
            }
        }

        public bool HasNotice => !string.IsNullOrEmpty(Notice);

        // ---- 加图片 ----

        private void PickFiles()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Multiselect = true,
                Title = "选择图片",
                Filter = "图片|" + string.Join(";", ImageFiles.ReadableExtensions.Select(e => "*" + e)) + "|所有文件|*.*",
            };
            if (dialog.ShowDialog() == true)
                Drop(dialog.FileNames);
        }

        public void Drop(IEnumerable<string> paths)
        {
            if (IsBusy)
                return;
            var skipped = 0;
            foreach (var path in AppFiles.Expand(paths))
            {
                if (!ImageFiles.ReadableExtensions.Contains((Path.GetExtension(path) ?? "").ToLowerInvariant()))
                {
                    skipped++;
                    continue;
                }
                if (Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
                    continue;
                Files.Add(new PdfFileItem(path, i => Files.Remove(i), (i, d) => { }));
            }
            ResultText = null;
            Notice = skipped > 0 ? "跳过了 " + skipped + " 个不是图片的文件（支持 JPG、PNG、BMP、GIF、TIFF）。" : null;
            CommandManager.InvalidateRequerySuggested();
        }

        // ---- 选项 ----

        public IReadOnlyList<string> Formats { get; } = new[] { "保持原格式", "JPG（照片用，文件小）", "PNG（截图、图标用，无损）", "BMP（不压缩）" };
        public IReadOnlyList<string> ResizeModes { get; } = new[] { "不改尺寸", "长边不超过", "按比例缩小" };

        public int FormatIndex
        {
            get => _formatIndex;
            set
            {
                if (SetProperty(ref _formatIndex, value))
                    OnPropertyChanged(nameof(QualityMatters));
            }
        }

        /// <summary>JPEG 才有“质量”。</summary>
        public bool QualityMatters => FormatIndex != 2 && FormatIndex != 3;

        public int Quality
        {
            get => _quality;
            set
            {
                if (SetProperty(ref _quality, Math.Max(10, Math.Min(100, value))))
                    OnPropertyChanged(nameof(QualityText));
            }
        }

        public string QualityText => Quality + (Quality >= 90 ? "（几乎看不出区别）" : Quality >= 70 ? "（推荐，清晰且小）" : Quality >= 50 ? "（文件很小，细节略有损失）" : "（会比较模糊）");

        public int ResizeIndex
        {
            get => _resizeIndex;
            set
            {
                if (SetProperty(ref _resizeIndex, value))
                {
                    OnPropertyChanged(nameof(ShowMaxSide));
                    OnPropertyChanged(nameof(ShowPercent));
                }
            }
        }

        public bool ShowMaxSide => ResizeIndex == 1;
        public bool ShowPercent => ResizeIndex == 2;
        public string MaxSideText { get => _maxSideText; set => SetProperty(ref _maxSideText, value); }
        public string PercentText { get => _percentText; set => SetProperty(ref _percentText, value); }

        /// <summary>限制文件大小（只对 JPG）。</summary>
        public bool LimitSize { get => _limitSize; set => SetProperty(ref _limitSize, value); }
        public string MaxKbText { get => _maxKbText; set => SetProperty(ref _maxKbText, value); }

        public bool SaveToSource
        {
            get => _saveToSource;
            set
            {
                if (SetProperty(ref _saveToSource, value))
                    OnPropertyChanged(nameof(OutputText));
            }
        }

        public string OutputText => SaveToSource || string.IsNullOrEmpty(_customFolder) ? "原图片所在的文件夹（文件名后面加“_压缩”，不会覆盖原图）" : _customFolder;

        private void ChooseFolder()
        {
            var folder = AppFiles.PickFolder("处理好的图片保存到哪个文件夹", _customFolder);
            if (folder == null)
                return;
            _customFolder = folder;
            _saveToSource = false;
            OnPropertyChanged(nameof(SaveToSource));
            OnPropertyChanged(nameof(OutputText));
        }

        // ---- 处理 ----

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(IsIdle));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool IsIdle => !IsBusy;
        public double Progress { get => _progress; private set => SetProperty(ref _progress, value); }
        public string ProgressText { get => _progressText; private set => SetProperty(ref _progressText, value); }

        public string ResultText
        {
            get => _resultText;
            private set
            {
                if (SetProperty(ref _resultText, value))
                    OnPropertyChanged(nameof(HasResult));
            }
        }

        public bool HasResult => !string.IsNullOrEmpty(ResultText);
        public bool ResultOk { get => _resultOk; private set => SetProperty(ref _resultOk, value); }
        public bool HasOutput => !string.IsNullOrEmpty(_lastOutput);

        internal void CancelWork() => _cancel?.Cancel();

        private bool TryOptions(out ImageCompressOptions options, out string error)
        {
            options = new ImageCompressOptions
            {
                Format = (ImageOutputFormat)Math.Max(0, Math.Min(3, FormatIndex)),
                Quality = Quality,
                Resize = (ImageResizeMode)Math.Max(0, Math.Min(2, ResizeIndex)),
                Suffix = SaveToSource ? "_压缩" : "",
            };
            error = null;
            if (options.Resize == ImageResizeMode.MaxSide)
            {
                if (!int.TryParse((MaxSideText ?? "").Trim(), out var side) || side < 16 || side > 20000)
                {
                    error = "“长边不超过”要填 16 到 20000 之间的像素数，例如 1920。";
                    return false;
                }
                options.MaxSide = side;
            }
            if (options.Resize == ImageResizeMode.Percent)
            {
                if (!int.TryParse((PercentText ?? "").Trim().TrimEnd('%'), out var p) || p < 1 || p > 99)
                {
                    error = "缩小比例要填 1 到 99 之间的数，例如 50 表示缩成一半。";
                    return false;
                }
                options.Percent = p;
            }
            if (LimitSize && QualityMatters)
            {
                if (!int.TryParse((MaxKbText ?? "").Trim(), out var kb) || kb < 5 || kb > 100000)
                {
                    error = "文件大小上限要填 5 以上的 KB 数，例如 200。";
                    return false;
                }
                options.MaxKb = kb;
                if (options.Format == ImageOutputFormat.Same)
                    options.Format = ImageOutputFormat.Jpeg;
            }
            if (!SaveToSource && !string.IsNullOrEmpty(_customFolder) && !Directory.Exists(_customFolder))
            {
                error = "保存位置“" + _customFolder + "”不存在了，请重新选择。";
                return false;
            }
            return true;
        }

        private async Task StartAsync()
        {
            if (!TryOptions(out var options, out var error))
            {
                Notice = error;
                return;
            }
            Notice = null;
            ResultText = null;
            _lastOutput = null;
            var items = Files.ToList();
            foreach (var item in items)
            {
                item.State = PdfFileState.Waiting;
                item.StatusText = "等待中";
                item.Outputs = null;
            }
            _cancel = new CancellationTokenSource();
            var cancel = _cancel.Token;
            IsBusy = true;
            int ok = 0, failed = 0;
            long before = 0, after = 0;
            var stopped = false;
            try
            {
                for (var i = 0; i < items.Count; i++)
                {
                    if (cancel.IsCancellationRequested)
                    {
                        stopped = true;
                        break;
                    }
                    var item = items[i];
                    item.State = PdfFileState.Working;
                    item.StatusText = "正在处理…";
                    ProgressText = "正在处理第 " + (i + 1) + " 张，共 " + items.Count + " 张：" + item.Name;
                    Progress = (double)i / items.Count;
                    var folder = SaveToSource || string.IsNullOrEmpty(_customFolder) ? Path.GetDirectoryName(item.Path) : _customFolder;
                    try
                    {
                        var r = await Task.Run(() => ImageCompressor.Process(item.Path, folder, options));
                        item.Outputs = new List<string> { r.Output };
                        item.State = PdfFileState.Done;
                        var change = r.OriginalBytes > 0 ? (int)Math.Round((1 - (double)r.OutputBytes / r.OriginalBytes) * 100) : 0;
                        item.StatusText = ScanResult.FormatBytes(r.OriginalBytes) + " → " + ScanResult.FormatBytes(r.OutputBytes)
                                          + (change > 0 ? "（小了 " + change + "%）" : change < 0 ? "（比原图大）" : "")
                                          + " · " + r.Width + "×" + r.Height
                                          + (r.OverLimit ? " · 已经尽量小，仍超过上限" : "");
                        before += r.OriginalBytes;
                        after += r.OutputBytes;
                        _lastOutput = r.Output;
                        ok++;
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException))
                    {
                        item.State = PdfFileState.Failed;
                        item.StatusText = ex.Message;
                        failed++;
                    }
                }
            }
            finally
            {
                IsBusy = false;
                _cancel.Dispose();
                _cancel = null;
            }
            foreach (var item in items.Where(i => i.State == PdfFileState.Waiting))
                item.StatusText = "已停止";
            Progress = 1;
            ResultOk = failed == 0 && !stopped && ok > 0;
            var saved = before > after ? "，一共省下 " + ScanResult.FormatBytes(before - after) : "";
            ResultText = stopped ? "已停止。完成了 " + ok + " 张" + saved + "。"
                : failed == 0 ? "全部完成：" + ok + " 张" + saved + "。"
                : "完成 " + ok + " 张，" + failed + " 张没有成功（原因写在后面）。";
            OnPropertyChanged(nameof(HasOutput));
            CommandManager.InvalidateRequerySuggested();
        }

        // ---- 截图示例 ----

        internal void ShowPreview(bool withFiles, bool done = false)
        {
            Files.Clear();
            if (!withFiles)
                return;
            var samples = new[]
            {
                ("IMG_20261201_093012.jpg", "4.8 MB → 612 KB（小了 87%） · 1920×1440"),
                ("IMG_20261201_093045.jpg", "5.1 MB → 655 KB（小了 87%） · 1920×1440"),
                ("截图 2026-12-18.png", "1.2 MB → 248 KB（小了 80%） · 1600×900"),
            };
            foreach (var (name, status) in samples)
            {
                var item = new PdfFileItem(Path.Combine(@"C:\Users\示例\Pictures", name), i => Files.Remove(i), (i, d) => { })
                {
                    State = done ? PdfFileState.Done : PdfFileState.Waiting,
                    StatusText = done ? status : null,
                };
                if (done)
                    item.Outputs = new List<string> { item.Path };
                Files.Add(item);
            }
            ResultOk = true;
            ResultText = done ? "全部完成：3 张，一共省下 9.6 MB。" : null;
            LimitSize = done;
            ResizeIndex = 1;
        }
    }

    /// <summary>几个小工具共用的选文件、选文件夹。</summary>
    internal static class AppFiles
    {
        /// <summary>拖进来的文件夹展开成里面的文件（只看第一层，按名字里的数字顺序排）。</summary>
        public static IEnumerable<string> Expand(IEnumerable<string> paths)
        {
            foreach (var p in paths)
            {
                if (Directory.Exists(p))
                {
                    string[] inner;
                    try
                    {
                        inner = Directory.GetFiles(p);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        continue;
                    }
                    Array.Sort(inner, NaturalCompare);
                    foreach (var f in inner)
                        yield return f;
                }
                else if (File.Exists(p))
                {
                    yield return p;
                }
            }
        }

        public static string PickFolder(string description, string start)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
                   {
                       Description = description,
                       ShowNewFolderButton = true,
                       SelectedPath = start ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                   })
            {
                return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(dialog.SelectedPath) ? dialog.SelectedPath : null;
            }
        }

        /// <summary>文件名里的数字按大小排（图片 2 在图片 10 前面），和资源管理器一样。</summary>
        public static int NaturalCompare(string a, string b) => NativeMethods.StrCmpLogicalW(a, b);

        private static class NativeMethods
        {
            [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
            public static extern int StrCmpLogicalW(string a, string b);
        }
    }
}
