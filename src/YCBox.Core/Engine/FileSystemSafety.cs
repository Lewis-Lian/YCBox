using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace YCBox.Core.Engine
{
    /// <summary>
    /// 安全检查：防止规则写错或被篡改时删到系统关键目录。
    /// 任何清理目标都不能是受保护目录本身，也不能是受保护目录的上级目录。
    /// </summary>
    public static class FileSystemSafety
    {
        private static readonly Lazy<HashSet<string>> ProtectedDirs = new Lazy<HashSet<string>>(BuildProtectedDirs);

        public static bool IsReparsePoint(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                // 读不到属性时按“危险”处理
                return true;
            }
        }

        /// <summary>目录是否允许作为清理根目录。</summary>
        public static bool IsAllowedCleanRoot(string dir)
        {
            string full;
            try
            {
                full = Normalize(dir);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }

            // 盘符根目录（C:\）
            if (Path.GetPathRoot(full)?.TrimEnd('\\').Equals(full, StringComparison.OrdinalIgnoreCase) == true)
                return false;

            foreach (var protectedDir in ProtectedDirs.Value)
            {
                // 等于受保护目录，或是它的上级目录
                if (protectedDir.Equals(full, StringComparison.OrdinalIgnoreCase) ||
                    protectedDir.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return true;
        }

        internal static string Normalize(string path)
        {
            var full = Path.GetFullPath(path);

            // 把 8.3 短路径（如 C:\PROGRA~1）转成长路径，避免绕过受保护目录比较
            if (full.IndexOf('~') >= 0)
            {
                var buffer = new StringBuilder(1024);
                var length = GetLongPathName(full, buffer, buffer.Capacity);
                if (length > 0 && length < buffer.Capacity)
                    full = buffer.ToString();
            }

            return full.TrimEnd('\\');
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int GetLongPathName(string shortPath, StringBuilder longPath, int bufferLength);

        private static HashSet<string> BuildProtectedDirs()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(string p)
            {
                if (string.IsNullOrEmpty(p))
                    return;
                try
                {
                    set.Add(Normalize(p));
                }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                {
                }
            }

            Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.System));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            Add(Environment.GetEnvironmentVariable("PUBLIC"));

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProfile))
            {
                Add(Path.Combine(userProfile, "Downloads"));
                Add(Path.GetDirectoryName(userProfile)); // C:\Users
            }

            return set;
        }
    }
}
