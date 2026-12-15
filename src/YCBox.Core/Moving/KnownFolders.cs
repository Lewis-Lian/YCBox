using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace YCBox.Core.Moving
{
    /// <summary>Windows 的个人文件夹（桌面、文档、下载……）。</summary>
    public sealed class KnownFolder
    {
        internal KnownFolder(Guid id, string name, int nameResource, int iconResource)
        {
            Id = id;
            Name = name;
            NameResource = nameResource;
            IconResource = iconResource;
        }

        /// <summary>desktop.ini 里中文名的资源号（shell32.dll）。</summary>
        internal int NameResource { get; }
        /// <summary>desktop.ini 里图标的资源号（imageres.dll）。</summary>
        internal int IconResource { get; }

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
        public static readonly KnownFolder Desktop = new KnownFolder(new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), "桌面", -21769, -183);
        public static readonly KnownFolder Documents = new KnownFolder(new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), "文档", -21770, -112);
        public static readonly KnownFolder Downloads = new KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B"), "下载", -21798, -184);
        public static readonly KnownFolder Pictures = new KnownFolder(new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB"), "图片", -21779, -113);
        public static readonly KnownFolder Videos = new KnownFolder(new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), "视频", -21791, -189);
        public static readonly KnownFolder Music = new KnownFolder(new Guid("4BD8D571-6D19-48D3-BE97-422220080E43"), "音乐", -21790, -108);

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

        /// <summary>
        /// 让文件夹在资源管理器里显示中文名和专用图标：desktop.ini 写明资源号（隐藏 + 系统），
        /// 文件夹本身带只读属性（资源管理器只认带这个属性的文件夹里的 desktop.ini）。
        /// </summary>
        public static void EnsureShellLook(KnownFolder folder, string path)
        {
            try
            {
                var ini = Path.Combine(path, "desktop.ini");
                var content = File.Exists(ini) ? File.ReadAllText(ini) : "";
                if (content.IndexOf("LocalizedResourceName", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    if (File.Exists(ini))
                        File.SetAttributes(ini, FileAttributes.Normal);
                    File.WriteAllText(ini,
                        "[.ShellClassInfo]\r\n" +
                        "LocalizedResourceName=@%SystemRoot%\\system32\\shell32.dll," + folder.NameResource + "\r\n" +
                        "IconResource=%SystemRoot%\\system32\\imageres.dll," + folder.IconResource + "\r\n",
                        System.Text.Encoding.Unicode);
                }
                File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
                PathMakeSystemFolderW(path);
                Refresh(path);
            }
            catch (Exception)
            {
                // 只影响显示的名字
            }
        }

        /// <summary>备份文件夹不要再显示成“音乐”之类的名字，免得和真的弄混。</summary>
        public static void PlainLook(string path)
        {
            try
            {
                PathUnmakeSystemFolderW(path);
                Refresh(path);
            }
            catch (Exception)
            {
                // 只影响显示的名字
            }
        }

        public static void Refresh(string path)
        {
            var pointer = Marshal.StringToHGlobalUni(path);
            try
            {
                SHChangeNotify(0x00001000 /* SHCNE_UPDATEDIR */, 0x0005 /* SHCNF_PATHW */, pointer, IntPtr.Zero);
                var parent = Path.GetDirectoryName(path);
                if (parent != null)
                {
                    var parentPointer = Marshal.StringToHGlobalUni(parent);
                    try
                    {
                        SHChangeNotify(0x00001000, 0x0005, parentPointer, IntPtr.Zero);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(parentPointer);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern bool PathMakeSystemFolderW(string path);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern bool PathUnmakeSystemFolderW(string path);

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHSetKnownFolderPath(ref Guid id, uint flags, IntPtr token, string path);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
    }
}
