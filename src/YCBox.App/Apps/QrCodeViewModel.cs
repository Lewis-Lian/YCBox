using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using YCBox.App.Infrastructure;
using YCBox.Core.Pdf;
using YCBox.Core.Qr;

namespace YCBox.App.Apps
{
    /// <summary>二维码生成：文字、网址或 Wi-Fi（手机扫了直接连），边输边预览，可以复制或存成图片。</summary>
    public sealed class QrCodeViewModel : ObservableObject
    {
        private readonly DispatcherTimer _debounce;
        private int _modeIndex;
        private string _text = "";
        private string _wifiName = "";
        private string _wifiPassword = "";
        private int _wifiSecurityIndex;
        private bool _wifiHidden;
        private int _levelIndex = 1;
        private int _sizeIndex = 1;
        private BitmapSource _preview;
        private int _moduleCount;
        private string _error;
        private string _resultText;
        private bool _resultOk;
        private string _lastSaved;

        public QrCodeViewModel()
        {
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _debounce.Tick += (s, e) =>
            {
                _debounce.Stop();
                Regenerate();
            };
            CopyCommand = new RelayCommand(_ => Copy(), _ => HasPreview);
            SaveCommand = new RelayCommand(_ => Save(), _ => HasPreview);
            RevealCommand = new RelayCommand(_ => Shell.Reveal(_lastSaved), _ => _lastSaved != null);
        }

        public ICommand CopyCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand RevealCommand { get; }

        // ---- 内容 ----

        public IReadOnlyList<string> Modes { get; } = new[] { "文字或网址", "Wi-Fi" };
        public IReadOnlyList<string> WifiSecurities { get; } = new[] { "WPA / WPA2 / WPA3（常见）", "WEP（老路由器）", "没有密码" };
        public IReadOnlyList<string> Levels { get; } = new[] { "低（图案最简单）", "中（推荐）", "较高", "高（印刷、可能被遮挡时用）" };
        public IReadOnlyList<string> Sizes { get; } = new[] { "小（约 300 像素，发消息用）", "中（约 600 像素）", "大（约 1200 像素，打印用）" };

        public int ModeIndex
        {
            get => _modeIndex;
            set
            {
                if (SetProperty(ref _modeIndex, value))
                {
                    OnPropertyChanged(nameof(IsTextMode));
                    OnPropertyChanged(nameof(IsWifiMode));
                    Changed();
                }
            }
        }

        public bool IsTextMode => ModeIndex == 0;
        public bool IsWifiMode => ModeIndex == 1;

        public string Text { get => _text; set { if (SetProperty(ref _text, value)) Changed(); } }
        public string WifiName { get => _wifiName; set { if (SetProperty(ref _wifiName, value)) Changed(); } }
        public string WifiPassword { get => _wifiPassword; set { if (SetProperty(ref _wifiPassword, value)) Changed(); } }

        public int WifiSecurityIndex
        {
            get => _wifiSecurityIndex;
            set
            {
                if (SetProperty(ref _wifiSecurityIndex, value))
                {
                    OnPropertyChanged(nameof(WifiNeedsPassword));
                    Changed();
                }
            }
        }

        public bool WifiNeedsPassword => WifiSecurityIndex != 2;
        public bool WifiHidden { get => _wifiHidden; set { if (SetProperty(ref _wifiHidden, value)) Changed(); } }
        public int LevelIndex { get => _levelIndex; set { if (SetProperty(ref _levelIndex, value)) Changed(); } }
        public int SizeIndex { get => _sizeIndex; set => SetProperty(ref _sizeIndex, value); }

        /// <summary>按当前模式要编码的文字，空的话返回 null。</summary>
        internal string Payload()
        {
            if (IsTextMode)
                return string.IsNullOrEmpty(Text) ? null : Text;
            if (string.IsNullOrEmpty(WifiName))
                return null;
            var type = WifiSecurityIndex == 0 ? "WPA" : WifiSecurityIndex == 1 ? "WEP" : "nopass";
            var sb = new StringBuilder("WIFI:T:").Append(type).Append(";S:").Append(WifiEscape(WifiName)).Append(';');
            if (WifiNeedsPassword)
                sb.Append("P:").Append(WifiEscape(WifiPassword ?? "")).Append(';');
            if (WifiHidden)
                sb.Append("H:true;");
            return sb.Append(';').ToString();
        }

        /// <summary>Wi-Fi 二维码里 \ ; , : " 要转义。</summary>
        internal static string WifiEscape(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s)
            {
                if (c == '\\' || c == ';' || c == ',' || c == ':' || c == '"')
                    sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        private void Changed()
        {
            ResultText = null;
            _debounce.Stop();
            _debounce.Start();
        }

        // ---- 预览 ----

        public BitmapSource Preview
        {
            get => _preview;
            private set
            {
                if (SetProperty(ref _preview, value))
                {
                    OnPropertyChanged(nameof(HasPreview));
                    OnPropertyChanged(nameof(NoPreview));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool HasPreview => Preview != null;
        public bool NoPreview => !HasPreview;

        /// <summary>没有预览时中间显示的话：还没输入，或者为什么生成不了。</summary>
        public string Error
        {
            get => _error;
            private set
            {
                if (SetProperty(ref _error, value))
                    OnPropertyChanged(nameof(PlaceholderText));
            }
        }

        public string PlaceholderText => Error ?? (IsWifiMode ? "填好 Wi-Fi 名称，这里就会出现二维码" : "在左边输入文字或网址，这里就会出现二维码");

        public string InfoText
        {
            get
            {
                var payload = Payload();
                if (payload == null)
                    return null;
                var bytes = Encoding.UTF8.GetByteCount(payload);
                return bytes + " 字节 · " + _moduleCount + "×" + _moduleCount + " 格";
            }
        }

        internal void Regenerate()
        {
            var payload = Payload();
            if (payload == null)
            {
                Error = null;
                Preview = null;
                OnPropertyChanged(nameof(PlaceholderText));
                OnPropertyChanged(nameof(InfoText));
                return;
            }
            if (Encoding.UTF8.GetByteCount(payload) > QrCodes.MaxBytes)
            {
                Error = "内容太长了，一个二维码最多放大约 900 个汉字或 2900 个英文字母。可以把长文字放到网上，二维码里只放网址。";
                Preview = null;
                OnPropertyChanged(nameof(InfoText));
                return;
            }
            try
            {
                var modules = QrCodes.Modules(payload, (QrLevel)LevelIndex);
                _moduleCount = modules.GetLength(0);
                Preview = ToBitmap(modules);
                Error = null;
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                Error = "内容太长了，换个低一点的容错级别，或者少放一些字。";
                Preview = null;
            }
            OnPropertyChanged(nameof(InfoText));
        }

        /// <summary>一格一个像素，界面上用“最近邻”放大，边缘不会糊。</summary>
        private static BitmapSource ToBitmap(bool[,] modules)
        {
            var size = modules.GetLength(0);
            var stride = size;
            var pixels = new byte[size * size];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    pixels[y * stride + x] = modules[y, x] ? (byte)0 : (byte)255;
            var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, stride);
            bmp.Freeze();
            return bmp;
        }

        // ---- 复制、保存 ----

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
        public bool HasSaved => _lastSaved != null;

        private int PixelsPerModule()
        {
            var target = SizeIndex == 0 ? 300 : SizeIndex == 2 ? 1200 : 600;
            return Math.Max(2, (int)Math.Round((double)target / Math.Max(21, _moduleCount)));
        }

        private byte[] RenderPng() => QrCodes.Png(Payload(), (QrLevel)LevelIndex, PixelsPerModule());

        private void Copy()
        {
            try
            {
                using (var ms = new MemoryStream(RenderPng()))
                {
                    var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    Clipboard.SetImage(decoder.Frames[0]);
                }
                Report(true, "已复制，可以直接粘贴到微信、QQ、Word 里。");
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                Report(false, "剪贴板正被别的程序占用，稍后再试一次。");
            }
        }

        private void Save()
        {
            var name = IsWifiMode ? "Wi-Fi 二维码_" + OutputPaths.SafeName(WifiName) : "二维码";
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "保存二维码",
                Filter = "PNG 图片|*.png",
                FileName = name + ".png",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            };
            if (dialog.ShowDialog() != true)
                return;
            try
            {
                var bytes = RenderPng();
                PdfTools.WriteSafely(dialog.FileName, temp => File.WriteAllBytes(temp, bytes));
                _lastSaved = dialog.FileName;
                OnPropertyChanged(nameof(HasSaved));
                Report(true, "已保存：" + Path.GetFileName(dialog.FileName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is PdfToolException)
            {
                Report(false, "保存失败：" + ex.Message);
            }
        }

        private void Report(bool ok, string text)
        {
            ResultOk = ok;
            ResultText = text;
        }

        internal void Close() => _debounce.Stop();

        // ---- 截图示例 ----

        internal void ShowPreview(int mode, string text = null, string wifi = null, string password = null, string result = null)
        {
            ModeIndex = mode;
            Text = text ?? "";
            WifiName = wifi ?? "";
            WifiPassword = password ?? "";
            _debounce.Stop();
            Regenerate();
            if (result != null)
                Report(true, result);
        }
    }
}
