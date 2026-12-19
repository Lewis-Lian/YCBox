namespace YCBox.App.Apps
{
    /// <summary>“办公应用”里用的 20×20 线条图标（Win7 没有图标字体，全部用路径画）。</summary>
    internal static class Icons
    {
        private const string Page = "M 5,2.5 H 11.5 L 15.5,6.5 V 17.5 H 5 Z M 11.5,2.5 V 6.5 H 15.5 ";

        /// <summary>转为 Word：纸上一个 W。</summary>
        public const string Word = Page + "M 7.3,9.5 L 8.4,14.5 L 10.25,11 L 12.1,14.5 L 13.2,9.5";

        /// <summary>转为图片：山和太阳。</summary>
        public const string Picture = "M 4,3.5 H 16 A 1,1 0 0 1 17,4.5 V 15.5 A 1,1 0 0 1 16,16.5 H 4 A 1,1 0 0 1 3,15.5 V 4.5 A 1,1 0 0 1 4,3.5 Z M 3,13.5 L 7.5,9 L 11,12.5 L 13,10.5 L 17,14.5 M 13.5,7 A 1.2,1.2 0 1 1 13.499,6.99";

        /// <summary>提取文字：纸上一个 T。</summary>
        public const string Text = Page + "M 7.5,9.5 H 13 M 10.25,9.5 V 15";

        /// <summary>扫描型：四个角 + 扫描线。</summary>
        public const string Scan = "M 3,7 V 4 A 1,1 0 0 1 4,3 H 7 M 13,3 H 16 A 1,1 0 0 1 17,4 V 7 M 17,13 V 16 A 1,1 0 0 1 16,17 H 13 M 7,17 H 4 A 1,1 0 0 1 3,16 V 13 M 2.5,10 H 17.5";

        /// <summary>Word 文档：纸上几行字。</summary>
        public const string Document = Page + "M 7.5,9.5 H 13 M 7.5,12 H 13 M 7.5,14.5 H 11";

        /// <summary>Excel：表格。</summary>
        public const string Sheet = "M 4,3.5 H 16 A 1,1 0 0 1 17,4.5 V 15.5 A 1,1 0 0 1 16,16.5 H 4 A 1,1 0 0 1 3,15.5 V 4.5 A 1,1 0 0 1 4,3.5 Z M 3,7.5 H 17 M 3,12 H 17 M 8,3.5 V 16.5";

        /// <summary>PPT：幻灯片 + 柱状图。</summary>
        public const string Slides = "M 3.5,4 H 16.5 V 13.5 H 3.5 Z M 10,13.5 V 16.5 M 7.5,16.5 H 12.5 M 7,11 V 9.5 M 10,11 V 7 M 13,11 V 8.5";

        /// <summary>图片转 PDF：两张叠着的图片。</summary>
        public const string Images = "M 6.5,3 H 16 A 1,1 0 0 1 17,4 V 12 M 4,5.5 H 13.5 A 1,1 0 0 1 14.5,6.5 V 16 A 1,1 0 0 1 13.5,17 H 4 A 1,1 0 0 1 3,16 V 6.5 A 1,1 0 0 1 4,5.5 Z M 3,14.5 L 6.5,11 L 9,13.5 L 10.5,12 L 14.5,16";

        /// <summary>合并：两页并成一页。</summary>
        public const string Merge = "M 3,3 H 8 V 9 H 3 Z M 12,3 H 17 V 9 H 12 Z M 5.5,9 V 11 H 14.5 V 9 M 10,11 V 17 M 7.8,14.8 L 10,17 L 12.2,14.8";

        /// <summary>拆分：一页分成两页。</summary>
        public const string Split = "M 7.5,3 H 12.5 V 8.5 H 7.5 Z M 10,8.5 V 11 M 5.5,13 V 11 H 14.5 V 13 M 3,13 H 8 V 17 H 3 Z M 12,13 H 17 V 17 H 12 Z";

        /// <summary>首页：房子。</summary>
        public const string Home = "M 3,9.5 L 10,3.5 L 17,9.5 M 5,8 V 16.5 H 15 V 8 M 8.5,16.5 V 12 H 11.5 V 16.5";

        /// <summary>PDF 工具（办公应用里的卡片）：纸 + PDF 折角 + 箭头。</summary>
        public const string PdfApp = Page + "M 7.5,12.5 H 13 M 11,10.5 L 13,12.5 L 11,14.5";

        /// <summary>证件照：相框里一个人。</summary>
        public const string IdPhoto = "M 4,3 H 16 A 1,1 0 0 1 17,4 V 16 A 1,1 0 0 1 16,17 H 4 A 1,1 0 0 1 3,16 V 4 A 1,1 0 0 1 4,3 Z M 12.5,8.5 A 2.5,2.5 0 1 1 12.499,8.49 M 5.5,17 C 6,13.6 8,12.6 10,12.6 C 12,12.6 14,13.6 14.5,17";

        /// <summary>图片压缩：图片 + 向内的箭头。</summary>
        public const string Compress = "M 4,3.5 H 16 A 1,1 0 0 1 17,4.5 V 15.5 A 1,1 0 0 1 16,16.5 H 4 A 1,1 0 0 1 3,15.5 V 4.5 A 1,1 0 0 1 4,3.5 Z M 6.5,7 L 9,9.5 M 9,7 V 9.5 H 6.5 M 13.5,13 L 11,10.5 M 11,13 V 10.5 H 13.5";

        /// <summary>图片转文字：取景框里几行字。</summary>
        public const string Ocr = "M 3,7 V 4 A 1,1 0 0 1 4,3 H 7 M 13,3 H 16 A 1,1 0 0 1 17,4 V 7 M 17,13 V 16 A 1,1 0 0 1 16,17 H 13 M 7,17 H 4 A 1,1 0 0 1 3,16 V 13 M 6.5,7.5 H 13.5 M 10,7.5 V 13";

        /// <summary>批量重命名：文本框里的光标。</summary>
        public const string Rename = "M 2.5,6.5 H 13 M 2.5,13.5 H 13 M 2.5,6.5 V 13.5 M 15,4 V 16 M 13.5,4 H 16.5 M 13.5,16 H 16.5 M 5.5,10 H 10";

        /// <summary>二维码：三个定位角 + 几个小块。</summary>
        public const string Qr = "M 3,3 H 8 V 8 H 3 Z M 12,3 H 17 V 8 H 12 Z M 3,12 H 8 V 17 H 3 Z M 12,12 H 13.5 V 13.5 H 12 Z M 15.5,15.5 H 17 V 17 H 15.5 Z M 15.5,12 H 17 V 13.5 H 15.5 Z M 12,15.5 H 13.5 V 17 H 12 Z";

        /// <summary>添加文件：纸 + 加号。</summary>
        public const string AddFile = Page + "M 10.25,9 V 15 M 7.25,12 H 13.25";
    }
}
