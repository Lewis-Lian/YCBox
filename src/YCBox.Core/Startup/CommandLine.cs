using System;
using System.IO;
using System.Linq;

namespace YCBox.Core.Startup
{
    /// <summary>从启动项的命令行里找出真正运行的程序文件。</summary>
    public static class CommandLine
    {
        private static readonly string[] Extensions = { ".exe", ".com", ".bat", ".cmd" };

        /// <summary>
        /// 解析命令行里的程序路径。支持引号、带空格但没加引号的路径、环境变量、
        /// 服务路径的 \SystemRoot\ 和 \??\ 前缀；rundll32 会继续找它加载的 DLL。
        /// 解析不出时返回 null。
        /// </summary>
        public static string ResolveFile(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return null;
            var text = Environment.ExpandEnvironmentVariables(command.Trim());
            if (text.StartsWith(@"\??\", StringComparison.Ordinal))
                text = text.Substring(4);
            if (text.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
                text = Path.Combine(WindowsDir, text.Substring(12));
            else if (text.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase))
                text = Path.Combine(WindowsDir, text);

            string file, rest;
            Split(text, out file, out rest);
            if (string.IsNullOrEmpty(file))
                return null;
            file = Locate(file) ?? file;

            // rundll32 只是个壳，真正的程序是它加载的 DLL
            if (string.Equals(Path.GetFileName(file), "rundll32.exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(rest))
            {
                var arg = rest.Trim();
                string dll, ignored;
                Split(arg, out dll, out ignored);
                var comma = dll?.IndexOf(',') ?? -1;
                if (comma > 0)
                    dll = dll.Substring(0, comma);
                if (!string.IsNullOrWhiteSpace(dll))
                    return Locate(dll.Trim()) ?? dll.Trim();
            }
            return file;
        }

        /// <summary>把命令行拆成程序和参数。没加引号的路径带空格时，按实际存在的文件来断开。</summary>
        internal static void Split(string text, out string file, out string rest)
        {
            text = text.Trim();
            rest = "";
            if (text.StartsWith("\"", StringComparison.Ordinal))
            {
                var end = text.IndexOf('"', 1);
                if (end < 0)
                {
                    file = text.Substring(1);
                    return;
                }
                file = text.Substring(1, end - 1);
                rest = text.Substring(end + 1);
                return;
            }

            var parts = text.Split(' ');
            for (var i = 1; i <= parts.Length; i++)
            {
                var candidate = string.Join(" ", parts.Take(i));
                if (IsFile(candidate) || Extensions.Any(e => IsFile(candidate + e)))
                {
                    file = candidate;
                    rest = string.Join(" ", parts.Skip(i));
                    return;
                }
            }
            // 都不存在：带扩展名的那一段之前算程序，否则取第一段
            for (var i = 1; i <= parts.Length; i++)
            {
                var candidate = string.Join(" ", parts.Take(i));
                var ext = Path.GetExtension(candidate);
                if (Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    file = candidate;
                    rest = string.Join(" ", parts.Skip(i));
                    return;
                }
            }
            file = parts[0];
            rest = string.Join(" ", parts.Skip(1));
        }

        /// <summary>补全扩展名、在系统目录和 PATH 里找没写目录的程序。</summary>
        private static string Locate(string file)
        {
            if (IsFile(file))
                return Path.GetFullPath(file);
            if (!Path.HasExtension(file))
            {
                foreach (var ext in Extensions)
                {
                    if (IsFile(file + ext))
                        return Path.GetFullPath(file + ext);
                }
            }
            if (file.IndexOf('\\') >= 0 || file.IndexOf('/') >= 0)
                return null;

            var dirs = new[] { Environment.SystemDirectory, WindowsDir }
                .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                .Where(d => !string.IsNullOrWhiteSpace(d));
            foreach (var dir in dirs)
            {
                try
                {
                    var full = Path.Combine(Environment.ExpandEnvironmentVariables(dir.Trim()), file);
                    if (IsFile(full))
                        return full;
                    if (!Path.HasExtension(file))
                    {
                        foreach (var ext in Extensions)
                        {
                            if (IsFile(full + ext))
                                return full + ext;
                        }
                    }
                }
                catch (ArgumentException)
                {
                    // PATH 里有非法字符的项，跳过
                }
            }
            return null;
        }

        private static bool IsFile(string path)
        {
            try
            {
                // 只认完整路径，不按 YCBox 自己的当前目录去找相对路径
                return Path.IsPathRooted(path) && File.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string WindowsDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    }
}
