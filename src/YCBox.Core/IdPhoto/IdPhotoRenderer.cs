using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace YCBox.Core.IdPhoto
{
    /// <summary>按选好的范围裁出证件照，以及排到 6 寸相纸上打印。</summary>
    public static class IdPhotoRenderer
    {
        /// <summary>6 寸相纸：4×6 英寸（约 102×152 毫米），按 300 dpi 是 1800×1200 像素。</summary>
        public const int SheetLong = 1800;
        public const int SheetShort = 1200;
        public const int SheetDpi = 300;

        /// <summary>
        /// 把 image 里 crop 这块（原图像素坐标，可以超出原图，超出部分用 fill 填）缩放成 width×height。
        /// </summary>
        public static Bitmap Render(Bitmap image, RectangleF crop, int width, int height, Color fill, int dpi)
        {
            if (crop.Width <= 0 || crop.Height <= 0)
                throw new ArgumentException("裁剪范围不对。", nameof(crop));
            var result = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            result.SetResolution(dpi, dpi);
            using (var g = Graphics.FromImage(result))
            {
                g.Clear(fill);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                var sx = width / crop.Width;
                var sy = height / crop.Height;
                var dest = new RectangleF(-crop.X * sx, -crop.Y * sy, image.Width * sx, image.Height * sy);
                using (var attrs = new ImageAttributes())
                {
                    // 防止缩放时边上出现半透明的灰边
                    attrs.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(image, new[] { dest.Location, new PointF(dest.Right, dest.Top), new PointF(dest.Left, dest.Bottom) },
                        new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel, attrs);
                }
            }
            return result;
        }

        /// <summary>一张 6 寸相纸能排几张：横放、竖放取多的那种。</summary>
        public static SheetLayout PlanSheet(IdPhotoSpec spec)
        {
            var pw = IdPhotoSpec.MmToPx(spec.WidthMm, SheetDpi);
            var ph = IdPhotoSpec.MmToPx(spec.HeightMm, SheetDpi);
            var landscape = Plan(pw, ph, SheetLong, SheetShort);
            var portrait = Plan(pw, ph, SheetShort, SheetLong);
            return portrait.Count > landscape.Count ? portrait : landscape;
        }

        private static SheetLayout Plan(int pw, int ph, int sheetW, int sheetH)
        {
            const int margin = 48;  // 约 4 毫米：照相馆的冲印机四边会裁掉一点
            const int gap = 30;     // 约 2.5 毫米：方便剪
            var cols = Math.Max(0, (sheetW - 2 * margin + gap) / (pw + gap));
            var rows = Math.Max(0, (sheetH - 2 * margin + gap) / (ph + gap));
            return new SheetLayout(sheetW, sheetH, pw, ph, cols, rows, gap);
        }

        /// <summary>把一张证件照按 layout 排满 6 寸相纸（白底，每张外面一圈浅灰裁切线）。</summary>
        public static Bitmap RenderSheet(Bitmap photo, SheetLayout layout)
        {
            var sheet = new Bitmap(layout.SheetWidth, layout.SheetHeight, PixelFormat.Format24bppRgb);
            sheet.SetResolution(SheetDpi, SheetDpi);
            using (var g = Graphics.FromImage(sheet))
            using (var line = new Pen(Color.FromArgb(200, 200, 200), 1))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                var totalW = layout.Columns * layout.PhotoWidth + (layout.Columns - 1) * layout.Gap;
                var totalH = layout.Rows * layout.PhotoHeight + (layout.Rows - 1) * layout.Gap;
                var left = (layout.SheetWidth - totalW) / 2;
                var top = (layout.SheetHeight - totalH) / 2;
                for (var r = 0; r < layout.Rows; r++)
                {
                    for (var c = 0; c < layout.Columns; c++)
                    {
                        var x = left + c * (layout.PhotoWidth + layout.Gap);
                        var y = top + r * (layout.PhotoHeight + layout.Gap);
                        g.DrawImage(photo, new Rectangle(x, y, layout.PhotoWidth, layout.PhotoHeight));
                        g.DrawRectangle(line, x - 1, y - 1, layout.PhotoWidth + 1, layout.PhotoHeight + 1);
                    }
                }
            }
            return sheet;
        }
    }

    /// <summary>6 寸相纸上怎么排。</summary>
    public sealed class SheetLayout
    {
        public SheetLayout(int sheetWidth, int sheetHeight, int photoWidth, int photoHeight, int columns, int rows, int gap)
        {
            SheetWidth = sheetWidth;
            SheetHeight = sheetHeight;
            PhotoWidth = photoWidth;
            PhotoHeight = photoHeight;
            Columns = columns;
            Rows = rows;
            Gap = gap;
        }

        public int SheetWidth { get; }
        public int SheetHeight { get; }
        public int PhotoWidth { get; }
        public int PhotoHeight { get; }
        public int Columns { get; }
        public int Rows { get; }
        public int Gap { get; }
        public int Count => Columns * Rows;
    }
}
