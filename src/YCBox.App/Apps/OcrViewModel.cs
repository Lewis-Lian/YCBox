using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using YCBox.App.Infrastructure;
using YCBox.Core.Imaging;
using YCBox.Core.Ocr;
using YCBox.Core.Pdf;

namespace YCBox.App.Apps
{
    /// <summary>图片转文字：用 Windows 10/11 自带的文字识别，可以打开图片，也可以直接粘贴截图。</summary>
    public sealed class OcrViewModel : ObservableObject
    {
        /// <summary>送去识别前把图片限制在这个尺寸以内（系统上限一般是 10000，太大也慢）。</summary>
        private const int MaxSide = 6000;

        private IReadOnlyList<OcrLanguage> _languages = new OcrLanguage[0];
        private int _languageIndex;
        private BitmapSource _image;
        private string _imageName;
        private byte[] _imageBytes;
        private string _text = "";
        private bool _isBusy;
        private string _status;
        private bool _statusOk;
        private bool _supported = WindowsOcr.IsSupported;

        public OcrViewModel()
        {
            OpenCommand = new RelayCommand(_ => Pick(), _ => CanUse && !IsBusy);
            PasteCommand = new AsyncCommand(PasteAsync, () => CanUse && !IsBusy);
            RecognizeCommand = new AsyncCommand(RecognizeAsync, () => CanUse && !IsBusy && _imageBytes != null);
            CopyCommand = new RelayCommand(_ => Copy(), _ => HasText);
            SaveCommand = new RelayCommand(_ => SaveText(), _ => HasText);
        }

        public ICommand OpenCommand { get; }
        public AsyncCommand PasteCommand { get; }
        public AsyncCommand RecognizeCommand { get; }
        public ICommand CopyCommand { get; }
        public ICommand SaveCommand { get; }

        /// <summary>Win10 以上并且系统里有识别语言。</summary>
        public bool CanUse => _supported && _languages.Count > 0;
        public bool CannotUse => !CanUse;

        public string UnavailableText => !_supported
            ? "图片转文字用的是 Windows 10 / 11 自带的文字识别，这台电脑的系统版本太旧，用不了。可以用微信、QQ 截图里的“提取文字”。"
            : "这台电脑的 Windows 里没有装文字识别用的语言包。可以在“设置 → 时间和语言 → 语言”里给中文添加“光学字符识别”或“基本键入”功能。";

        public IReadOnlyList<OcrLanguage> Languages
        {
            get => _languages;
            private set => SetProperty(ref _languages, value);
        }

        public int LanguageIndex { get => _languageIndex; set => SetProperty(ref _languageIndex, value); }

        /// <summary>打开窗口后查一下系统里有哪些识别语言，中文排前面。</summary>
        internal void LoadLanguages()
        {
            var langs = WindowsOcr.Languages()
                .OrderBy(l => l.Tag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ? 0 : l.Tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ToList();
            ApplyLanguages(_supported, langs);
        }

        private void ApplyLanguages(bool supported, IReadOnlyList<OcrLanguage> langs)
        {
            _supported = supported;
            Languages = langs;
            LanguageIndex = 0;
            OnPropertyChanged(nameof(CanUse));
            OnPropertyChanged(nameof(CannotUse));
            OnPropertyChanged(nameof(UnavailableText));
            CommandManager.InvalidateRequerySuggested();
        }

        // ---- 图片 ----

        public BitmapSource Image
        {
            get => _image;
            private set
            {
                if (SetProperty(ref _image, value))
                {
                    OnPropertyChanged(nameof(HasImage));
                    OnPropertyChanged(nameof(NoImage));
                }
            }
        }

        public bool HasImage => Image != null;
        public bool NoImage => !HasImage;
        public string ImageName { get => _imageName; private set => SetProperty(ref _imageName, value); }

        private void Pick()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择要识别的图片",
                Filter = "图片|" + string.Join(";", ImageFiles.ReadableExtensions.Select(e => "*" + e)) + "|所有文件|*.*",
            };
            if (dialog.ShowDialog() == true)
                _ = OpenAsync(dialog.FileName);
        }

        public void Drop(IEnumerable<string> paths)
        {
            if (!CanUse || IsBusy)
                return;
            var file = paths.FirstOrDefault(p => ImageFiles.ReadableExtensions.Contains((Path.GetExtension(p) ?? "").ToLowerInvariant()));
            if (file == null)
            {
                Report(false, "只能识别图片（JPG、PNG、BMP、GIF、TIFF）。PDF 可以先用 PDF 工具转成图片。");
                return;
            }
            _ = OpenAsync(file);
        }

        private async Task OpenAsync(string path)
        {
            IsBusy = true;
            try
            {
                var bytes = await Task.Run(() =>
                {
                    using (var bmp = ImageFiles.LoadUpright(path, MaxSide))
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                        return ms.ToArray();
                    }
                });
                SetImage(bytes, Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Report(false, "打不开这张图片：" + ex.Message);
                IsBusy = false;
                return;
            }
            IsBusy = false;
            await RecognizeAsync();
        }

        /// <summary>粘贴剪贴板里的截图（QQ、微信、Win+Shift+S 截的都行），或者复制的图片文件。</summary>
        private async Task PasteAsync()
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    Drop(Clipboard.GetFileDropList().Cast<string>().ToList());
                    return;
                }
                if (!Clipboard.ContainsImage())
                {
                    Report(false, "剪贴板里没有图片。先截个图（Win + Shift + S），再点“粘贴截图”。");
                    return;
                }
                var image = Clipboard.GetImage();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                byte[] bytes;
                using (var ms = new MemoryStream())
                {
                    encoder.Save(ms);
                    bytes = ms.ToArray();
                }
                SetImage(bytes, "剪贴板里的截图");
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                Report(false, "剪贴板正被别的程序占用，稍后再试一次。");
                return;
            }
            await RecognizeAsync();
        }

        private void SetImage(byte[] png, string name)
        {
            _imageBytes = png;
            using (var ms = new MemoryStream(png))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                Image = bmp;
            }
            ImageName = name;
            Text = "";
            Report(true, null);
        }

        // ---- 识别 ----

        public string Text
        {
            get => _text;
            set
            {
                if (SetProperty(ref _text, value))
                {
                    OnPropertyChanged(nameof(HasText));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool HasText => !string.IsNullOrWhiteSpace(Text);

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        public string Status
        {
            get => _status;
            private set
            {
                if (SetProperty(ref _status, value))
                    OnPropertyChanged(nameof(HasStatus));
            }
        }

        public bool HasStatus => !string.IsNullOrEmpty(Status);
        public bool StatusOk { get => _statusOk; private set => SetProperty(ref _statusOk, value); }

        private async Task RecognizeAsync()
        {
            if (_imageBytes == null || !CanUse)
                return;
            var lang = LanguageIndex >= 0 && LanguageIndex < Languages.Count ? Languages[LanguageIndex].Tag : null;
            IsBusy = true;
            Report(true, null);
            try
            {
                var text = await WindowsOcr.RecognizeAsync(_imageBytes, lang);
                Text = text;
                if (string.IsNullOrWhiteSpace(text))
                    Report(false, "没有认出文字。图片太模糊、字太小，或者选错了语言时会这样。");
                else
                    Report(true, "认出 " + text.Count(c => !char.IsWhiteSpace(c)) + " 个字。可以直接在右边修改，再复制。");
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                Report(false, "识别失败：" + ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void Copy()
        {
            try
            {
                Clipboard.SetText(Text);
                Report(true, "已复制文字。");
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                Report(false, "剪贴板正被别的程序占用，稍后再试一次。");
            }
        }

        private void SaveText()
        {
            var baseName = ImageName != null && ImageName != "剪贴板里的截图" ? Path.GetFileNameWithoutExtension(ImageName) : "识别结果";
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "存成文本文件",
                Filter = "文本文件|*.txt",
                FileName = OutputPaths.SafeName(baseName) + ".txt",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            };
            if (dialog.ShowDialog() != true)
                return;
            try
            {
                var text = Text;
                PdfTools.WriteSafely(dialog.FileName, temp => File.WriteAllText(temp, text, new System.Text.UTF8Encoding(true)));
                Report(true, "已保存：" + Path.GetFileName(dialog.FileName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is PdfToolException)
            {
                Report(false, "保存失败：" + ex.Message);
            }
        }

        private void Report(bool ok, string text)
        {
            StatusOk = ok;
            Status = text;
        }

        // ---- 截图示例 ----

        internal void ShowPreview(bool supported, BitmapSource image = null, string text = null, string status = null)
        {
            ApplyLanguages(supported, supported ? new[] { new OcrLanguage("zh-Hans-CN", "中文(简体)"), new OcrLanguage("en-US", "English (United States)") } : new OcrLanguage[0]);
            Image = image;
            ImageName = image == null ? null : "会议纪要.png";
            Text = text ?? "";
            Report(true, status);
        }
    }
}
