using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace YCBox.Core.Moving
{
    /// <summary>Windows 的个人文件夹（桌面、文档、下载……）。</summary>
    public sealed class KnownFolder
    {
        internal KnownFolder(Guid id, string name)
        {
            Id = id;
            Name = name;
        }

        public Guid Id { get; }
        /// <summary>中文名，例如“文档”。</summary>
        public string Name { get; }

        /// <summary>当前位置；读取失败返回 null。</summary>
        public string CurrentPath => KnownFolders.GetPath(Id);
    }

    /// <summary>
    /// 用系统接口改个人文件夹的位置，和文件夹属性里的“位置”页是同一件事（Vista 起都支持）。
    /// </summary>
    public static class KnownFolders
    {
        public static readonly KnownFolder Desktop = new KnownFolder(new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), "桌面");
        public static readonly KnownFolder Documents = new KnownFolder(new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), "文档");
        public static readonly KnownFolder Downloads = new KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B"), "下载");
        public static readonly KnownFolder Pictures = new KnownFolder(new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB"), "图片");
        public static readonly KnownFolder Videos = new KnownFolder(new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), "视频");
        public static readonly KnownFolder Music = new KnownFolder(new Guid("4BD8D571-6D19-48D3-BE97-422220080E43"), "音乐");

        public static IReadOnlyList<KnownFolder> All { get; } = new[] { Desktop, Documents, Downloads, Pictures, Videos, Music };

        public static KnownFolder ById(Guid id)
        {
            foreach (var folder in All)
            {
                if (folder.Id == id)
                    return folder;
            }
            return null;
        }

        /// <summary>这个路径正好是某个个人文件夹时返回它。</summary>
        public static KnownFolder Match(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            var normalized = path.TrimEnd('\\');
            foreach (var folder in All)
            {
                var current = folder.CurrentPath;
                if (current != null && string.Equals(current.TrimEnd('\\'), normalized, StringComparison.OrdinalIgnoreCase))
                    return folder;
            }
            return null;
        }

        public static string GetPath(Guid id)
        {
            try
            {
                if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var buffer) != 0)
                    return null;
                try
                {
                    return Marshal.PtrToStringUni(buffer);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(buffer);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>把个人文件夹指向新位置（文件需要先自己复制好），并通知资源管理器刷新。</summary>
        public static void SetPath(Guid id, string path)
        {
            if (!Directory.Exists(path))
                throw new DirectoryNotFoundException(path);
            var code = SHSetKnownFolderPath(ref id, 0, IntPtr.Zero, path);
            if (code != 0)
                throw new IOException("系统没能修改文件夹位置（错误 0x" + code.ToString("X8") + "）。");
            SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHSetKnownFolderPath(ref Guid id, uint flags, IntPtr token, string path);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
    }
}
