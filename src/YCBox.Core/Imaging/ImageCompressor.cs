using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using YCBox.Core.Pdf;

namespace YCBox.Core.Imaging
{
    /// <summary>输出格式。</summary>
    public enum ImageOutputFormat
    {
        /// <summary>和原图一样（GIF、TIFF 存成 PNG）。</summary>
        Same,
        Jpeg,
        Png,
        Bmp,
    }

    /// <summary>怎么改尺寸。</summary>
    public enum ImageResizeMode
    {
        None,
        /// <summary>长边不超过 MaxSide 像素（小图不放大）。</summary>
        MaxSide,
        /// <summary>按百分比缩放。</summary>
        Percent,
    }

    public sealed class ImageCompressOptions
    {
        public ImageOutputFormat Format { get; set; } = ImageOutputFormat.Same;

        /// <summary>JPEG 质量 1–100。</summary>
        public int Quality { get; set; } = 80;

        public ImageResizeMode Resize { get; set; } = ImageResizeMode.None;
        public int MaxSide { get; set; } = 1920;
        public int Percent { get; set; } = 50;

        /// <summary>大于 0 时：JPEG 文件不超过这么多 KB（报名网站常见要求），先降质量，不够再缩小尺寸。</summary>
        public int MaxKb { get; set; }

        /// <summary>文件名后面加的字（输出到原文件夹时用，避免覆盖原图）。</summary>
        public string Suffix { get; set; } = "_压缩";
    }

    /// <summary>处理一张图片的结果。</summary>
    public sealed class ImageCompressResult
    {
        public string Output { get; internal set; }
        public long OriginalBytes { get; internal set; }
        public long OutputBytes { get; internal set; }
        public int Width { get; internal set; }
        public int Height { get; internal set; }

        /// <summary>限制了文件大小但怎么压都超过（已经尽量小了）。</summary>
        public bool OverLimit { get; internal set; }
    }

    /// <summary>
    /// 图片压缩 / 改格式 / 改尺寸，用 .NET 自带的 GDI+，Win7 也能用。
    /// 手机照片按拍摄方向转正后再存（存出来的文件不带 EXIF，位置等隐私信息也一起去掉了）。
    /// 从不覆盖原图。
    /// </summary>
    public static class ImageCompressor
    {
        public static ImageCompressResult Process(string input, string folder, ImageCompressOptions options)
        {
            var original = new FileInfo(input).Length;
            var format = ResolveFormat(input, options.Format);
            var ext = format == ImageOutputFormat.Jpeg ? ".jpg" : format == ImageOutputFormat.Png ? ".png" : ".bmp";
            var output = OutputPaths.UniqueFile(folder, Path.GetFileNameWithoutExtension(input) + (options.Suffix ?? ""), ext);

            Bitmap source;
            try
            {
                source = ImageFiles.LoadUpright(input);
            }
            catch (InvalidDataException ex)
            {
                throw new PdfToolException(ex.Message, ex);
            }

            using (source)
            {
                var (w, h) = TargetSize(source.Width, source.Height, options);
                var result = new ImageCompressResult { OriginalBytes = original };
                byte[] bytes;
                if (format == ImageOutputFormat.Jpeg && options.MaxKb > 0)
                {
                    bytes = FitJpeg(source, w, h, options.MaxKb * 1024L, Math.Max(1, Math.Min(100, options.Quality)), out w, out h, out var over);
                    result.OverLimit = over;
                }
                else
                {
                    using (var resized = Resize(source, w, h, format != ImageOutputFormat.Png))
                        bytes = Encode(resized, format, options.Quality);
                }
                PdfTools.WriteSafely(output, temp => File.WriteAllBytes(temp, bytes));
                result.Output = output;
                result.OutputBytes = bytes.Length;
                result.Width = w;
                result.Height = h;
                return result;
            }
        }

        internal static ImageOutputFormat ResolveFormat(string input, ImageOutputFormat wanted)
        {
            if (wanted != ImageOutputFormat.Same)
                return wanted;
            switch ((Path.GetExtension(input) ?? "").ToLowerInvariant())
            {
                case ".jpg":
                case ".jpeg":
                    return ImageOutputFormat.Jpeg;
                case ".bmp":
                    return ImageOutputFormat.Bmp;
                default:
                    return ImageOutputFormat.Png;
            }
        }

        internal static (int w, int h) TargetSize(int w, int h, ImageCompressOptions options)
        {
            double scale = 1;
            if (options.Resize == ImageResizeMode.MaxSide && options.MaxSide > 0 && Math.Max(w, h) > options.MaxSide)
                scale = (double)options.MaxSide / Math.Max(w, h);
            else if (options.Resize == ImageResizeMode.Percent && options.Percent > 0 && options.Percent < 100)
                scale = options.Percent / 100.0;
            return (Math.Max(1, (int)Math.Round(w * scale)), Math.Max(1, (int)Math.Round(h * scale)));
        }

        /// <summary>缩放；opaque 时铺白底（JPEG、BMP 没有透明，透明处默认会变黑）。</summary>
        private static Bitmap Resize(Bitmap source, int w, int h, bool opaque)
        {
            var bmp = new Bitmap(w, h, opaque ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                if (opaque)
                    g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                using (var attrs = new ImageAttributes())
                {
                    attrs.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(source, new Rectangle(0, 0, w, h), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attrs);
                }
            }
            return bmp;
        }

        private static byte[] Encode(Bitmap bmp, ImageOutputFormat format, int quality)
        {
            using (var ms = new MemoryStream())
            {
                if (format == ImageOutputFormat.Jpeg)
                    ImageFiles.SaveJpeg(bmp, ms, quality);
                else if (format == ImageOutputFormat.Bmp)
                    bmp.Save(ms, ImageFormat.Bmp);
                else
                    bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        /// <summary>压到 maxBytes 以内：先在 [10, quality] 里二分找最高的质量；质量 10 还超就把尺寸缩小 15% 再试。</summary>
        private static byte[] FitJpeg(Bitmap source, int w, int h, long maxBytes, int quality, out int outW, out int outH, out bool over)
        {
            byte[] best = null;
            for (var round = 0; round < 12; round++)
            {
                using (var resized = Resize(source, w, h, true))
                {
                    int lo = 10, hi = quality;
                    byte[] fit = null;
                    var smallest = Encode(resized, ImageOutputFormat.Jpeg, lo);
                    if (smallest.Length <= maxBytes)
                    {
                        fit = smallest;
                        while (lo < hi)
                        {
                            var mid = (lo + hi + 1) / 2;
                            var bytes = Encode(resized, ImageOutputFormat.Jpeg, mid);
                            if (bytes.Length <= maxBytes)
                            {
                                fit = bytes;
                                lo = mid;
                            }
                            else
                            {
                                hi = mid - 1;
                            }
                        }
                    }
                    best = fit ?? smallest;
                    if (fit != null || w <= 32 || h <= 32)
                    {
                        outW = w;
                        outH = h;
                        over = fit == null;
                        return best;
                    }
                }
                w = Math.Max(1, (int)(w * 0.85));
                h = Math.Max(1, (int)(h * 0.85));
            }
            outW = w;
            outH = h;
            over = true;
            return best;
        }
    }
}
