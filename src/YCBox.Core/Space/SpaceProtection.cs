using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace YCBox.Core.Space
{
    /// <summary>
    /// 空间分析里哪些位置不允许删除，以及为什么。
    /// 宁可多拦：系统文件、已安装的软件、用户文件夹本身（里面的文件可以删）。
    /// </summary>
    public static class SpaceProtection
    {
        private static readonly List<KeyValuePair<Regex, string>> Rules = new List<KeyValuePair<Regex, string>>();

        private const string SystemReason = "Windows 系统文件，不能删除。";
        private const string ProgramReason = "已安装的软件，请通过卸载程序删除。";
        private const string UserFolderReason = "用户文件夹，不能整个删除。";

        static SpaceProtection()
        {
            // 整个子树都不能删（"\**" 结尾）
            Add(@"Windows\**", SystemReason);
            Add(@"Program Files\**", ProgramReason);
            Add(@"Program Files (x86)\**", ProgramReason);
            Add(@"ProgramData\Package Cache\**", "软件安装缓存，不能删除。");
            Add(@"ProgramData\Microsoft\**", SystemReason);
            Add(@"System Volume Information\**", "系统还原点，请在“系统保护”中调整。");
            Add(@"$Recycle.Bin\**", "回收站，请在“垃圾清理”中清空。");
            Add(@"Windows.old\**", "旧版 Windows，请在“垃圾清理”中删除。");
            Add(@"Recovery\**", SystemReason);
            Add(@"Boot\**", SystemReason);
            Add(@"$WinREAgent\**", SystemReason);
            Add(@"Config.Msi\**", SystemReason);
            Add(@"$*", "NTFS 系统文件，不能删除。");

            // 只拦这一层，里面的东西可以删
            Add(@"pagefile.sys", "这是虚拟内存文件，由系统管理。");
            Add(@"swapfile.sys", "这是系统交换文件，由系统管理。");
            Add(@"hiberfil.sys", "休眠文件。运行 powercfg /h off 关闭休眠后自动删除。");
            Add(@"ProgramData", "软件公共数据，不能整个删除。");
            Add(@"Users", UserFolderReason);
            Add(@"Users\*", "用户个人文件夹，不能整个删除。");
            Add(@"Users\*\AppData", "软件设置和数据，不能整个删除。");
            Add(@"Users\*\AppData\*", "软件设置和数据，不能整个删除。");
            foreach (var folder in new[] { "Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music", "OneDrive", "Favorites",
                         "Contacts", "Links", "Saved Games", "Searches", "3D Objects" })
                Add(@"Users\*\" + folder, UserFolderReason);
        }

        private static void Add(string relative, string reason)
        {
            var subtree = relative.EndsWith(@"\**", StringComparison.Ordinal);
            if (subtree)
                relative = relative.Substring(0, relative.Length - 3);
            var pattern = "^" + Regex.Escape(relative).Replace(@"\*", @"[^\\]*") + (subtree ? @"(\\.*)?$" : "$");
            Rules.Add(new KeyValuePair<Regex, string>(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), reason));
        }

        /// <summary>系统盘根目录，例如 "C:\"。</summary>
        public static string SystemRoot { get; set; } = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

        /// <summary>本程序所在的文件夹（不能删自己）。</summary>
        public static string AppDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;

        /// <summary>不能删除时返回原因；可以删除返回 null。</summary>
        public static string BlockReason(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
                return "路径无效。";
            string path;
            try
            {
                path = Path.GetFullPath(fullPath).TrimEnd('\\');
            }
            catch (Exception)
            {
                return "路径无效。";
            }

            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || path.Length <= root.TrimEnd('\\').Length)
                return "不能删除整个磁盘。";

            var app = AppDirectory?.TrimEnd('\\');
            if (!string.IsNullOrEmpty(app) && (app.Equals(path, StringComparison.OrdinalIgnoreCase)
                                               || app.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)))
                return "这里面有本程序自己的文件。";

            var relative = path.Substring(root.Length);
            // 任何盘根目录下的回收站和还原点
            if (Regex.IsMatch(relative, @"^(\$Recycle\.Bin|System Volume Information)(\\|$)", RegexOptions.IgnoreCase))
                return relative.StartsWith("$", StringComparison.Ordinal) ? "回收站，请在“垃圾清理”中清空。" : "系统还原点，请在“系统保护”中调整。";

            if (!root.Equals(SystemRoot, StringComparison.OrdinalIgnoreCase))
                return null;
            foreach (var rule in Rules)
            {
                if (rule.Key.IsMatch(relative))
                    return rule.Value;
            }
            return null;
        }
    }
}
