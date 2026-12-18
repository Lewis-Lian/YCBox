using System.Drawing;
using Xunit;
using YCBox.Core.IdPhoto;

namespace YCBox.Core.Tests
{
    /// <summary>我的应用 → 证件照：纯色背景换底、裁剪、6 寸排版。</summary>
    public class IdPhotoTests
    {
        private static readonly Color Wall = Color.FromArgb(70, 140, 220);
        private static readonly Color Skin = Color.FromArgb(230, 190, 160);
        private static readonly Color Shirt = Color.FromArgb(40, 40, 40);

        /// <summary>蓝墙前的“人”：椭圆的脸 + 下面的衣服，脸中间有一块和墙同色的“发卡”（不和四周相连，不能被抠掉）。</summary>
        private static Bitmap Portrait(int w = 200, int h = 260)
        {
            var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Wall);
                using (var skin = new SolidBrush(Skin))
                    g.FillEllipse(skin, 60, 40, 80, 100);
                using (var shirt = new SolidBrush(Shirt))
                    g.FillRectangle(shirt, 30, 150, 140, 110);
                using (var clip = new SolidBrush(Wall))
                    g.FillRectangle(clip, 95, 70, 10, 10);
            }
            return bmp;
        }

        [Fact]
        public void DetectsWallColor()
        {
            using (var bmp = Portrait())
            {
                var bg = BackgroundReplacer.EstimateBackground(PixelImage.FromBitmap(bmp));
                Assert.Equal(Wall.ToArgb(), bg.ToArgb());
            }
        }

        [Fact]
        public void ReplacesOnlyTheConnectedBackground()
        {
            using (var bmp = Portrait())
            {
                var px = PixelImage.FromBitmap(bmp);
                var mask = BackgroundReplacer.BuildMask(px, BackgroundReplacer.EstimateBackground(px), BackgroundReplacer.DefaultTolerance);
                Assert.True(mask.LooksSolid);

                var white = Color.White;
                var result = BackgroundReplacer.Compose(px, mask, white);
                Assert.Equal(white.ToArgb(), Pixel(result, 5, 5).ToArgb());          // 墙
                Assert.Equal(Skin.ToArgb(), Pixel(result, 100, 110).ToArgb());       // 脸
                Assert.Equal(Shirt.ToArgb(), Pixel(result, 100, 200).ToArgb());      // 衣服
                Assert.Equal(Wall.ToArgb(), Pixel(result, 100, 75).ToArgb());        // 脸上和墙同色的小块不动
            }
        }

        [Fact]
        public void KeepsFairSkinInFrontOfLightWall()
        {
            // 浅灰墙和白皙的皮肤颜色很接近：脸不能被当成背景换掉
            var wall = Color.FromArgb(236, 238, 240);
            var skin = Color.FromArgb(232, 192, 165);
            using (var bmp = new Bitmap(200, 260))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(wall);
                    using (var b = new SolidBrush(skin))
                        g.FillEllipse(b, 50, 40, 100, 130);
                    using (var b = new SolidBrush(Shirt))
                        g.FillRectangle(b, 30, 180, 140, 80);
                }
                var px = PixelImage.FromBitmap(bmp);
                var mask = BackgroundReplacer.BuildMask(px, BackgroundReplacer.EstimateBackground(px), BackgroundReplacer.DefaultTolerance);
                var result = BackgroundReplacer.Compose(px, mask, Color.FromArgb(67, 142, 219));
                Assert.Equal(Color.FromArgb(67, 142, 219).ToArgb(), Pixel(result, 5, 5).ToArgb());
                Assert.Equal(skin.ToArgb(), Pixel(result, 100, 105).ToArgb());
                Assert.Equal(skin.ToArgb(), Pixel(result, 60, 105).ToArgb());   // 靠近脸的边上也还是皮肤
            }
        }

        [Fact]
        public void HairEdgeLosesTheOldWallColor()
        {
            // 白墙前的深色头发，边缘一圈是头发和白墙的混合色（抗锯齿 + 模糊）：换成蓝底后边缘不能发白
            var wall = Color.FromArgb(245, 245, 245);
            var hair = Color.FromArgb(35, 28, 25);
            var blue = Color.FromArgb(67, 142, 219);
            using (var bmp = new Bitmap(240, 300))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(wall);
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    // 由外到内越来越实的几圈，模拟发梢的半透明
                    for (var k = 0; k < 6; k++)
                        using (var b = new SolidBrush(Color.FromArgb(60 + k * 35, hair)))
                            g.FillEllipse(b, 50 + k * 2, 40 + k * 2, 140 - k * 4, 180 - k * 4);
                    using (var b = new SolidBrush(hair))
                        g.FillEllipse(b, 62, 52, 116, 156);
                    using (var b = new SolidBrush(Shirt))
                        g.FillRectangle(b, 30, 230, 180, 70);
                }
                var px = PixelImage.FromBitmap(bmp);
                var mask = BackgroundReplacer.BuildMask(px, BackgroundReplacer.EstimateBackground(px), BackgroundReplacer.DefaultTolerance);
                var result = BackgroundReplacer.Compose(px, mask, blue);
                // 从左往右穿过头发边缘：每个像素都应该在蓝和发色之间，不能比两者都亮（白边）
                for (var x = 40; x < 70; x++)
                {
                    var c = Pixel(result, x, 130);
                    var brightness = c.R + c.G + c.B;
                    Assert.True(brightness <= blue.R + blue.G + blue.B + 12, "x=" + x + " 出现白边：" + c);
                }
                Assert.Equal(hair.ToArgb(), Pixel(result, 120, 130).ToArgb());
            }
        }

        [Fact]
        public void WarnsWhenBackgroundIsBusy()
        {
            using (var bmp = new Bitmap(120, 160))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    // 杂乱的背景：彩色条纹
                    var colors = new[] { Color.Red, Color.Green, Color.Yellow, Color.Purple, Color.Orange };
                    for (var i = 0; i < 12; i++)
                        using (var b = new SolidBrush(colors[i % colors.Length]))
                            g.FillRectangle(b, i * 10, 0, 10, 160);
                }
                var px = PixelImage.FromBitmap(bmp);
                var mask = BackgroundReplacer.BuildMask(px, BackgroundReplacer.EstimateBackground(px), BackgroundReplacer.DefaultTolerance);
                Assert.False(mask.LooksSolid);
            }
        }

        [Fact]
        public void RendersExactPixelSizeAndFillsOutside()
        {
            using (var bmp = Portrait())
            {
                var spec = IdPhotoSpec.Common[0];
                // 裁剪范围比原图还宽：两边用背景色填
                using (var photo = IdPhotoRenderer.Render(bmp, new RectangleF(-50, 0, 300, 300 / (float)spec.Aspect), spec.WidthPx, spec.HeightPx, Color.Red, spec.Dpi))
                {
                    Assert.Equal(295, photo.Width);
                    Assert.Equal(413, photo.Height);
                    Assert.Equal(300, (int)photo.HorizontalResolution);
                    Assert.Equal(Color.Red.ToArgb(), photo.GetPixel(2, 200).ToArgb());
                }
            }
        }

        [Fact]
        public void PlansSixInchSheet()
        {
            var one = IdPhotoRenderer.PlanSheet(IdPhotoSpec.Common[0]);   // 一寸
            Assert.True(one.Count >= 8, "6 寸相纸至少排 8 张一寸");
            var two = IdPhotoRenderer.PlanSheet(IdPhotoSpec.Common[1]);   // 二寸
            Assert.True(two.Count >= 4, "6 寸相纸至少排 4 张二寸");
            using (var photo = new Bitmap(295, 413))
            using (var sheet = IdPhotoRenderer.RenderSheet(photo, one))
            {
                Assert.Equal(one.SheetWidth, sheet.Width);
                Assert.Equal(1800 * 1200, sheet.Width * sheet.Height);
            }
        }

        [Fact]
        public void SpecsAreConsistent()
        {
            foreach (var spec in IdPhotoSpec.Common)
            {
                // 像素和毫米对得上（误差 2% 以内）
                var expectedW = spec.WidthMm / 25.4 * spec.Dpi;
                Assert.InRange(spec.WidthPx, expectedW * 0.98, expectedW * 1.02);
                var expectedH = spec.HeightMm / 25.4 * spec.Dpi;
                Assert.InRange(spec.HeightPx, expectedH * 0.98, expectedH * 1.02);
            }
        }

        private static Color Pixel(PixelImage img, int x, int y)
        {
            var i = (y * img.Width + x) * 4;
            return Color.FromArgb(img.Bgra[i + 2], img.Bgra[i + 1], img.Bgra[i]);
        }
    }
}
