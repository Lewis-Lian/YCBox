using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace YCBox.Core.Imaging
{
    /// <summary>读图片、存图片的公共部分（证件照、图片压缩、PDF 工具共用），只用 .NET 自带的 GDI+，Win7 也能用。</summary>
    public static class ImageFiles
    {
        /// <summary>GDI+ 能读的格式。</summary>
        public static readonly string[] ReadableExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };

        /// <summary>
        /// 读图片并按 EXIF“方向”转正（手机照片常常像素是横着存的），转成 32 位 ARGB。
        /// maxSide &gt; 0 时长边缩到不超过它（大照片处理起来快，也省内存）。
        /// 文件读完就关，不会占着原文件。
        /// </summary>
        public static Bitmap LoadUpright(string path, int maxSide = 0)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new InvalidDataException("读不了 " + Path.GetFileName(path) + "：" + ex.Message, ex);
            }

            try
            {
                using (var stream = new MemoryStream(bytes))
                using (var img = Image.FromStream(stream, false, false))
                {
                    var flip = ExifFlip(img);
                    var w = img.Width;
                    var h = img.Height;
                    var scale = maxSide > 0 && Math.Max(w, h) > maxSide ? (double)maxSide / Math.Max(w, h) : 1.0;
                    var tw = Math.Max(1, (int)Math.Round(w * scale));
                    var th = Math.Max(1, (int)Math.Round(h * scale));
                    var bmp = new Bitmap(tw, th, PixelFormat.Format32bppArgb);
                    bmp.SetResolution(96, 96);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        using (var attrs = new ImageAttributes())
                        {
                            attrs.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(img, new Rectangle(0, 0, tw, th), 0, 0, w, h, GraphicsUnit.Pixel, attrs);
                        }
                    }
                    if (flip != RotateFlipType.RotateNoneFlipNone)
                        bmp.RotateFlip(flip);
                    return bmp;
                }
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException(Path.GetFileName(path) + " 不是能识别的图片（支持 JPG、PNG、BMP、GIF、TIFF）。", ex);
            }
            catch (OutOfMemoryException ex)
            {
                // GDI+ 读到损坏或不支持的图片时报的就是“内存不足”
                throw new InvalidDataException(Path.GetFileName(path) + " 打不开，可能已经损坏或格式不支持。", ex);
            }
        }

        /// <summary>EXIF 方向标记对应的转法；没有标记返回不转。</summary>
        public static RotateFlipType ExifFlip(Image img)
        {
            const int orientationId = 0x0112;
            if (!img.PropertyIdList.Contains(orientationId))
                return RotateFlipType.RotateNoneFlipNone;
            var item = img.GetPropertyItem(orientationId);
            if (item?.Value == null || item.Value.Length < 2)
                return RotateFlipType.RotateNoneFlipNone;
            switch (BitConverter.ToUInt16(item.Value, 0))
            {
                case 2: return RotateFlipType.RotateNoneFlipX;
                case 3: return RotateFlipType.Rotate180FlipNone;
                case 4: return RotateFlipType.Rotate180FlipX;
                case 5: return RotateFlipType.Rotate90FlipX;
                case 6: return RotateFlipType.Rotate90FlipNone;
                case 7: return RotateFlipType.Rotate270FlipX;
                case 8: return RotateFlipType.Rotate270FlipNone;
                default: return RotateFlipType.RotateNoneFlipNone;
            }
        }

        /// <summary>存成 JPEG（quality 1–100）。</summary>
        public static void SaveJpeg(Image image, Stream stream, long quality)
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using (var parameters = new EncoderParameters(1))
            {
                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Math.Max(1L, Math.Min(100L, quality)));
                image.Save(stream, codec, parameters);
            }
        }

        public static void SaveJpeg(Image image, string path, long quality)
        {
            using (var fs = File.Create(path))
                SaveJpeg(image, fs, quality);
        }
    }
}
