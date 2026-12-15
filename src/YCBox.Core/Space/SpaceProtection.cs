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

        private const string SystemReason = "这是 Windows 系统文件，删除会让系统出问题。能清理的部分请用“垃圾清理”。";
        private const string ProgramReason = "这是已安装的软件，直接删除文件夹会留下残缺的软件。请通过“设置 → 应用”或“控制面板 → 卸载程序”卸载。";
        private const string UserFolderReason = "这是系统的用户文件夹本身，不能整个删除。可以进去删除里面不要的文件。";

        static SpaceProtection()
        {
            // 整个子树都不能删（"\**" 结尾）
            Add(@"Windows\**", SystemReason);
            Add(@"Program Files\**", ProgramReason);
            Add(@"Program Files (x86)\**", ProgramReason);
            Add(@"ProgramData\Package Cache\**", "这是软件的安装包缓存，删除后软件可能无法修复或卸载。");
            Add(@"ProgramData\Microsoft\**", SystemReason);
            Add(@"System Volume Information\**", "这是系统还原点，请在“系统属性 → 系统保护”里调整。");
            Add(@"$Recycle.Bin\**", "这是回收站，请在“垃圾清理”里清空。");
            Add(@"Windows.old\**", "这是以前的 Windows，请在“垃圾清理”的高级视图里清理（之后无法回退系统）。");
            Add(@"Recovery\**", SystemReason);
            Add(@"Boot\**", SystemReason);
            Add(@"$WinREAgent\**", SystemReason);
            Add(@"Config.Msi\**", SystemReason);
            Add(@"$*", "这是 NTFS 文件系统自己的记录，不能删除。");

            // 只拦这一层，里面的东西可以删
            Add(@"pagefile.sys", "这是虚拟内存文件，由系统管理。");
            Add(@"swapfile.sys", "这是系统交换文件，由系统管理。");
            Add(@"hiberfil.sys", "这是休眠文件。不用休眠的话，用管理员命令提示符运行 powercfg /h off 关闭休眠，它会自动消失。");
            Add(@"ProgramData", "这是软件的公共数据，不能整个删除。");
            Add(@"Users", UserFolderReason);
            Add(@"Users\*", "这是一个用户的个人文件夹，不能整个删除。");
            Add(@"Users\*\AppData", "这是软件的设置和数据，不能整个删除。");
            Add(@"Users\*\AppData\*", "这是软件的设置和数据，不能整个删除。可以进去看具体是哪个软件占的。");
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
                return relative.StartsWith("$", StringComparison.Ordinal) ? "这是回收站，请在“垃圾清理”里清空。" : "这是系统还原点，请在“系统属性 → 系统保护”里调整。";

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
