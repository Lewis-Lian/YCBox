using System;
using QRCoder;

namespace YCBox.Core.Qr
{
    /// <summary>容错级别：越高，二维码被遮住一部分也能扫出来，但图案越密。</summary>
    public enum QrLevel
    {
        Low,
        Medium,
        Quartile,
        High,
    }

    /// <summary>生成二维码（QRCoder，MIT）。中文按 UTF-8 编码，微信、支付宝、手机相机都能扫。</summary>
    public static class QrCodes
    {
        /// <summary>最多能放多少字（按 UTF-8 字节算，容错级别 L 时约 2900 字节）。</summary>
        public const int MaxBytes = 2900;

        /// <summary>二维码的格子（true = 黑），外面已经带 4 格白边。</summary>
        public static bool[,] Modules(string text, QrLevel level)
        {
            if (string.IsNullOrEmpty(text))
                throw new ArgumentException("没有内容。", nameof(text));
            using (var generator = new QRCodeGenerator())
            using (var data = generator.CreateQrCode(text, ToEcc(level)))
            {
                var matrix = data.ModuleMatrix;
                var size = matrix.Count;
                var modules = new bool[size, size];
                for (var y = 0; y < size; y++)
                    for (var x = 0; x < size; x++)
                        modules[y, x] = matrix[y][x];
                return modules;
            }
        }

        /// <summary>存成 PNG：每格 pixelsPerModule 像素。</summary>
        public static byte[] Png(string text, QrLevel level, int pixelsPerModule)
        {
            using (var generator = new QRCodeGenerator())
            using (var data = generator.CreateQrCode(text, ToEcc(level)))
            using (var png = new PngByteQRCode(data))
                return png.GetGraphic(Math.Max(1, pixelsPerModule));
        }

        private static QRCodeGenerator.ECCLevel ToEcc(QrLevel level)
        {
            switch (level)
            {
                case QrLevel.Low: return QRCodeGenerator.ECCLevel.L;
                case QrLevel.Quartile: return QRCodeGenerator.ECCLevel.Q;
                case QrLevel.High: return QRCodeGenerator.ECCLevel.H;
                default: return QRCodeGenerator.ECCLevel.M;
            }
        }
    }
}
