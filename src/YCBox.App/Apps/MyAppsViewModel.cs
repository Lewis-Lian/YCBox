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
            new MyAppItem("pdf", "PDF 工具", "PDF 转换、合并、拆分。",
                "PDF 转 Word · PDF 转图片 · 提取文字 · 转扫描型 · Word/Excel/PPT 转 PDF · 图片转 PDF · 合并 · 拆分",
                Icons.PdfApp, () => new PdfToolWindow()),
            new MyAppItem("idphoto", "证件照", "换底色，裁成标准尺寸。",
                "一寸 · 二寸 · 身份证 · 驾驶证 · 6 寸排版",
                Icons.IdPhoto, () => new IdPhotoWindow()),
            new MyAppItem("image", "图片压缩", "压缩、缩放、转换格式。",
                "批量处理 · 格式互转 · 限制尺寸 · 限制大小",
                Icons.Compress, () => new ImageToolWindow()),
            new MyAppItem("ocr", "图片转文字", "识别图片中的文字。",
                "粘贴截图 · 中英文 · 导出 txt · 需要 Win10 及以上",
                Icons.Ocr, () => new OcrWindow()),
            new MyAppItem("rename", "批量重命名", "批量改名，可预览、可撤销。",
                "替换 · 前后缀 · 编号 · 日期",
                Icons.Rename, () => new RenameWindow()),
            new MyAppItem("qr", "二维码生成", "文字、网址、Wi-Fi 生成二维码。",
                "实时预览 · Wi-Fi 连接 · 复制 · 保存",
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
