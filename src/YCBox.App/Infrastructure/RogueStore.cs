using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RogueCleanerV2;

namespace YCBox.App.Infrastructure
{
    /// <summary>
    /// 流氓软件克星（third_party/RogueCleaner）的数据目录：清理备份、恢复记录、报告、日志。
    /// 上游放在 exe 旁边的“流氓软件克星数据”；YCBox 放到 %LocalAppData%\YCBox\流氓软件克星数据（目录结构不变）。
    /// “流氓软件”和“右键菜单”两页共用，恢复中心也共用。
    /// </summary>
    internal static class RogueStore
    {
        private static readonly Lazy<DataStore> _store = new Lazy<DataStore>(() =>
        {
            // 上游只提供“按 exe 位置建目录”：给它一个假想的 exe 路径，数据目录就落在 %LocalAppData%\YCBox 下
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox");
            var store = DataStore.CreateForExecutable(Path.Combine(root, "YCBox.exe"));
            store.Ensure();
            Logger.Initialize(store);
            return store;
        });

        public static DataStore Store => _store.Value;

        private static readonly ConditionalWeakTable<System.Drawing.Image, ImageSource> _icons = new ConditionalWeakTable<System.Drawing.Image, ImageSource>();

        /// <summary>上游给的 System.Drawing 图标 → WPF 图片（同一张图只转一次）。</summary>
        public static ImageSource ToImageSource(System.Drawing.Image image)
        {
            if (image == null)
                return null;
            return _icons.GetValue(image, Convert);
        }

        /// <summary>经 PNG 转换：GetHbitmap 会丢掉透明通道（图标变黑底）。</summary>
        private static ImageSource Convert(System.Drawing.Image image)
        {
            try
            {
                using (var stream = new MemoryStream())
                {
                    lock (image)
                        image.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                    stream.Position = 0;
                    var source = new BitmapImage();
                    source.BeginInit();
                    source.CacheOption = BitmapCacheOption.OnLoad;
                    source.StreamSource = stream;
                    source.EndInit();
                    source.Freeze();
                    return source;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
