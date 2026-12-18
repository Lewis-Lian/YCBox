using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace YCBox.Core.IdPhoto
{
    /// <summary>一张图片的像素（每个像素 4 字节，顺序 B、G、R、A），方便直接计算，也能和 WPF、GDI+ 互转。</summary>
    public sealed class PixelImage
    {
        public PixelImage(int width, int height, byte[] bgra = null)
        {
            Width = width;
            Height = height;
            Bgra = bgra ?? new byte[width * height * 4];
        }

        public int Width { get; }
        public int Height { get; }
        public byte[] Bgra { get; }
        public int Stride => Width * 4;

        public static PixelImage FromBitmap(Bitmap bmp)
        {
            var img = new PixelImage(bmp.Width, bmp.Height);
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < bmp.Height; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, img.Bgra, y * img.Stride, img.Stride);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return img;
        }

        public Bitmap ToBitmap()
        {
            var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < Height; y++)
                    Marshal.Copy(Bgra, y * Stride, data.Scan0 + y * data.Stride, Stride);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return bmp;
        }
    }

    /// <summary>抠图结果：每个像素属于人的程度（255 = 人，0 = 背景）。</summary>
    public sealed class BackgroundMask
    {
        internal BackgroundMask(byte[] alpha, double borderShare, Color background)
        {
            Alpha = alpha;
            BorderShare = borderShare;
            Background = background;
        }

        public byte[] Alpha { get; }

        /// <summary>照片上半部分四周有多少被认成了背景（太低说明背景不是纯色，换底效果会差）。</summary>
        public double BorderShare { get; }

        /// <summary>认出来的原背景颜色。</summary>
        public Color Background { get; }

        /// <summary>背景看起来够“纯”，可以放心换底。</summary>
        public bool LooksSolid => BorderShare >= 0.7;
    }

    /// <summary>
    /// 纯色背景换底色（不用 AI 模型，Win7 也能用）：
    /// 1. 取照片上边和左右两边的颜色，取中位数当作原背景色；
    /// 2. 只从四周往里“漫水”：和背景色接近、并且和四周连成一片的才算背景，所以脸上、衣服上和背景同色的小块不会被抠掉；
    /// 3. 接近程度在两个阈值之间的算半透明（头发丝、边缘），再把边缘上残留的旧背景色减掉，换成新颜色时不会有一圈色边。
    /// 比较颜色时亮度的权重放低一些，墙上的阴影、光线不均也能认成背景。
    /// </summary>
    public static class BackgroundReplacer
    {
        /// <summary>默认容差（界面滑块 1–100）。</summary>
        public const int DefaultTolerance = 30;

        /// <summary>取照片上边和左右两边（上面 70%，下面多半是衣服）的颜色中位数。</summary>
        public static Color EstimateBackground(PixelImage img)
        {
            var rs = new List<byte>();
            var gs = new List<byte>();
            var bs = new List<byte>();
            var band = Math.Max(2, (int)(Math.Min(img.Width, img.Height) * 0.04));
            var lower = (int)(img.Height * 0.7);
            var step = Math.Max(1, Math.Max(img.Width, img.Height) / 400);
            for (var y = 0; y < lower; y += step)
            {
                for (var x = 0; x < img.Width; x += step)
                {
                    if (y >= band && x >= band && x < img.Width - band)
                        continue;
                    var i = (y * img.Width + x) * 4;
                    bs.Add(img.Bgra[i]);
                    gs.Add(img.Bgra[i + 1]);
                    rs.Add(img.Bgra[i + 2]);
                }
            }
            return Color.FromArgb(Median(rs), Median(gs), Median(bs));
        }

        private static byte Median(List<byte> values)
        {
            if (values.Count == 0)
                return 255;
            values.Sort();
            return values[values.Count / 2];
        }

        /// <summary>按容差（1–100）抠出人像。</summary>
        public static BackgroundMask BuildMask(PixelImage img, Color background, int tolerance)
        {
            tolerance = Math.Max(1, Math.Min(100, tolerance));
            int w = img.Width, h = img.Height, n = w * h;
            var t1 = 3 + tolerance * 0.6;     // 小于它：背景（漫水只走这些像素）
            var t2 = t1 * 1.5 + 6;            // 紧挨背景的一圈里：t1–t2 之间是半透明的边缘

            Ycc(background.R, background.G, background.B, out var by, out var bcb, out var bcr);
            var dist = new float[n];
            var px = img.Bgra;
            for (var i = 0; i < n; i++)
            {
                var j = i * 4;
                Ycc(px[j + 2], px[j + 1], px[j], out var y, out var cb, out var cr);
                var dy = (y - by) * 0.45;
                var dcb = cb - bcb;
                var dcr = cr - bcr;
                dist[i] = (float)Math.Sqrt(dy * dy + dcb * dcb + dcr * dcr);
            }

            // 从四周往里漫水，只经过确实像背景的像素（< t1）。
            // 不能放宽到 t2：白墙和浅色皮肤只差 30 多，放宽了会一路漫进脸里，整张脸变成半透明。
            var reached = new bool[n];
            var queue = new int[n];
            int head = 0, tail = 0;
            void Seed(int i)
            {
                if (!reached[i] && dist[i] < t1)
                {
                    reached[i] = true;
                    queue[tail++] = i;
                }
            }
            for (var x = 0; x < w; x++)
                Seed(x);                       // 下边多半是衣服，不从下边开始
            for (var y = 0; y < h; y++)
            {
                Seed(y * w);
                Seed(y * w + w - 1);
            }
            while (head < tail)
            {
                var i = queue[head++];
                int x = i % w, y = i / w;
                if (x > 0) Seed(i - 1);
                if (x < w - 1) Seed(i + 1);
                if (y > 0) Seed(i - w);
                if (y < h - 1) Seed(i + w);
            }

            // 离背景 2 像素以内的一圈是边缘（头发丝、衣服轮廓），按颜色远近给半透明
            var ring = new byte[n]; // 0 = 里面，1/2 = 离背景几像素
            for (var pass = 1; pass <= 2; pass++)
            {
                for (var i = 0; i < n; i++)
                {
                    if (reached[i] || ring[i] != 0)
                        continue;
                    int x = i % w, y = i / w;
                    bool Near(int k) => reached[k] || (ring[k] != 0 && ring[k] < pass);
                    if ((x > 0 && Near(i - 1)) || (x < w - 1 && Near(i + 1)) || (y > 0 && Near(i - w)) || (y < h - 1 && Near(i + w)))
                        ring[i] = (byte)pass;
                }
            }

            var alpha = new byte[n];
            for (var i = 0; i < n; i++)
            {
                if (reached[i])
                    continue;
                if (ring[i] == 0)
                {
                    alpha[i] = 255;
                    continue;
                }
                var d = dist[i];
                alpha[i] = d >= t2 ? (byte)255 : d <= t1 ? (byte)0 : (byte)Math.Round((d - t1) / (t2 - t1) * 255);
            }
            alpha = Smooth(alpha, w, h);

            // 上面 70% 的四周有多少是背景
            int border = 0, bg = 0;
            var band = Math.Max(2, (int)(Math.Min(w, h) * 0.04));
            for (var y = 0; y < (int)(h * 0.7); y += 2)
            {
                for (var x = 0; x < w; x += 2)
                {
                    if (y >= band && x >= band && x < w - band)
                        continue;
                    border++;
                    if (alpha[y * w + x] < 128)
                        bg++;
                }
            }
            return new BackgroundMask(alpha, border == 0 ? 0 : (double)bg / border, background);
        }

        /// <summary>3×3 平均，让边缘过渡自然一点。</summary>
        private static byte[] Smooth(byte[] a, int w, int h)
        {
            var result = new byte[a.Length];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    int sum = 0, count = 0;
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        var yy = y + dy;
                        if (yy < 0 || yy >= h)
                            continue;
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var xx = x + dx;
                            if (xx < 0 || xx >= w)
                                continue;
                            sum += a[yy * w + xx];
                            count++;
                        }
                    }
                    result[y * w + x] = (byte)(sum / count);
                }
            }
            return result;
        }

        /// <summary>换成新的背景色。</summary>
        public static PixelImage Compose(PixelImage img, BackgroundMask mask, Color target)
        {
            var result = new PixelImage(img.Width, img.Height);
            var src = img.Bgra;
            var dst = result.Bgra;
            double oldR = mask.Background.R, oldG = mask.Background.G, oldB = mask.Background.B;
            double newR = target.R, newG = target.G, newB = target.B;
            for (int i = 0, n = img.Width * img.Height; i < n; i++)
            {
                var j = i * 4;
                var a = mask.Alpha[i] / 255.0;
                double r = src[j + 2], g = src[j + 1], b = src[j];
                if (a >= 1)
                {
                    dst[j] = (byte)b;
                    dst[j + 1] = (byte)g;
                    dst[j + 2] = (byte)r;
                }
                else
                {
                    // 边缘：原来的颜色 = a × 人 + (1 − a) × 旧背景，先把旧背景减掉再混新背景
                    double fr = r, fg = g, fb = b;
                    if (a > 0.15)
                    {
                        fr = Clamp((r - (1 - a) * oldR) / a);
                        fg = Clamp((g - (1 - a) * oldG) / a);
                        fb = Clamp((b - (1 - a) * oldB) / a);
                    }
                    dst[j] = (byte)Math.Round(a * fb + (1 - a) * newB);
                    dst[j + 1] = (byte)Math.Round(a * fg + (1 - a) * newG);
                    dst[j + 2] = (byte)Math.Round(a * fr + (1 - a) * newR);
                }
                dst[j + 3] = 255;
            }
            return result;
        }

        private static double Clamp(double v) => v < 0 ? 0 : v > 255 ? 255 : v;

        private static void Ycc(double r, double g, double b, out double y, out double cb, out double cr)
        {
            y = 0.299 * r + 0.587 * g + 0.114 * b;
            cb = -0.168736 * r - 0.331264 * g + 0.5 * b;
            cr = 0.5 * r - 0.418688 * g - 0.081312 * b;
        }
    }
}
