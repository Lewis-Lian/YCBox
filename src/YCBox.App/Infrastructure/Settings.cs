using YCBox.Core;

namespace YCBox.App.Infrastructure
{
    /// <summary>当前设置（整个程序一份）。截图模式用默认值、不保存，免得碰到本机的设置。</summary>
    internal static class Settings
    {
        private static AppSettings _current;

        public static AppSettings Current => _current ?? (_current = Capture.CaptureMode.IsActive ? new AppSettings() : AppSettings.Load());

        public static void Save()
        {
            if (!Capture.CaptureMode.IsActive)
                Current.Save();
        }
    }
}
