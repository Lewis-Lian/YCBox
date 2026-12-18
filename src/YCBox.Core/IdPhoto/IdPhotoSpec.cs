using System;
using System.Collections.Generic;

namespace YCBox.Core.IdPhoto
{
    /// <summary>一种证件照尺寸。</summary>
    public sealed class IdPhotoSpec
    {
        public IdPhotoSpec(string name, double widthMm, double heightMm, int widthPx, int heightPx, int dpi, string note = null)
        {
            Name = name;
            WidthMm = widthMm;
            HeightMm = heightMm;
            WidthPx = widthPx;
            HeightPx = heightPx;
            Dpi = dpi;
            Note = note;
        }

        public string Name { get; }
        public double WidthMm { get; }
        public double HeightMm { get; }

        /// <summary>电子版的像素尺寸（网上报名一般要这个）。</summary>
        public int WidthPx { get; }
        public int HeightPx { get; }

        /// <summary>电子版写进文件的分辨率。</summary>
        public int Dpi { get; }

        /// <summary>补充说明（哪些证件用这个尺寸）。</summary>
        public string Note { get; }

        /// <summary>宽 / 高。</summary>
        public double Aspect => (double)WidthPx / HeightPx;

        /// <summary>下拉框里显示的说明：“25×35 毫米 · 295×413 像素”。</summary>
        public string SizeText => Format(WidthMm) + "×" + Format(HeightMm) + " 毫米 · " + WidthPx + "×" + HeightPx + " 像素";

        public override string ToString() => Name;

        private static string Format(double mm) => Math.Abs(mm - Math.Round(mm)) < 0.01 ? ((int)Math.Round(mm)).ToString() : mm.ToString("0.#");

        /// <summary>按毫米和 dpi 算像素。</summary>
        public static int MmToPx(double mm, int dpi) => (int)Math.Round(mm / 25.4 * dpi);

        /// <summary>
        /// 常用尺寸。像素按 300 dpi 换算（照相馆和各类报名网站通用的算法）；
        /// 身份证、社保卡按公安部《居民身份证制证用数字相片技术标准》（GA 461）是 358×441 像素、350 dpi。
        /// </summary>
        public static IReadOnlyList<IdPhotoSpec> Common { get; } = new[]
        {
            new IdPhotoSpec("一寸", 25, 35, 295, 413, 300, "简历、毕业证、各类报名常用"),
            new IdPhotoSpec("二寸", 35, 49, 413, 579, 300, "部分简历、资格证"),
            new IdPhotoSpec("小一寸", 22, 32, 260, 378, 300, "驾驶证、部分证件"),
            new IdPhotoSpec("小二寸", 35, 45, 413, 531, 300, "护照、部分签证"),
            new IdPhotoSpec("大一寸", 33, 48, 390, 567, 300, "港澳通行证、部分护照"),
            new IdPhotoSpec("身份证 / 社保卡", 26, 32, 358, 441, 350, "公安部标准，白底"),
            new IdPhotoSpec("驾驶证", 22, 32, 260, 378, 300, "白底"),
            new IdPhotoSpec("护照 / 通行证", 33, 48, 390, 567, 300, "白底，出入境办证一般现场拍"),
        };
    }

    /// <summary>证件照常用的背景颜色。</summary>
    public sealed class IdPhotoColor
    {
        public IdPhotoColor(string name, byte r, byte g, byte b)
        {
            Name = name;
            R = r;
            G = g;
            B = b;
        }

        public string Name { get; }
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }

        public string Hex => "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2");

        /// <summary>白、蓝、红是最常用的三种；蓝、红用照相馆常用的色值。</summary>
        public static IReadOnlyList<IdPhotoColor> Common { get; } = new[]
        {
            new IdPhotoColor("白色", 255, 255, 255),
            new IdPhotoColor("蓝色", 67, 142, 219),
            new IdPhotoColor("红色", 255, 0, 0),
            new IdPhotoColor("深蓝", 30, 85, 160),
            new IdPhotoColor("浅灰", 235, 235, 235),
        };
    }
}
