using System;
using System.IO;
using System.Linq;

namespace YCBox.Core.Pdf
{
    /// <summary>输出文件起名：从不覆盖已有文件，重名时加“ (2)”“ (3)”。</summary>
    public static class OutputPaths
    {
        /// <summary>folder 里一个还不存在的文件：name.ext、name (2).ext……</summary>
        public static string UniqueFile(string folder, string name, string extension)
        {
            name = SafeName(name);
            if (!extension.StartsWith(".", StringComparison.Ordinal))
                extension = "." + extension;
            var path = Path.Combine(folder, name + extension);
            for (var i = 2; File.Exists(path) || Directory.Exists(path); i++)
                path = Path.Combine(folder, name + " (" + i + ")" + extension);
            return path;
        }

        /// <summary>folder 里一个还不存在的文件夹。</summary>
        public static string UniqueFolder(string folder, string name)
        {
            name = SafeName(name);
            var path = Path.Combine(folder, name);
            for (var i = 2; File.Exists(path) || Directory.Exists(path); i++)
                path = Path.Combine(folder, name + " (" + i + ")");
            return path;
        }

        /// <summary>去掉文件名里不能用的字符，太长的截短。</summary>
        public static string SafeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "未命名";
            var bad = Path.GetInvalidFileNameChars();
            var clean = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
            if (clean.Length == 0)
                return "未命名";
            return clean.Length > 120 ? clean.Substring(0, 120) : clean;
        }
    }
}
