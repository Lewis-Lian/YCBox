using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>“办公应用”页上的一张卡片。</summary>
    public sealed class MyAppItem
    {
        public MyAppItem(string key, string name, string summary, string[] tags, string icon, Func<Window> create, string keywords = "")
        {
            Key = key;
            Name = name;
            Summary = summary;
            Tags = tags;
            Icon = icon;
            Keywords = keywords;
            OpenCommand = new RelayCommand(_ => AppWindows.Show(key, create));
        }

        public string Key { get; }
        public string Name { get; }

        /// <summary>一句话说明。</summary>
        public string Summary { get; }

        /// <summary>能做哪些事（灰色小标签）。</summary>
        public IReadOnlyList<string> Tags { get; }

        public string Icon { get; }

        /// <summary>搜索时额外匹配的词（不显示）。</summary>
        internal string Keywords { get; }

        public ICommand OpenCommand { get; }

        internal bool Matches(string query) => MyAppsViewModel.Contains(query, Name, Summary, Keywords) || Tags.Any(t => MyAppsViewModel.Contains(query, t));
    }

    /// <summary>PDF 卡片上的常用功能：点一下打开 PDF 工具并直接进入这个功能。</summary>
    public sealed class PdfShortcut
    {
        internal PdfShortcut(string name, string icon, PdfFunctionKind kind, string keywords = "")
        {
            Name = name;
            Icon = icon;
            Kind = kind;
            Keywords = keywords;
            OpenCommand = new RelayCommand(_ => MyAppsViewModel.OpenPdf(kind));
        }

        public string Name { get; }
        public string Icon { get; }
        internal PdfFunctionKind Kind { get; }
        internal string Keywords { get; }
        public ICommand OpenCommand { get; }
    }

    /// <summary>一组卡片（图片、文件与效率）。图标颜色按组区分。</summary>
    public sealed class MyAppGroup : ObservableObject
    {
        private IReadOnlyList<MyAppItem> _visible;

        internal MyAppGroup(string title, Color fore, Color back, params MyAppItem[] items)
        {
            Title = title;
            IconBrush = Freeze(new SolidColorBrush(fore));
            IconBackBrush = Freeze(new SolidColorBrush(back));
            All = items;
            _visible = items;
        }

        public string Title { get; }
        public Brush IconBrush { get; }
        public Brush IconBackBrush { get; }
        internal IReadOnlyList<MyAppItem> All { get; }

        public IReadOnlyList<MyAppItem> Items
        {
            get => _visible;
            private set
            {
                if (SetProperty(ref _visible, value))
                {
                    OnPropertyChanged(nameof(CountText));
                    OnPropertyChanged(nameof(HasItems));
                }
            }
        }

        public string CountText => Items.Count + " 个工具";
        public bool HasItems => Items.Count > 0;

        internal void Filter(string query) => Items = string.IsNullOrEmpty(query) ? All : All.Where(i => i.Matches(query)).ToList();

        internal static Brush Freeze(Brush brush)
        {
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>“办公应用”页：PDF 工具放在最上面（带常用功能入口），其他工具按类别分组，点开都是独立窗口。</summary>
    public sealed class MyAppsViewModel : ObservableObject
    {
        private const string PdfKeywords = "PDF 转换 合并 拆分 Word Excel PPT 图片 扫描 文字 文档";
        private string _searchText = "";
        private IReadOnlyList<PdfShortcut> _shortcuts;
        private bool _showPdf = true;

        public MyAppsViewModel()
        {
            AllShortcuts = new[]
            {
                new PdfShortcut("PDF 转 Word", Icons.Word, PdfFunctionKind.ToWord, "docx doc"),
                new PdfShortcut("Word 转 PDF", Icons.Document, PdfFunctionKind.WordToPdf, "docx doc"),
                new PdfShortcut("Excel 转 PDF", Icons.Sheet, PdfFunctionKind.ExcelToPdf, "xlsx xls 表格"),
                new PdfShortcut("PDF 转图片", Icons.Picture, PdfFunctionKind.ToImages, "jpg png"),
                new PdfShortcut("合并 PDF", Icons.Merge, PdfFunctionKind.Merge),
                new PdfShortcut("拆分 PDF", Icons.Split, PdfFunctionKind.Split),
                new PdfShortcut("提取文字", Icons.Text, PdfFunctionKind.ToText, "txt"),
            };
            _shortcuts = AllShortcuts;
            OpenPdfCommand = new RelayCommand(_ => OpenPdf(null));
            ClearSearchCommand = new RelayCommand(_ => SearchText = "");

            Groups = new[]
            {
                new MyAppGroup("图片", Color.FromRgb(0x0B, 0x6E, 0x5F), Color.FromRgb(0xDD, 0xF3, 0xEE),
                    new MyAppItem("idphoto", "证件照", "换底色，裁成标准尺寸。", new[] { "一寸", "二寸", "身份证", "6 寸排版" },
                        Icons.IdPhoto, () => new IdPhotoWindow(), "照片 换底 背景 驾驶证"),
                    new MyAppItem("image", "图片压缩", "压缩、缩放、转换格式。", new[] { "批量", "格式互转", "限制大小" },
                        Icons.Compress, () => new ImageToolWindow(), "jpg png webp 缩小 尺寸"),
                    new MyAppItem("ocr", "图片转文字", "识别图片里的文字。", new[] { "粘贴截图", "中英文", "Win10+" },
                        Icons.Ocr, () => new OcrWindow(), "OCR 识别 截图 提取")),
                new MyAppGroup("文件与效率", Color.FromRgb(0x5B, 0x3F, 0xB0), Color.FromRgb(0xEC, 0xE6, 0xFA),
                    new MyAppItem("rename", "批量重命名", "批量改名，可预览、可撤销。", new[] { "替换", "编号", "日期" },
                        Icons.Rename, () => new RenameWindow(), "改名 文件名 前缀 后缀"),
                    new MyAppItem("qr", "二维码生成", "文字、网址、Wi-Fi 生成二维码。", new[] { "实时预览", "Wi-Fi", "保存图片" },
                        Icons.Qr, () => new QrCodeWindow(), "QR 网址 链接")),
            };
        }

        /// <summary>PDF 卡片的图标颜色。</summary>
        public Brush PdfIconBrush { get; } = MyAppGroup.Freeze(new SolidColorBrush(Color.FromRgb(0xB5, 0x30, 0x0B)));
        public Brush PdfIconBackBrush { get; } = MyAppGroup.Freeze(new SolidColorBrush(Color.FromRgb(0xFD, 0xE8, 0xE1)));
        public string PdfIcon => Icons.PdfApp;

        private static int PdfFunctionCount => Enum.GetValues(typeof(PdfFunctionKind)).Length;

        /// <summary>分组标题旁的小字和卡片右下角的链接。</summary>
        public string PdfCountText => "1 个工具 · " + PdfFunctionCount + " 项功能";
        public string AllPdfText => "全部 " + PdfFunctionCount + " 项 →";

        internal IReadOnlyList<PdfShortcut> AllShortcuts { get; }

        public IReadOnlyList<PdfShortcut> Shortcuts
        {
            get => _shortcuts;
            private set => SetProperty(ref _shortcuts, value);
        }

        public IReadOnlyList<MyAppGroup> Groups { get; }

        public ICommand OpenPdfCommand { get; }
        public ICommand ClearSearchCommand { get; }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value ?? ""))
                    ApplyFilter();
            }
        }

        public bool ShowPdf
        {
            get => _showPdf;
            private set => SetProperty(ref _showPdf, value);
        }

        public bool HasNoResult => !ShowPdf && Groups.All(g => !g.HasItems);

        public string NoResultText => "没有找到“" + SearchText.Trim() + "”相关的工具。";

        private void ApplyFilter()
        {
            var q = SearchText.Trim();
            foreach (var g in Groups)
                g.Filter(q);
            if (q.Length == 0)
            {
                Shortcuts = AllShortcuts;
                ShowPdf = true;
            }
            else
            {
                var hits = AllShortcuts.Where(s => Contains(q, s.Name, s.Keywords)).ToList();
                // 搜到某个功能时只留匹配的功能；搜“PDF”“转换”这类总称时卡片和常用功能都留着
                ShowPdf = hits.Count > 0 || Contains(q, "PDF 工具", PdfKeywords);
                Shortcuts = hits.Count > 0 ? hits : AllShortcuts;
            }
            OnPropertyChanged(nameof(HasNoResult));
            OnPropertyChanged(nameof(NoResultText));
        }

        /// <summary>不分大小写，也不管空格（“pdf转word”能搜到“PDF 转 Word”）。</summary>
        internal static bool Contains(string query, params string[] texts)
        {
            var q = query.Replace(" ", "");
            return texts.Any(t => t != null && t.Replace(" ", "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>打开 PDF 工具；给了功能就直接进入那一项（正在转换时不换页）。</summary>
        internal static void OpenPdf(PdfFunctionKind? kind)
        {
            var window = AppWindows.Show("pdf", () => new PdfToolWindow());
            if (kind.HasValue && window.DataContext is PdfToolViewModel vm)
                vm.Select(vm.Find(kind.Value));
        }

        internal void OnShown()
        {
        }
    }

    /// <summary>卡片区够宽时三列，窄了两列。</summary>
    public sealed class WidthToColumnsConverter : IValueConverter
    {
        public static readonly WidthToColumnsConverter Instance = new WidthToColumnsConverter();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double w && w > 0 && w < 720 ? 2 : 3;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>每个小工具只开一个窗口：已经开着就切到前面。</summary>
    internal static class AppWindows
    {
        private static readonly Dictionary<string, Window> Open = new Dictionary<string, Window>();

        public static Window Show(string key, Func<Window> create)
        {
            if (Open.TryGetValue(key, out var existing))
            {
                if (existing.WindowState == WindowState.Minimized)
                    existing.WindowState = WindowState.Normal;
                existing.Activate();
                return existing;
            }
            var window = create();
            Open[key] = window;
            window.Closed += (s, e) => Open.Remove(key);
            window.Show();
            window.Activate();
            return window;
        }
    }
}
