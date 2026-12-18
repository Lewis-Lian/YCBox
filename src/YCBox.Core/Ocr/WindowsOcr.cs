using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace YCBox.Core.Ocr
{
    /// <summary>一种识别语言。</summary>
    public sealed class OcrLanguage
    {
        public OcrLanguage(string tag, string name)
        {
            Tag = tag;
            Name = name;
        }

        /// <summary>“zh-Hans-CN”这类标记。</summary>
        public string Tag { get; }

        /// <summary>“中文(简体)”。</summary>
        public string Name { get; }

        public override string ToString() => Name;
    }

    /// <summary>
    /// 图片转文字：用 Windows 10 / 11 自带的文字识别（Windows.Media.Ocr），不联网、不用下载模型。
    /// Win7 / Win8 没有这个功能。所有 WinRT 的类型都放在 Impl 里，Win7 上不会去加载它们。
    /// </summary>
    public static class WindowsOcr
    {
        /// <summary>系统是 Windows 10 及以上。</summary>
        public static bool IsSupported => Environment.OSVersion.Version.Major >= 10;

        /// <summary>系统里装了哪些识别语言（中文版 Windows 一般自带中文和英文）。</summary>
        public static IReadOnlyList<OcrLanguage> Languages()
        {
            if (!IsSupported)
                return new OcrLanguage[0];
            try
            {
                return Impl.Languages();
            }
            catch (Exception ex) when (ex is TypeLoadException || ex is FileNotFoundException || ex is System.Runtime.InteropServices.COMException || ex is PlatformNotSupportedException)
            {
                return new OcrLanguage[0];
            }
        }

        /// <summary>识别一张图片（PNG / JPG / BMP 的字节）。</summary>
        public static Task<string> RecognizeAsync(byte[] image, string languageTag)
        {
            if (!IsSupported)
                throw new PlatformNotSupportedException("图片转文字要 Windows 10 或更新的系统。");
            return Impl.RecognizeAsync(image, languageTag);
        }

        /// <summary>
        /// 把一行里的词拼起来：Windows 识别中文时每个字都是一个“词”，中间会多出空格；
        /// 只有两边都是英文字母或数字时才保留空格。
        /// </summary>
        public static string JoinWords(IEnumerable<string> words)
        {
            var sb = new StringBuilder();
            foreach (var w in words.Where(w => !string.IsNullOrEmpty(w)))
            {
                if (sb.Length > 0 && IsLatin(sb[sb.Length - 1]) && IsLatin(w[0]))
                    sb.Append(' ');
                sb.Append(w);
            }
            return sb.ToString();
        }

        private static bool IsLatin(char c) => c < 0x3000 && (char.IsLetterOrDigit(c) || c == '%' || c == '$' || c == '#' || c == '@');

        private static class Impl
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static IReadOnlyList<OcrLanguage> Languages()
            {
                return Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages
                    .Select(l => new OcrLanguage(l.LanguageTag, l.NativeName))
                    .ToList();
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static async Task<string> RecognizeAsync(byte[] image, string languageTag)
            {
                var engine = string.IsNullOrEmpty(languageTag)
                    ? Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
                    : Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(languageTag));
                if (engine == null)
                    throw new InvalidOperationException("系统里没有这种语言的文字识别。可以在“设置 → 时间和语言 → 语言”里添加语言包。");

                using (var ms = new MemoryStream(image))
                {
                    var stream = ms.AsRandomAccessStream();
                    var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
                    var max = Windows.Media.Ocr.OcrEngine.MaxImageDimension;
                    Windows.Graphics.Imaging.SoftwareBitmap bitmap;
                    if (decoder.PixelWidth > max || decoder.PixelHeight > max)
                    {
                        var scale = (double)max / Math.Max(decoder.PixelWidth, decoder.PixelHeight);
                        var transform = new Windows.Graphics.Imaging.BitmapTransform
                        {
                            ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * scale),
                            ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * scale),
                            InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant,
                        };
                        bitmap = await decoder.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                            Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, transform,
                            Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation,
                            Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
                    }
                    else
                    {
                        bitmap = await decoder.GetSoftwareBitmapAsync();
                    }

                    using (bitmap)
                    {
                        var result = await engine.RecognizeAsync(bitmap);
                        var text = new StringBuilder();
                        foreach (var line in result.Lines)
                            text.AppendLine(JoinWords(line.Words.Select(w => w.Text)));
                        return text.ToString().TrimEnd();
                    }
                }
            }
        }
    }
}
