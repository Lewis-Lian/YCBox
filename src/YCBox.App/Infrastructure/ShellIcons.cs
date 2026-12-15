using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YCBox.Core.Space;

namespace YCBox.App.Infrastructure
{
    /// <summary>系统的小图标（按扩展名缓存，不读取文件本身）。</summary>
    internal static class ShellIcons
    {
        private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        /// <summary>启动项用的通用程序图标（按扩展名），后台线程也会用到，单独加锁。</summary>
        private static readonly Dictionary<string, ImageSource> ProgramCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static ImageSource For(SpaceNode node)
        {
            if (node == null)
                return null;
            var key = node.IsDirectory ? "*folder" : node.IsSmallFiles ? "*file" : node.Extension;
            if (Cache.TryGetValue(key, out var icon))
                return icon;
            icon = Load(node.IsDirectory ? "folder" : "file" + (node.IsSmallFiles ? "" : node.Extension), node.IsDirectory);
            Cache[key] = icon;
            return icon;
        }

        /// <summary>程序文件自己的图标（32px）。文件不存在或读不出时用同类文件的通用图标。可以在后台线程调用。</summary>
        public static ImageSource ForProgram(string path)
        {
            var exists = false;
            try
            {
                exists = !string.IsNullOrEmpty(path) && System.IO.File.Exists(path);
            }
            catch (Exception)
            {
            }
            var ext = string.IsNullOrEmpty(path) ? ".exe" : System.IO.Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext))
                ext = ".exe";
            if (!exists)
            {
                lock (ProgramCache)
                {
                    if (ProgramCache.TryGetValue(ext, out var generic))
                        return generic;
                    generic = Load("file" + ext, false, large: true);
                    ProgramCache[ext] = generic;
                    return generic;
                }
            }
            var icon = LoadPath(path, large: true);
            return icon ?? ForProgram(null);
        }

        private static ImageSource LoadPath(string path, bool large)
        {
            try
            {
                var info = new SHFILEINFO();
                var result = SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_ICON | (large ? 0 : SHGFI_SMALLICON));
                return result == IntPtr.Zero ? null : ToImage(info.hIcon);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static ImageSource ToImage(IntPtr hIcon)
        {
            if (hIcon == IntPtr.Zero)
                return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }

        private static ImageSource Load(string name, bool directory, bool large = false)
        {
            try
            {
                var info = new SHFILEINFO();
                var result = SHGetFileInfoW(name, directory ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, ref info,
                    (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_ICON | (large ? 0 : SHGFI_SMALLICON) | SHGFI_USEFILEATTRIBUTES);
                if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
                    return null;
                try
                {
                    var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    return source;
                }
                finally
                {
                    DestroyIcon(info.hIcon);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        private const uint SHGFI_ICON = 0x100;
        private const uint SHGFI_SMALLICON = 0x1;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x10;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);
    }
}
