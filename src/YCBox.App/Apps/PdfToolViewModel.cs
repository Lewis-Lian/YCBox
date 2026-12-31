using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Pdf;

namespace YCBox.App.Apps
{
    /// <summary>
    /// PDF 工具窗口：左边功能列表，右边首页（拖放区 + 全部功能）或某项功能的文件列表、选项和“开始”。
    /// 全部在本机处理：合并、拆分、PDF 和图片互转、提取文字用开源库；Office 相关借用本机的 Office / WPS。
    /// </summary>
    public sealed class PdfToolViewModel : ObservableObject
    {
        private static readonly string[] Pdf = { ".pdf" };

        private PdfFunction _current;
        private OfficeInfo _office;
        private bool _isDetecting = true;
        private bool _isBusy;
        private double _progress;
        private string _progressText;
        private string _notice;
        private CancellationTokenSource _cancel;

        private int _imageFormatIndex;
        private int _imageQualityIndex;
        private int _scanQualityIndex;
        private int _pageSizeIndex;
        private int _imagesModeIndex;
        private int _splitModeIndex;
        private string _rangesText = "";
        private string _everyText = "2";
        private string _outputName = "";
        private bool _saveToSource = true;
        private string _customFolder;

        public PdfToolViewModel()
        {
            Functions = new List<PdfFunction>
            {
                new PdfFunction(this, PdfFunctionKind.ToWord, "转为 Word", "PDF 转 Word",
                    "转为可编辑的 Word 文档。", Icons.Word, Pdf, "支持 .pdf 格式", "开始转换"),
                new PdfFunction(this, PdfFunctionKind.ToImages, "转为图片", "PDF 转图片",
                    "每页保存为一张图片。", Icons.Picture, Pdf, "支持 .pdf 格式", "开始转换"),
                new PdfFunction(this, PdfFunctionKind.ToText, "提取文字", "提取 PDF 里的文字",
                    "提取文字为 .txt（不支持扫描件）。", Icons.Text, Pdf, "支持 .pdf 格式", "开始提取"),
                new PdfFunction(this, PdfFunctionKind.ToScanned, "转扫描型 PDF", "转成扫描型 PDF",
                    "每页转为图片，文字不可复制或修改。", Icons.Scan, Pdf, "支持 .pdf 格式", "开始转换"),

                new PdfFunction(this, PdfFunctionKind.WordToPdf, "Word 转 PDF", "Word 转 PDF",
                    "支持 doc、docx、rtf、wps。", Icons.Document,
                    OfficeConverter.Extensions(OfficeKind.Word).ToArray(), "支持 .doc .docx .rtf .wps 等格式", "开始转换", separatorAbove: true),
                new PdfFunction(this, PdfFunctionKind.ExcelToPdf, "Excel 转 PDF", "Excel 转 PDF",
                    "按打印区域导出。", Icons.Sheet,
                    OfficeConverter.Extensions(OfficeKind.Excel).ToArray(), "支持 .xls .xlsx .csv .et 等格式", "开始转换"),
                new PdfFunction(this, PdfFunctionKind.PptToPdf, "PPT 转 PDF", "PPT 转 PDF",
                    "每张幻灯片一页。", Icons.Slides,
                    OfficeConverter.Extensions(OfficeKind.PowerPoint).ToArray(), "支持 .ppt .pptx .dps 等格式", "开始转换"),
                new PdfFunction(this, PdfFunctionKind.ImagesToPdf, "图片转 PDF", "图片转 PDF",
                    "多张图片合成一个 PDF。", Icons.Images,
                    PdfTools.ImageExtensions, "支持 .jpg .png .bmp .gif .tif 格式", "开始转换", orderMatters: true),

                new PdfFunction(this, PdfFunctionKind.Merge, "PDF 合并", "PDF 合并",
                    "多个 PDF 合成一个。", Icons.Merge, Pdf, "支持 .pdf 格式", "开始合并", separatorAbove: true, orderMatters: true),
                new PdfFunction(this, PdfFunctionKind.Split, "PDF 拆分", "PDF 拆分",
                    "按页拆分为多个文件。", Icons.Split, Pdf, "支持 .pdf 格式", "开始拆分"),
            };

            BackHomeCommand = new RelayCommand(_ => Select(null), _ => !IsBusy);
            AddFilesCommand = new RelayCommand(_ => PickFiles(), _ => !IsBusy);
            ClearCommand = new RelayCommand(_ => ClearFiles(), _ => !IsBusy && Current != null && Current.HasFiles);
            StartCommand = new AsyncCommand(StartAsync, () => !IsBusy && Current != null && Current.HasFiles && Current.IsAvailable && !IsDetectingFor(Current));
            StopCommand = new RelayCommand(_ => _cancel?.Cancel(), _ => IsBusy);
            ChooseFolderCommand = new RelayCommand(_ => ChooseFolder(), _ => !IsBusy);
            UseSourceFolderCommand = new RelayCommand(_ => SaveToSource = true, _ => !IsBusy);
            OpenOutputCommand = new RelayCommand(_ => Shell.Reveal(Current?.LastOutput), _ => !string.IsNullOrEmpty(Current?.LastOutput));
            DismissNoticeCommand = new RelayCommand(_ => Notice = null);
            InitDownload();

            foreach (var f in Functions.Where(NeedsOffice))
                f.EngineText = "正在检查 Office…";
            foreach (var f in Functions.Where(f => !NeedsOffice(f)))
                f.EngineText = null;
        }

        /// <summary>开窗口后在后台看本机装了哪些 Office（读注册表，很快）。</summary>
        internal async void DetectOffice()
        {
            OfficeInfo info;
            try
            {
                info = await Task.Run(() => OfficeConverter.Detect());
            }
            catch (Exception)
            {
                info = new OfficeInfo();
            }
            ApplyOffice(info);
        }

        internal void ApplyOffice(OfficeInfo info)
        {
            _office = info;
            _isDetecting = false;
            foreach (var f in Functions)
            {
                switch (f.Kind)
                {
                    case PdfFunctionKind.ToWord:
                        f.IsAvailable = info.CanPdfToWord;
                        f.EngineText = info.CanPdfToWordWithWord ? "使用 Microsoft Word 转换，复杂排版可能有偏差。"
                            : info.HasLibreOffice ? "使用 LibreOffice 转换，排版可能有较大偏差。"
                            : null;
                        f.UnavailableText = (info.TakenByWps
                            ? "Word 的接口被 WPS 占用。请在 WPS 配置工具的“高级”中取消“兼容第三方系统和软件”。"
                            : info.HasWord
                            ? "需要 Word 2013 或更新版本。"
                            : "需要 Microsoft Word 2013 或更新版本。")
                            + (LibreOfficeConverter.CanDownload ? "也可以下载 LibreOffice（" + LibreOfficeConverter.SizeText + "），但排版效果一般。" : "");
                        f.CanDownloadLibreOffice = !f.IsAvailable && LibreOfficeConverter.CanDownload;
                        break;
                    case PdfFunctionKind.WordToPdf:
                        SetOffice(f, info, OfficeKind.Word, "Word 或 WPS 文字");
                        break;
                    case PdfFunctionKind.ExcelToPdf:
                        SetOffice(f, info, OfficeKind.Excel, "Excel 或 WPS 表格");
                        break;
                    case PdfFunctionKind.PptToPdf:
                        SetOffice(f, info, OfficeKind.PowerPoint, "PowerPoint 或 WPS 演示");
                        break;
                }
            }
            CommandManager.InvalidateRequerySuggested();
        }

        private static void SetOffice(PdfFunction f, OfficeInfo info, OfficeKind kind, string needs)
        {
            var engine = info.EngineName(kind);
            f.IsAvailable = engine != null;
            f.EngineText = engine == null ? null : "使用 " + engine + " 转换。";
            f.UnavailableText = LibreOfficeConverter.CanDownload
                ? "需要安装 " + needs + "，或下载免费的 LibreOffice（" + LibreOfficeConverter.SizeText + "）。"
                : "需要安装 " + needs + "。";
            f.CanDownloadLibreOffice = !f.IsAvailable && LibreOfficeConverter.CanDownload;
        }

        private static bool NeedsOffice(PdfFunction f) =>
            f.Kind == PdfFunctionKind.ToWord || f.Kind == PdfFunctionKind.WordToPdf || f.Kind == PdfFunctionKind.ExcelToPdf || f.Kind == PdfFunctionKind.PptToPdf;

        private bool IsDetectingFor(PdfFunction f) => _isDetecting && NeedsOffice(f);

        public List<PdfFunction> Functions { get; }

        // ================= 当前页面 =================

        /// <summary>当前功能；null 是首页。</summary>
        public PdfFunction Current
        {
            get => _current;
            private set
            {
                var old = _current;
                if (!SetProperty(ref _current, value))
                    return;
                old?.RaiseCurrent();
                value?.RaiseCurrent();
                OnPropertyChanged(nameof(IsHome));
                OnPropertyChanged(nameof(IsFunction));
                OnPropertyChanged(nameof(OrderHint));
                RaiseOptions();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsHome
        {
            get => Current == null;
            set
            {
                if (value)
                    Select(null);
            }
        }

        public bool IsFunction => Current != null;

        /// <summary>文件列表上方的提示：合并、图片转 PDF 按列表顺序来。</summary>
        public string OrderHint => Current?.OrderMatters == true ? " · 按列表顺序处理" : "";

        internal void Select(PdfFunction function)
        {
            if (IsBusy)
            {
                // 正在处理时不换页（RadioButton 已经被点亮了，刷新回来）
                foreach (var f in Functions)
                    f.RaiseCurrent();
                OnPropertyChanged(nameof(IsHome));
                return;
            }
            Notice = null;
            Current = function;
        }

        // ================= 加文件 =================

        // ================= 下载 LibreOffice =================

        private bool _isDownloadingLibreOffice;
        private int _libreOfficePercent;
        private string _libreOfficeStatus;
        private CancellationTokenSource _download;

        public AsyncCommand DownloadLibreOfficeCommand { get; private set; }
        public ICommand CancelDownloadCommand { get; private set; }

        public bool IsDownloadingLibreOffice
        {
            get => _isDownloadingLibreOffice;
            private set
            {
                if (SetProperty(ref _isDownloadingLibreOffice, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        public int LibreOfficePercent
        {
            get => _libreOfficePercent;
            private set => SetProperty(ref _libreOfficePercent, value);
        }

        /// <summary>下载进度或失败原因。</summary>
        public string LibreOfficeStatus
        {
            get => _libreOfficeStatus;
            private set => SetProperty(ref _libreOfficeStatus, value);
        }

        private void InitDownload()
        {
            DownloadLibreOfficeCommand = new AsyncCommand(DownloadLibreOfficeAsync, () => !IsDownloadingLibreOffice && !IsBusy);
            CancelDownloadCommand = new RelayCommand(_ => _download?.Cancel(), _ => IsDownloadingLibreOffice);
        }

        private async Task DownloadLibreOfficeAsync()
        {
            IsDownloadingLibreOffice = true;
            LibreOfficePercent = 0;
            LibreOfficeStatus = "正在下载 LibreOffice…";
            _download = new CancellationTokenSource();
            var progress = new Progress<int>(p =>
            {
                LibreOfficePercent = p;
                LibreOfficeStatus = p >= 99 ? "正在解压，需要一两分钟…" : "正在下载 LibreOffice… " + p + "%";
            });
            try
            {
                await YCBox.Core.Tools.ToolCatalog.LibreOffice.DownloadAsync(progress, _download.Token);
                LibreOfficeStatus = null;
                DetectOffice();
            }
            catch (OperationCanceledException)
            {
                LibreOfficeStatus = "已取消下载。";
            }
            catch (Exception ex)
            {
                LibreOfficeStatus = "下载失败：" + ex.Message;
            }
            finally
            {
                IsDownloadingLibreOffice = false;
                _download.Dispose();
                _download = null;
            }
        }

        /// <summary>关窗口时停止下载。</summary>
        internal void CancelDownload() => _download?.Cancel();

        public ICommand BackHomeCommand { get; }
        public ICommand AddFilesCommand { get; }
        public ICommand ClearCommand { get; }
        public ICommand DismissNoticeCommand { get; }

        /// <summary>拖放区上方的提示（跳过了不支持的文件等）。</summary>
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

        private void PickFiles()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Multiselect = true,
                Title = Current == null ? "选择文件" : "选择文件：" + Current.Title,
                Filter = Current?.DialogFilter ?? HomeFilter(),
            };
            if (dialog.ShowDialog() == true)
                Drop(dialog.FileNames);
        }

        private string HomeFilter()
        {
            var all = Functions.SelectMany(f => f.Accepts).Distinct().Select(e => "*" + e);
            return "支持的文件|" + string.Join(";", all) + "|PDF 文件|*.pdf|所有文件|*.*";
        }

        /// <summary>拖进来或选好的文件。在首页时按第一个文件的类型自动选功能（像 WPS 一样）。</summary>
        public void Drop(IEnumerable<string> paths)
        {
            if (IsBusy)
                return;
            var files = Expand(paths).ToList();
            if (files.Count == 0)
                return;
            if (Current == null)
            {
                var target = Guess(files);
                if (target == null)
                {
                    Notice = "不支持这些文件。";
                    return;
                }
                Current = target;
            }
            AddFiles(files);
        }

        /// <summary>拖进来的文件夹展开成里面的文件（只看第一层）。</summary>
        private static IEnumerable<string> Expand(IEnumerable<string> paths)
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

        private PdfFunction Guess(List<string> files)
        {
            var first = files.FirstOrDefault(f => Functions.Any(fn => fn.Accept(f)));
            if (first == null)
                return null;
            var ext = Path.GetExtension(first).ToLowerInvariant();
            if (ext == ".pdf")
            {
                // 拖进来几个 PDF：多半是要合并；一个 PDF：转 Word（没有 Word 时转图片）
                if (files.Count(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) > 1)
                    return Find(PdfFunctionKind.Merge);
                var word = Find(PdfFunctionKind.ToWord);
                return word.IsAvailable || _isDetecting ? word : Find(PdfFunctionKind.ToImages);
            }
            if (PdfTools.ImageExtensions.Contains(ext))
                return Find(PdfFunctionKind.ImagesToPdf);
            switch (OfficeConverter.KindOf(first))
            {
                case OfficeKind.Word: return Find(PdfFunctionKind.WordToPdf);
                case OfficeKind.Excel: return Find(PdfFunctionKind.ExcelToPdf);
                case OfficeKind.PowerPoint: return Find(PdfFunctionKind.PptToPdf);
            }
            return null;
        }

        internal PdfFunction Find(PdfFunctionKind kind) => Functions.First(f => f.Kind == kind);

        private void AddFiles(IEnumerable<string> paths)
        {
            var f = Current;
            var skipped = 0;
            var duplicate = 0;
            var added = new List<PdfFileItem>();
            foreach (var path in paths)
            {
                if (!f.Accept(path))
                {
                    skipped++;
                    continue;
                }
                if (f.Files.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)))
                {
                    duplicate++;
                    continue;
                }
                var item = new PdfFileItem(path, Remove, Move);
                f.Files.Add(item);
                added.Add(item);
            }
            f.ResultText = null;
            var notes = new List<string>();
            if (skipped > 0)
                notes.Add("已跳过 " + skipped + " 个不是" + f.AcceptText.Replace("支持 ", "").Replace(" 格式", "").Replace(" 等", "") + "的文件");
            if (duplicate > 0)
                notes.Add(duplicate + " 个文件已在列表中");
            Notice = notes.Count == 0 ? null : string.Join("；", notes) + "。";
            CountPagesAsync(added);
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>后台读出 PDF 的页数，显示在文件名下面（拆分时要用）。</summary>
        private static async void CountPagesAsync(List<PdfFileItem> items)
        {
            var pdfs = items.Where(i => i.Path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToList();
            if (pdfs.Count == 0)
                return;
            var ui = SynchronizationContext.Current;
            void Counted(int index, int pages, string error)
            {
                ui.Post(_ =>
                {
                    var item = pdfs[index];
                    if (error == null)
                    {
                        item.PageCount = pages;
                        item.PagesText = pages + " 页";
                    }
                    else
                    {
                        item.PagesText = error.Contains("打开密码") ? "有密码" : "读不了";
                    }
                }, null);
            }
            await Task.Run(() => PdfWorker.CountPages(pdfs.Select(i => i.Path).ToList(), Counted));
        }

        private void Remove(PdfFileItem item)
        {
            Current?.Files.Remove(item);
            CommandManager.InvalidateRequerySuggested();
        }

        private void Move(PdfFileItem item, int delta)
        {
            var files = Current?.Files;
            if (files == null)
                return;
            var i = files.IndexOf(item);
            var j = i + delta;
            if (i < 0 || j < 0 || j >= files.Count)
                return;
            files.Move(i, j);
        }

        private void ClearFiles()
        {
            Current?.Files.Clear();
            if (Current != null)
                Current.ResultText = null;
            Notice = null;
        }

        /// <summary>文件名里的数字按大小排（图片 2 在图片 10 前面）。</summary>
        private static int NaturalCompare(string a, string b) => NativeSort.StrCmpLogicalW(a, b);

        private static class NativeSort
        {
            [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
            public static extern int StrCmpLogicalW(string a, string b);
        }

        // ================= 选项 =================

        public IReadOnlyList<string> ImageFormats { get; } = new[] { "PNG（清晰，文件较大）", "JPG（文件较小）" };
        public IReadOnlyList<string> ImageQualities { get; } = new[] { "标准（150 dpi）", "高清（300 dpi）", "小图（96 dpi）" };
        public IReadOnlyList<string> ScanQualities { get; } = new[] { "标准（150 dpi，文件较小）", "清晰（200 dpi）", "高清（300 dpi，文件较大）" };
        public IReadOnlyList<string> PageSizes { get; } = new[] { "A4 纸（横图自动横放）", "和图片一样大" };
        public IReadOnlyList<string> ImagesModes { get; } = new[] { "全部合成一个 PDF", "每张图片单独一个 PDF" };
        public IReadOnlyList<string> SplitModes { get; } = new[] { "每页拆成一个文件", "按页码范围拆", "每隔几页拆成一份" };

        private static readonly int[] ImageDpi = { 150, 300, 96 };
        private static readonly int[] ScanDpi = { 150, 200, 300 };

        public int ImageFormatIndex { get => _imageFormatIndex; set => SetProperty(ref _imageFormatIndex, value); }
        public int ImageQualityIndex { get => _imageQualityIndex; set => SetProperty(ref _imageQualityIndex, value); }
        public int ScanQualityIndex { get => _scanQualityIndex; set => SetProperty(ref _scanQualityIndex, value); }
        public int PageSizeIndex { get => _pageSizeIndex; set => SetProperty(ref _pageSizeIndex, value); }

        public int ImagesModeIndex
        {
            get => _imagesModeIndex;
            set
            {
                if (SetProperty(ref _imagesModeIndex, value))
                    RaiseOptions();
            }
        }

        public int SplitModeIndex
        {
            get => _splitModeIndex;
            set
            {
                if (SetProperty(ref _splitModeIndex, value))
                    RaiseOptions();
            }
        }

        /// <summary>按页码范围拆：“1-3, 5, 8-”。</summary>
        public string RangesText { get => _rangesText; set => SetProperty(ref _rangesText, value); }

        /// <summary>每隔几页拆一份。</summary>
        public string EveryText { get => _everyText; set => SetProperty(ref _everyText, value); }

        /// <summary>合并结果的文件名（不填就用第一个文件的名字）。</summary>
        public string OutputName { get => _outputName; set => SetProperty(ref _outputName, value); }

        private PdfFunctionKind? Kind => Current?.Kind;
        public bool ShowImageOptions => Kind == PdfFunctionKind.ToImages;
        public bool ShowScanOptions => Kind == PdfFunctionKind.ToScanned;
        public bool ShowImagesToPdfOptions => Kind == PdfFunctionKind.ImagesToPdf;
        public bool ShowSplitOptions => Kind == PdfFunctionKind.Split;
        public bool ShowRanges => Kind == PdfFunctionKind.Split && SplitModeIndex == 1;
        public bool ShowEvery => Kind == PdfFunctionKind.Split && SplitModeIndex == 2;
        public bool ShowOutputName => Kind == PdfFunctionKind.Merge || (Kind == PdfFunctionKind.ImagesToPdf && ImagesModeIndex == 0);
        public bool HasOptions => ShowImageOptions || ShowScanOptions || ShowImagesToPdfOptions || ShowSplitOptions || ShowOutputName;

        public string OutputNameHint => Kind == PdfFunctionKind.Merge ? "默认：合并_第一个文件名" : "默认：第一张图片的名字";

        private void RaiseOptions()
        {
            foreach (var name in new[]
                     {
                         nameof(ShowImageOptions), nameof(ShowScanOptions), nameof(ShowImagesToPdfOptions), nameof(ShowSplitOptions),
                         nameof(ShowRanges), nameof(ShowEvery), nameof(ShowOutputName), nameof(HasOptions), nameof(OutputNameHint),
                     })
                OnPropertyChanged(name);
        }

        // ================= 保存位置 =================

        public ICommand ChooseFolderCommand { get; }
        public ICommand UseSourceFolderCommand { get; }

        /// <summary>保存到原文件所在的文件夹（默认）。</summary>
        public bool SaveToSource
        {
            get => _saveToSource;
            set
            {
                if (SetProperty(ref _saveToSource, value))
                    OnPropertyChanged(nameof(OutputText));
            }
        }

        public string OutputText => SaveToSource || string.IsNullOrEmpty(_customFolder) ? "原文件夹" : _customFolder;

        private void ChooseFolder()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
                   {
                       Description = "选择保存位置",
                       ShowNewFolderButton = true,
                       SelectedPath = _customFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                   })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrEmpty(dialog.SelectedPath))
                    return;
                _customFolder = dialog.SelectedPath;
                _saveToSource = false;
                OnPropertyChanged(nameof(SaveToSource));
                OnPropertyChanged(nameof(OutputText));
            }
        }

        private string FolderFor(string source) =>
            SaveToSource || string.IsNullOrEmpty(_customFolder) ? Path.GetDirectoryName(source) : _customFolder;

        // ================= 处理 =================

        public AsyncCommand StartCommand { get; }
        public ICommand StopCommand { get; }
        public ICommand OpenOutputCommand { get; }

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

        /// <summary>总进度 0–1。</summary>
        public double Progress
        {
            get => _progress;
            private set => SetProperty(ref _progress, value);
        }

        public string ProgressText
        {
            get => _progressText;
            private set => SetProperty(ref _progressText, value);
        }

        /// <summary>窗口关掉时停下正在做的事。</summary>
        internal void CancelWork() => _cancel?.Cancel();

        private async Task StartAsync()
        {
            var f = Current;
            if (f == null || f.Files.Count == 0)
                return;
            if (f.Kind == PdfFunctionKind.Merge && f.Files.Count < 2)
            {
                Notice = "至少需要两个 PDF。";
                return;
            }
            if (!ValidateOptions(f, out var optionError))
            {
                Notice = optionError;
                return;
            }

            Notice = null;
            f.ResultText = null;
            f.LastOutput = null;
            var items = f.Files.ToList();
            foreach (var item in items)
            {
                item.State = PdfFileState.Waiting;
                item.StatusText = "等待中";
                item.Outputs = null;
            }

            _cancel = new CancellationTokenSource();
            var cancel = _cancel.Token;
            IsBusy = true;
            Progress = 0;
            ProgressText = "正在准备…";
            var ok = 0;
            var failed = 0;
            var cancelled = false;
            try
            {
                if (f.Kind == PdfFunctionKind.Merge || (f.Kind == PdfFunctionKind.ImagesToPdf && ImagesModeIndex == 0))
                {
                    var result = await RunCombinedAsync(f, items, cancel);
                    if (result)
                        ok = items.Count;
                    else
                        failed = items.Count;
                }
                else
                {
                    for (var i = 0; i < items.Count; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (await RunOneAsync(f, items[i], i, items.Count, cancel))
                            ok++;
                        else
                            failed++;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                foreach (var item in items.Where(i => i.State == PdfFileState.Waiting || i.State == PdfFileState.Working))
                {
                    item.State = PdfFileState.Waiting;
                    item.StatusText = "已停止";
                }
            }
            finally
            {
                IsBusy = false;
                _cancel.Dispose();
                _cancel = null;
            }

            Progress = 1;
            f.LastOutput = items.Where(i => i.HasOutputs).Select(i => i.Outputs[0]).LastOrDefault();
            f.ResultOk = failed == 0 && !cancelled && ok > 0;
            if (cancelled)
                f.ResultText = ok > 0 ? "已停止，完成 " + ok + " 个文件。" : "已停止。";
            else if (failed == 0)
                f.ResultText = DoneText(f, ok);
            else if (ok == 0)
                f.ResultText = "失败，原因见文件列表。";
            else
                f.ResultText = "完成 " + ok + " 个，" + failed + " 个失败。";
            CommandManager.InvalidateRequerySuggested();
        }

        private static string DoneText(PdfFunction f, int count)
        {
            switch (f.Kind)
            {
                case PdfFunctionKind.Merge: return "已合并 " + count + " 个文件。";
                case PdfFunctionKind.Split: return "拆分完成。";
                case PdfFunctionKind.ToImages: return "转换完成。";
                default: return "完成：" + count + " 个文件。";
            }
        }

        private bool ValidateOptions(PdfFunction f, out string error)
        {
            error = null;
            if (f.Kind == PdfFunctionKind.Split && SplitModeIndex == 2)
            {
                if (!int.TryParse((EveryText ?? "").Trim(), out var n) || n < 1 || n > 10000)
                {
                    error = "“每份页数”请填正整数。";
                    return false;
                }
            }
            if (f.Kind == PdfFunctionKind.Split && SplitModeIndex == 1 && string.IsNullOrWhiteSpace(RangesText))
            {
                error = "请填写页码，例如 1-3, 5, 8-。";
                return false;
            }
            if (!SaveToSource && !string.IsNullOrEmpty(_customFolder) && !Directory.Exists(_customFolder))
            {
                error = "保存位置“" + _customFolder + "”不存在，请重新选择。";
                return false;
            }
            return true;
        }

        /// <summary>一个输入对应一份结果：逐个处理，单个失败不影响后面的。</summary>
        private async Task<bool> RunOneAsync(PdfFunction f, PdfFileItem item, int index, int total, CancellationToken cancel)
        {
            item.State = PdfFileState.Working;
            item.StatusText = "正在处理…";
            ProgressText = "正在处理第 " + (index + 1) + " 个，共 " + total + " 个：" + item.Name;
            Progress = (double)index / total;

            var ui = SynchronizationContext.Current;
            void Pages(int done, int count)
            {
                ui.Post(_ =>
                {
                    item.StatusText = "第 " + done + "/" + count + " 页";
                    Progress = (index + (double)done / Math.Max(1, count)) / total;
                }, null);
            }

            var folder = FolderFor(item.Path);
            var name = Path.GetFileNameWithoutExtension(item.Path);
            var imageFormat = ImageFormatIndex == 1 ? PageImageFormat.Jpeg : PageImageFormat.Png;
            var imageDpi = ImageDpi[Math.Max(0, Math.Min(ImageDpi.Length - 1, ImageQualityIndex))];
            var scanDpi = ScanDpi[Math.Max(0, Math.Min(ScanDpi.Length - 1, ScanQualityIndex))];
            var pageSize = PageSizeIndex == 1 ? ImagePageSize.SameAsImage : ImagePageSize.A4;
            var splitMode = SplitModeIndex;
            var rangesText = RangesText;
            int.TryParse((EveryText ?? "").Trim(), out var every);
            var office = _office ?? new OfficeInfo();

            try
            {
                var outputs = await Task.Run(() =>
                {
                    switch (f.Kind)
                    {
                        case PdfFunctionKind.ToWord:
                        {
                            var output = OutputPaths.UniqueFile(folder, name, ".docx");
                            OfficeConverter.PdfToWord(office, item.Path, output, cancel);
                            return new List<string> { output };
                        }
                        case PdfFunctionKind.ToImages:
                        {
                            var dir = OutputPaths.UniqueFolder(folder, name + "_图片");
                            return PdfWorker.ToImages(item.Path, dir, imageFormat, imageDpi, Pages, cancel);
                        }
                        case PdfFunctionKind.ToText:
                        {
                            var output = OutputPaths.UniqueFile(folder, name, ".txt");
                            var chars = PdfWorker.ToText(item.Path, output, Pages, cancel);
                            if (chars == 0)
                            {
                                File.Delete(output);
                                throw new PdfToolException("没有文字，可能是扫描件。");
                            }
                            return new List<string> { output };
                        }
                        case PdfFunctionKind.ToScanned:
                        {
                            var output = OutputPaths.UniqueFile(folder, name + "_扫描版", ".pdf");
                            PdfWorker.ToScanned(item.Path, output, scanDpi, Pages, cancel);
                            return new List<string> { output };
                        }
                        case PdfFunctionKind.WordToPdf:
                        case PdfFunctionKind.ExcelToPdf:
                        case PdfFunctionKind.PptToPdf:
                        {
                            var output = OutputPaths.UniqueFile(folder, name, ".pdf");
                            OfficeConverter.ToPdf(office, item.Path, output, cancel);
                            return new List<string> { output };
                        }
                        case PdfFunctionKind.ImagesToPdf:
                        {
                            var output = OutputPaths.UniqueFile(folder, name, ".pdf");
                            PdfWorker.ImagesToPdf(new[] { item.Path }, output, pageSize, null, cancel);
                            return new List<string> { output };
                        }
                        case PdfFunctionKind.Split:
                        {
                            var pages = PdfWorker.CountPages(item.Path, cancel);
                            List<PageRange> ranges;
                            if (splitMode == 1)
                            {
                                if (!PageRanges.TryParse(rangesText, pages, out ranges, out var error))
                                    throw new PdfToolException(error);
                            }
                            else
                            {
                                ranges = PageRanges.Every(splitMode == 2 ? every : 1, pages);
                            }
                            var dir = OutputPaths.UniqueFolder(folder, name + "_拆分");
                            Directory.CreateDirectory(dir);
                            var parts = PdfWorker.Split(item.Path, ranges, dir, r => Pages(r + 1, ranges.Count), cancel);
                            return parts;
                        }
                        default:
                            throw new PdfToolException("不支持的功能。");
                    }
                }, cancel);
                item.Outputs = outputs;
                item.State = PdfFileState.Done;
                item.StatusText = DoneStatus(f.Kind, outputs);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                item.State = PdfFileState.Failed;
                item.StatusText = ex is PdfToolException ? ex.Message : "失败：" + ex.Message;
                return false;
            }
        }

        private static string DoneStatus(PdfFunctionKind kind, List<string> outputs)
        {
            switch (kind)
            {
                case PdfFunctionKind.Split: return "拆成了 " + outputs.Count + " 个文件";
                case PdfFunctionKind.ToImages: return "已转成图片";
                default: return "已完成 → " + Path.GetFileName(outputs[0]);
            }
        }

        /// <summary>几个输入合成一个结果（合并、图片合成一个 PDF）。</summary>
        private async Task<bool> RunCombinedAsync(PdfFunction f, List<PdfFileItem> items, CancellationToken cancel)
        {
            foreach (var item in items)
            {
                item.State = PdfFileState.Working;
                item.StatusText = "等待中";
            }
            ProgressText = f.Kind == PdfFunctionKind.Merge ? "正在合并 " + items.Count + " 个文件…" : "正在把 " + items.Count + " 张图片合成 PDF…";

            var first = items[0].Path;
            var folder = FolderFor(first);
            var baseName = string.IsNullOrWhiteSpace(OutputName)
                ? (f.Kind == PdfFunctionKind.Merge ? "合并_" : "") + Path.GetFileNameWithoutExtension(first)
                : OutputName.Trim();
            if (baseName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                baseName = baseName.Substring(0, baseName.Length - 4);
            var output = OutputPaths.UniqueFile(folder, baseName, ".pdf");
            var paths = items.Select(i => i.Path).ToList();
            var pageSize = PageSizeIndex == 1 ? ImagePageSize.SameAsImage : ImagePageSize.A4;

            var ui = SynchronizationContext.Current;
            void Done(int i)
            {
                ui.Post(_ =>
                {
                    items[i].StatusText = "已加入";
                    Progress = (i + 1.0) / items.Count;
                }, null);
            }

            try
            {
                await Task.Run(() =>
                {
                    if (f.Kind == PdfFunctionKind.Merge)
                        PdfWorker.Merge(paths, output, Done, cancel);
                    else
                        PdfWorker.ImagesToPdf(paths, output, pageSize, Done, cancel);
                }, cancel);
                var list = new List<string> { output };
                foreach (var item in items)
                {
                    item.State = PdfFileState.Done;
                    item.StatusText = "已完成";
                    item.Outputs = list;
                }
                items[0].StatusText = "已完成 → " + Path.GetFileName(output);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var message = ex is PdfToolException ? ex.Message : "失败：" + ex.Message;
                // 出错的是哪个文件（消息里带了文件名）就标在哪一行，其余标“没有合成”
                var culprit = items.FirstOrDefault(i => message.Contains(i.Name));
                foreach (var item in items)
                {
                    item.State = PdfFileState.Failed;
                    item.StatusText = ReferenceEquals(item, culprit) || culprit == null && ReferenceEquals(item, items[0]) ? message : "没有合成";
                }
                return false;
            }
        }

        // ================= 截图示例 =================

        /// <summary>截图模式：摆出示例文件和状态（文件是虚构的，不处理）。</summary>
        internal void ShowPreview(PdfFunctionKind? kind, OfficeInfo office, IEnumerable<(string name, string meta, PdfFileState state, string status)> files = null,
            string result = null, bool resultOk = true, double? progress = null, string notice = null)
        {
            ApplyOffice(office);
            Current = kind == null ? null : Find(kind.Value);
            Notice = notice;
            if (Current == null)
                return;
            Current.Files.Clear();
            foreach (var (name, meta, state, status) in files ?? Enumerable.Empty<(string, string, PdfFileState, string)>())
            {
                var item = new PdfFileItem(Path.Combine(@"C:\Users\示例\Documents", name), Remove, Move)
                {
                    State = state,
                    StatusText = status,
                    PagesText = meta,
                };
                if (state == PdfFileState.Done)
                    item.Outputs = new List<string> { item.Path };
                Current.Files.Add(item);
            }
            Current.ResultText = result;
            Current.ResultOk = resultOk;
            IsBusy = progress != null;
            Progress = progress ?? 0;
            ProgressText = progress == null ? null : "正在处理第 2 个，共 3 个：季度报告.pdf";
        }
    }
}
