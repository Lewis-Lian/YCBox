using System;
using System.IO;
using System.Text;

namespace YCBox.Core
{
    /// <summary>
    /// YCBox 自己的数据放在哪：默认是程序文件夹里的 Data（设置、备份、日志、下载的规则），
    /// 和下载的工具（Tools）一样跟着程序走，整个文件夹拷走就能接着用。
    /// 程序文件夹写不进去时（比如放在只读的位置）才退回 %LocalAppData%\YCBox。
    /// 更新 YCBox 只覆盖程序自己的文件，不会动 Data 和 Tools。
    /// </summary>
    public static class AppPaths
    {
        public const string DataFolderName = "Data";

        public static string AppDir => AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');

        /// <summary>0.1.0 及以前放数据的地方。</summary>
        public static string LegacyDataRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox");

        private static string _dataRoot;

        /// <summary>数据根目录。第一次用到时决定（测试里可以直接赋值）。</summary>
        public static string DataRoot
        {
            get => _dataRoot ?? (_dataRoot = ResolveDataRoot(Path.Combine(AppDir, DataFolderName), LegacyDataRoot));
            set => _dataRoot = value;
        }

        /// <summary>数据放在程序文件夹里（不是退回的 %LocalAppData%）。</summary>
        public static bool IsPortable => !SamePath(DataRoot, LegacyDataRoot);

        public static string Data(params string[] parts)
        {
            var all = new string[parts.Length + 1];
            all[0] = DataRoot;
            Array.Copy(parts, 0, all, 1, parts.Length);
            return Path.Combine(all);
        }

        /// <summary>preferred 能建、能写就用它，否则用 fallback。</summary>
        internal static string ResolveDataRoot(string preferred, string fallback)
        {
            try
            {
                Directory.CreateDirectory(preferred);
                var probe = Path.Combine(preferred, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return preferred;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                return fallback;
            }
        }

        /// <summary>
        /// 把旧位置（%LocalAppData%\YCBox）的数据搬进 Data：新位置已有的不覆盖，搬不动的留在原处。
        /// 流氓软件克星的恢复清单（*.json）里记的是备份的完整路径，搬完把里面的旧路径改成新路径，恢复中心才找得到。
        /// 下载的工具（Tools）由 ToolCatalog.MigrateOldDownloads 搬到程序文件夹的 Tools。
        /// </summary>
        public static void MigrateLegacyData()
        {
            try
            {
                MigrateData(LegacyDataRoot, DataRoot);
            }
            catch (Exception)
            {
            }
        }

        internal static void MigrateData(string oldRoot, string newRoot)
        {
            if (!Directory.Exists(oldRoot) || SamePath(oldRoot, newRoot))
                return;
            oldRoot = Path.GetFullPath(oldRoot).TrimEnd('\\', '/');
            newRoot = Path.GetFullPath(newRoot).TrimEnd('\\', '/');
            Directory.CreateDirectory(newRoot);

            foreach (var entry in Directory.GetFileSystemEntries(oldRoot))
            {
                var name = Path.GetFileName(entry);
                if (string.Equals(name, "Tools", StringComparison.OrdinalIgnoreCase))
                    continue;
                var target = Path.Combine(newRoot, name);
                try
                {
                    if (File.Exists(entry))
                    {
                        if (!File.Exists(target))
                        {
                            File.Copy(entry, target);
                            File.Delete(entry);
                        }
                    }
                    else
                    {
                        MoveDir(entry, target);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }

            RewriteJsonPaths(newRoot, oldRoot, newRoot);
            DeleteEmptyDirs(oldRoot);
        }

        /// <summary>逐个文件合并过去（目标已有的文件不覆盖、留在原处），可以跨盘。</summary>
        private static void MoveDir(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source))
            {
                var dest = Path.Combine(target, Path.GetFileName(file));
                if (File.Exists(dest))
                    continue;
                try
                {
                    File.Copy(file, dest);
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
            foreach (var dir in Directory.GetDirectories(source))
                MoveDir(dir, Path.Combine(target, Path.GetFileName(dir)));
        }

        /// <summary>把 root 下所有 .json 里的 oldPrefix 换成 newPrefix（原样的和 JSON 转义过的写法都换）。</summary>
        internal static void RewriteJsonPaths(string root, string oldPrefix, string newPrefix)
        {
            if (!Directory.Exists(root))
                return;
            var pairs = new[]
            {
                Tuple.Create(oldPrefix + "\\", newPrefix + "\\"),
                Tuple.Create(JsonEscape(oldPrefix + "\\"), JsonEscape(newPrefix + "\\")),
            };
            foreach (var file in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
            {
                try
                {
                    var text = File.ReadAllText(file, Encoding.UTF8);
                    var changed = text;
                    foreach (var pair in pairs)
                        changed = ReplaceIgnoreCase(changed, pair.Item1, pair.Item2);
                    if (changed != text)
                        File.WriteAllText(file, changed, new UTF8Encoding(false));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }

        private static string JsonEscape(string s) => s.Replace("\\", "\\\\").Replace("'", "\\u0027");

        private static string ReplaceIgnoreCase(string text, string oldValue, string newValue)
        {
            var sb = new StringBuilder();
            var start = 0;
            int index;
            while ((index = text.IndexOf(oldValue, start, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                sb.Append(text, start, index - start).Append(newValue);
                start = index + oldValue.Length;
            }
            if (start == 0)
                return text;
            return sb.Append(text, start, text.Length - start).ToString();
        }

        private static void DeleteEmptyDirs(string dir)
        {
            try
            {
                foreach (var sub in Directory.GetDirectories(dir))
                    DeleteEmptyDirs(sub);
                if (Directory.GetFileSystemEntries(dir).Length == 0)
                    Directory.Delete(dir);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }

        internal static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
