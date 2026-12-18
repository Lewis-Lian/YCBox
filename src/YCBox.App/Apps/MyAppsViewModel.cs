using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>“我的应用”页上的一张卡片。</summary>
    public sealed class MyAppItem
    {
        public MyAppItem(string key, string name, string summary, string features, string icon, Func<Window> create)
        {
            Key = key;
            Name = name;
            Summary = summary;
            Features = features;
            Icon = icon;
            OpenCommand = new RelayCommand(_ => AppWindows.Show(key, create));
        }

        public string Key { get; }
        public string Name { get; }

        /// <summary>一句话说明。</summary>
        public string Summary { get; }

        /// <summary>能做哪些事（灰色小字）。</summary>
        public string Features { get; }

        public string Icon { get; }
        public ICommand OpenCommand { get; }
    }

    /// <summary>“我的应用”页：实用小工具，点开是独立窗口，都在本机运行。</summary>
    public sealed class MyAppsViewModel : ObservableObject
    {
        public IReadOnlyList<MyAppItem> Apps { get; } = new[]
        {
            new MyAppItem("pdf", "PDF 工具", "PDF 和 Word、图片互相转换，合并、拆分 PDF。",
                "PDF 转 Word · PDF 转图片 · 提取文字 · 转扫描型 · Word/Excel/PPT 转 PDF · 图片转 PDF · 合并 · 拆分",
                Icons.PdfApp, () => new PdfToolWindow()),
            new MyAppItem("idphoto", "证件照", "纯色背景前拍的照片换成白底、蓝底、红底，裁成标准尺寸。",
                "一寸 · 二寸 · 小一寸 · 身份证 / 社保卡 · 驾驶证等 · 6 寸相纸排版冲印",
                Icons.IdPhoto, () => new IdPhotoWindow()),
            new MyAppItem("image", "图片压缩", "照片变小、改尺寸、改格式，可以限制文件大小。",
                "批量处理 · JPG / PNG / BMP 互转 · 长边限制 · 不超过多少 KB · 自动转正",
                Icons.Compress, () => new ImageToolWindow()),
            new MyAppItem("ocr", "图片转文字", "截图、照片里的字认出来，修改后复制。",
                "Ctrl + V 粘贴截图 · 中文、英文 · 存成 txt · 不联网（需要 Windows 10 / 11）",
                Icons.Ocr, () => new OcrWindow()),
            new MyAppItem("rename", "批量重命名", "一批文件统一改名，先预览再改，改错能撤销。",
                "替换文字 · 加前后缀 · 统一编号 · 按修改日期 · 重名检查",
                Icons.Rename, () => new RenameWindow()),
            new MyAppItem("qr", "二维码生成", "文字、网址、Wi-Fi 做成二维码，手机一扫就能用。",
                "边输边预览 · Wi-Fi 扫码连接 · 复制到微信 · 保存图片",
                Icons.Qr, () => new QrCodeWindow()),
        };

        internal void OnShown()
        {
        }
    }

    /// <summary>每个小工具只开一个窗口：已经开着就切到前面。</summary>
    internal static class AppWindows
    {
        private static readonly Dictionary<string, Window> Open = new Dictionary<string, Window>();

        public static void Show(string key, Func<Window> create)
        {
            if (Open.TryGetValue(key, out var existing))
            {
                if (existing.WindowState == WindowState.Minimized)
                    existing.WindowState = WindowState.Normal;
                existing.Activate();
                return;
            }
            var window = create();
            Open[key] = window;
            window.Closed += (s, e) => Open.Remove(key);
            window.Show();
            window.Activate();
        }
    }
}
