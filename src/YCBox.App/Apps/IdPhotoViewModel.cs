using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using YCBox.App.Infrastructure;
using YCBox.Core.IdPhoto;
using YCBox.Core.Imaging;
using YCBox.Core.Pdf;
using Color = System.Drawing.Color;

namespace YCBox.App.Apps
{
    /// <summary>背景颜色选项（色块）。</summary>
    public sealed class IdColorOption : ObservableObject
    {
        private readonly IdPhotoViewModel _owner;

        internal IdColorOption(IdPhotoViewModel owner, IdPhotoColor color)
        {
            _owner = owner;
            Color = color;
            Brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B));
            Brush.Freeze();
        }

        public IdPhotoColor Color { get; }
        public string Name => Color.Name;
        public SolidColorBrush Brush { get; }

        public bool IsSelected
        {
            get => ReferenceEquals(_owner.SelectedColor, this);
            set
            {
                if (value)
                    _owner.SelectedColor = this;
            }
        }

        internal void Raise() => OnPropertyChanged(nameof(IsSelected));
    }

    /// <summary>
    /// 证件照：选一张在纯色背景前拍的照片 → 选尺寸、换底色 → 拖动 / 缩放摆好位置 → 存电子版或 6 寸排版。
    /// 换底只认纯色背景（白墙、蓝布），不用 AI 模型，Win7 也能用；都在本机处理。
    /// </summary>
    public sealed class IdPhotoViewModel : ObservableObject
    {
        /// <summary>处理用的图片长边上限：够裁出二寸的 300 dpi 电子版，又不会太慢。</summary>
        private const int WorkingSide = 1600;

        /// <summary>预览里证件照框的高度（界面单位）。</summary>
        public const double FrameHeight = 400;

        private readonly DispatcherTimer _maskTimer;
        private PixelImage _source;
        private BackgroundMask _mask;
        private Bitmap _composed;
        private int _maskVersion;

        private IdPhotoSpec _spec;
        private IdColorOption _color;
        private int _tolerance = BackgroundReplacer.DefaultTolerance;
        private double _zoom = 1;
        private double _cropCx, _cropCy, _baseCropW;
        private bool _isBusy;
        private string _sourceName;
        private BitmapSource _preview;
        private SolidColorBrush _detectedBrush;
        private string _warning;
        private string _resultText;
        private bool _resultOk;
        private string _lastSaved;
        private string _notice;
        private bool _showGuide = true;

        public IdPhotoViewModel()
        {
            Specs = IdPhotoSpec.Common;
            Colors = IdPhotoColor.Common.Select(c => new IdColorOption(this, c)).ToList();
            _spec = Specs[0];
            _color = Colors[1];

            _maskTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _maskTimer.Tick += (s, e) =>
            {
                _maskTimer.Stop();
                RebuildMaskAsync();
            };

            ChoosePhotoCommand = new RelayCommand(_ => ChoosePhoto(), _ => !IsBusy);
            SavePhotoCommand = new AsyncCommand(SavePhotoAsync, () => HasPhoto && !IsBusy && _composed != null);
            SaveSheetCommand = new AsyncCommand(SaveSheetAsync, () => HasPhoto && !IsBusy && _composed != null);
            ResetPositionCommand = new RelayCommand(_ => ResetCrop(), _ => HasPhoto);
            OpenSavedCommand = new RelayCommand(_ => Shell.Reveal(_lastSaved), _ => !string.IsNullOrEmpty(_lastSaved));
            DismissNoticeCommand = new RelayCommand(_ => Notice = null);
        }

        public IReadOnlyList<IdPhotoSpec> Specs { get; }
        public List<IdColorOption> Colors { get; }

        public ICommand ChoosePhotoCommand { get; }
        public AsyncCommand SavePhotoCommand { get; }
        public AsyncCommand SaveSheetCommand { get; }
        public ICommand ResetPositionCommand { get; }
        public ICommand OpenSavedCommand { get; }
        public ICommand DismissNoticeCommand { get; }

        // ================= 照片 =================

        public bool HasPhoto => _source != null;
        public bool NoPhoto => !HasPhoto;

        public string SourceName
        {
            get => _sourceName;
            private set => SetProperty(ref _sourceName, value);
        }

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>提示（读不了照片等）。</summary>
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

        private void ChoosePhoto()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择一张照片",
                Filter = "照片|" + string.Join(";", ImageFiles.ReadableExtensions.Select(e => "*" + e)) + "|所有文件|*.*",
            };
            if (dialog.ShowDialog() == true)
                Load(dialog.FileName);
        }

        /// <summary>拖进来的文件：用第一张图片。</summary>
        public void Drop(IEnumerable<string> paths)
        {
            if (IsBusy)
                return;
            var file = paths.FirstOrDefault(p => ImageFiles.ReadableExtensions.Contains((Path.GetExtension(p) ?? "").ToLowerInvariant()));
            if (file == null)
            {
                Notice = "请拖入一张照片（JPG、PNG、BMP 都可以）。";
                return;
            }
            Load(file);
        }

        public async void Load(string path)
        {
            IsBusy = true;
            Notice = null;
            ResultText = null;
            try
            {
                var (pixels, bg, mask) = await Task.Run(() =>
                {
                    using (var bmp = ImageFiles.LoadUpright(path, WorkingSide))
                    {
                        var px = PixelImage.FromBitmap(bmp);
                        var color = BackgroundReplacer.EstimateBackground(px);
                        return (px, color, BackgroundReplacer.BuildMask(px, color, _tolerance));
                    }
                });
                _source = pixels;
                _mask = mask;
                SourceName = Path.GetFileName(path);
                DetectedBrush = Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(bg.R, bg.G, bg.B)));
                OnPropertyChanged(nameof(HasPhoto));
                OnPropertyChanged(nameof(NoPhoto));
                ResetCrop();
                await ComposeAsync();
            }
            catch (InvalidDataException ex)
            {
                Notice = ex.Message;
            }
            catch (OutOfMemoryException)
            {
                Notice = "照片太大，内存不够。换一张小一点的照片试试。";
            }
            finally
            {
                IsBusy = false;
            }
        }

        // ================= 尺寸、颜色、容差 =================

        public IdPhotoSpec SelectedSpec
        {
            get => _spec;
            set
            {
                if (value == null || !SetProperty(ref _spec, value))
                    return;
                // 换尺寸：保持人的大小，框的比例变
                var oldH = _baseCropW / _zoom / (_lastAspect > 0 ? _lastAspect : value.Aspect);
                _lastAspect = value.Aspect;
                if (HasPhoto)
                {
                    _baseCropW = oldH * value.Aspect * _zoom;
                    Clamp();
                }
                ResultText = null;
                RaiseFrame();
                OnPropertyChanged(nameof(SheetText));
            }
        }

        private double _lastAspect;

        public IdColorOption SelectedColor
        {
            get => _color;
            set
            {
                if (value == null)
                    return;
                var old = _color;
                if (!SetProperty(ref _color, value))
                    return;
                old?.Raise();
                value.Raise();
                OnPropertyChanged(nameof(BackgroundBrush));
                ResultText = null;
                _ = ComposeAsync();
            }
        }

        public SolidColorBrush BackgroundBrush => _color.Brush;

        /// <summary>去背景的容差（1–100）：没去干净就调大，衣服、头发被去掉就调小。</summary>
        public int Tolerance
        {
            get => _tolerance;
            set
            {
                value = Math.Max(1, Math.Min(100, value));
                if (!SetProperty(ref _tolerance, value))
                    return;
                ResultText = null;
                if (HasPhoto)
                {
                    _maskTimer.Stop();
                    _maskTimer.Start();
                }
            }
        }

        private async void RebuildMaskAsync()
        {
            if (_source == null)
                return;
            var version = ++_maskVersion;
            var src = _source;
            var bg = _mask?.Background ?? Color.White;
            var tolerance = _tolerance;
            var mask = await Task.Run(() => BackgroundReplacer.BuildMask(src, bg, tolerance));
            if (version != _maskVersion || !ReferenceEquals(src, _source))
                return;
            _mask = mask;
            await ComposeAsync();
        }

        private int _composeVersion;

        private async Task ComposeAsync()
        {
            if (_source == null || _mask == null)
                return;
            var version = ++_composeVersion;
            var src = _source;
            var mask = _mask;
            var c = _color.Color;
            var target = Color.FromArgb(c.R, c.G, c.B);
            var composed = await Task.Run(() => BackgroundReplacer.Compose(src, mask, target));
            if (version != _composeVersion)
                return;
            _composed?.Dispose();
            _composed = composed.ToBitmap();
            Preview = ToBitmapSource(composed);
            Warning = mask.LooksSolid
                ? null
                : "照片四周看起来不是纯色背景，换底效果可能不好。最好在白墙或纯色布前重新拍一张；也可以把“去背景”调大一点试试。";
            CommandManager.InvalidateRequerySuggested();
        }

        private static BitmapSource ToBitmapSource(PixelImage img)
        {
            var source = BitmapSource.Create(img.Width, img.Height, 96, 96, PixelFormats.Bgra32, null, img.Bgra, img.Stride);
            source.Freeze();
            return source;
        }

        private static SolidColorBrush Freeze(SolidColorBrush b)
        {
            b.Freeze();
            return b;
        }

        public BitmapSource Preview
        {
            get => _preview;
            private set => SetProperty(ref _preview, value);
        }

        /// <summary>认出来的原背景颜色。</summary>
        public SolidColorBrush DetectedBrush
        {
            get => _detectedBrush;
            private set => SetProperty(ref _detectedBrush, value);
        }

        public string Warning
        {
            get => _warning;
            private set
            {
                if (SetProperty(ref _warning, value))
                    OnPropertyChanged(nameof(HasWarning));
            }
        }

        public bool HasWarning => !string.IsNullOrEmpty(Warning);

        // ================= 位置（裁剪框） =================

        /// <summary>缩放（0.5–3），1 = 刚打开时的大小。</summary>
        public double Zoom
        {
            get => _zoom;
            set
            {
                value = Math.Max(0.5, Math.Min(3, value));
                if (!SetProperty(ref _zoom, value))
                    return;
                Clamp();
                RaiseFrame();
            }
        }

        public bool ShowGuide
        {
            get => _showGuide;
            set => SetProperty(ref _showGuide, value);
        }

        private double CropW => _baseCropW / _zoom;
        private double CropH => CropW / _spec.Aspect;

        /// <summary>刚打开照片：框住上面 80% 的高度，水平居中，头顶附近留一点空。</summary>
        private void ResetCrop()
        {
            if (_source == null)
                return;
            _lastAspect = _spec.Aspect;
            var h = _source.Height * 0.8;
            var w = h * _spec.Aspect;
            if (w > _source.Width)
            {
                w = _source.Width;
                h = w / _spec.Aspect;
            }
            _baseCropW = w;
            _zoom = 1;
            _cropCx = _source.Width / 2.0;
            _cropCy = h / 2 + _source.Height * 0.03;
            OnPropertyChanged(nameof(Zoom));
            RaiseFrame();
        }

        /// <summary>拖动预览里的照片（界面单位）。</summary>
        public void DragBy(double dx, double dy)
        {
            if (_source == null)
                return;
            var k = FrameWidth / CropW;
            _cropCx -= dx / k;
            _cropCy -= dy / k;
            Clamp();
            RaiseFrame();
        }

        /// <summary>滚轮缩放。</summary>
        public void ZoomBy(double factor) => Zoom = _zoom * factor;

        /// <summary>框的中心不能跑到照片外面去。</summary>
        private void Clamp()
        {
            if (_source == null)
                return;
            _cropCx = Math.Max(0, Math.Min(_source.Width, _cropCx));
            _cropCy = Math.Max(0, Math.Min(_source.Height, _cropCy));
        }

        public double FrameWidth => Math.Round(FrameHeight * _spec.Aspect);
        public double FrameHeightValue => FrameHeight;
        private double Scale => _source == null ? 1 : FrameWidth / CropW;
        public double ImageWidth => _source == null ? 0 : _source.Width * Scale;
        public double ImageHeight => _source == null ? 0 : _source.Height * Scale;
        public double ImageLeft => _source == null ? 0 : FrameWidth / 2 - _cropCx * Scale;
        public double ImageTop => _source == null ? 0 : FrameHeight / 2 - _cropCy * Scale;

        /// <summary>头部参考线（虚线椭圆）：头顶在框高 9% 处，头高约占 55%。</summary>
        public double GuideWidth => FrameHeight * 0.55 * 0.74;
        public double GuideHeight => FrameHeight * 0.55;
        public double GuideLeft => (FrameWidth - GuideWidth) / 2;
        public double GuideTop => FrameHeight * 0.09;

        private void RaiseFrame()
        {
            foreach (var name in new[]
                     {
                         nameof(FrameWidth), nameof(ImageWidth), nameof(ImageHeight), nameof(ImageLeft), nameof(ImageTop),
                         nameof(GuideWidth), nameof(GuideHeight), nameof(GuideLeft), nameof(GuideTop),
                     })
                OnPropertyChanged(name);
        }

        // ================= 保存 =================

        public string SheetText
        {
            get
            {
                var plan = IdPhotoRenderer.PlanSheet(_spec);
                return "6 寸相纸排 " + plan.Count + " 张，可以拿去照相馆或用照片打印机冲印。";
            }
        }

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

        public bool ResultOk
        {
            get => _resultOk;
            private set => SetProperty(ref _resultOk, value);
        }

        private RectangleF CropRect => new RectangleF((float)(_cropCx - CropW / 2), (float)(_cropCy - CropH / 2), (float)CropW, (float)CropH);

        private Color Fill => Color.FromArgb(_color.Color.R, _color.Color.G, _color.Color.B);

        private string AskSavePath(string name)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "保存证件照",
                FileName = OutputPaths.SafeName(name),
                DefaultExt = ".jpg",
                Filter = "JPG 图片|*.jpg",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        private async Task SavePhotoAsync()
        {
            var path = AskSavePath("证件照_" + _spec.Name.Replace(" / ", "_") + "_" + _color.Name);
            if (path == null)
                return;
            var spec = _spec;
            var crop = CropRect;
            var fill = Fill;
            var image = _composed;
            await SaveAsync(path, () =>
            {
                using (var photo = IdPhotoRenderer.Render(image, crop, spec.WidthPx, spec.HeightPx, fill, spec.Dpi))
                    ImageFiles.SaveJpeg(photo, path, 95);
            }, "已保存电子版（" + spec.WidthPx + "×" + spec.HeightPx + " 像素）。");
        }

        private async Task SaveSheetAsync()
        {
            var plan = IdPhotoRenderer.PlanSheet(_spec);
            var path = AskSavePath("证件照_" + _spec.Name.Replace(" / ", "_") + "_" + _color.Name + "_6寸排版" + plan.Count + "张");
            if (path == null)
                return;
            var crop = CropRect;
            var fill = Fill;
            var image = _composed;
            await SaveAsync(path, () =>
            {
                using (var photo = IdPhotoRenderer.Render(image, crop, plan.PhotoWidth, plan.PhotoHeight, fill, IdPhotoRenderer.SheetDpi))
                using (var sheet = IdPhotoRenderer.RenderSheet(photo, plan))
                    ImageFiles.SaveJpeg(sheet, path, 95);
            }, "已保存 6 寸排版（" + plan.Count + " 张）。冲印时选“6 寸”“不裁切 / 原尺寸”。");
        }

        private async Task SaveAsync(string path, Action save, string done)
        {
            IsBusy = true;
            try
            {
                await Task.Run(save);
                _lastSaved = path;
                ResultOk = true;
                ResultText = done;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.ExternalException)
            {
                ResultOk = false;
                ResultText = "保存失败：" + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        internal void Close()
        {
            _maskTimer.Stop();
            _composed?.Dispose();
            _composed = null;
        }

        // ================= 截图示例 =================

        /// <summary>截图模式：用画出来的示例人像（不读任何文件）。</summary>
        internal void ShowPreview(Bitmap sample, int colorIndex = 1, string result = null, string notice = null, int specIndex = 0)
        {
            Notice = notice;
            if (sample == null)
            {
                _source = null;
                OnPropertyChanged(nameof(HasPhoto));
                OnPropertyChanged(nameof(NoPhoto));
                return;
            }
            _spec = Specs[specIndex];
            OnPropertyChanged(nameof(SelectedSpec));
            OnPropertyChanged(nameof(SheetText));
            _source = PixelImage.FromBitmap(sample);
            var bg = BackgroundReplacer.EstimateBackground(_source);
            _mask = BackgroundReplacer.BuildMask(_source, bg, _tolerance);
            DetectedBrush = Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(bg.R, bg.G, bg.B)));
            SourceName = "示例照片.jpg";
            OnPropertyChanged(nameof(HasPhoto));
            OnPropertyChanged(nameof(NoPhoto));
            SelectedColor = Colors[colorIndex];
            var c = _color.Color;
            var composed = BackgroundReplacer.Compose(_source, _mask, Color.FromArgb(c.R, c.G, c.B));
            _composed?.Dispose();
            _composed = composed.ToBitmap();
            Preview = ToBitmapSource(composed);
            Warning = _mask.LooksSolid ? null : "照片四周看起来不是纯色背景，换底效果可能不好。";
            ResetCrop();
            ResultOk = true;
            ResultText = result;
        }
    }
}
