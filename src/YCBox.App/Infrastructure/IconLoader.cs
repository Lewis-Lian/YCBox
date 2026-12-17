using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace YCBox.App.Infrastructure
{
    /// <summary>
    /// 在列表显示出来之后再逐个加载程序图标。系统取图标的函数要在 STA 线程上调用，
    /// 而且个别软件的图标扩展会卡住不返回：每个图标单独限时，超时就放弃（保留通用图标），列表不会因此卡在“正在读取”。
    /// </summary>
    internal static class IconLoader
    {
        private const int TimeoutMs = 2000;

        /// <summary>依次加载；每取到一个就在界面线程上调用 apply。generation 变了（列表重新读取过）就停止。</summary>
        public static void LoadInBackground<T>(IList<T> items, Func<T, string> pathOf, Action<T, ImageSource> apply, Func<bool> stillCurrent)
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var list = new List<T>(items);
            Task.Run(() =>
            {
                foreach (var item in list)
                {
                    if (!stillCurrent())
                        return;
                    var icon = Load(pathOf(item));
                    if (icon == null)
                        continue;
                    dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (stillCurrent())
                            apply(item, icon);
                    }), DispatcherPriority.Background);
                }
            });
        }

        /// <summary>在一个新的 STA 线程上取图标，超时返回 null（那个线程是后台线程，卡住也不影响退出）。</summary>
        private static ImageSource Load(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            ImageSource result = null;
            var thread = new Thread(() =>
            {
                try
                {
                    // 商店应用的图标是包里的 PNG 图片，直接读图；其他是程序文件，取它的图标
                    result = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? LoadPng(path) : ShellIcons.ForProgram(path);
                }
                catch (Exception)
                {
                }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return thread.Join(TimeoutMs) ? result : null;
        }

        private static ImageSource LoadPng(string path)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 64;
            image.EndInit();
            image.Freeze();
            return image;
        }
    }
}
