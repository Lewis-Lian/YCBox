using System;
using System.Collections.Generic;
using System.IO;

namespace YCBox.Core.Engine
{
    /// <summary>把规则里的路径展开成实际存在的目录列表。</summary>
    public static class PathExpander
    {
        public static IReadOnlyList<string> Expand(string rawPath)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(rawPath))
                return result;

            var expanded = Environment.ExpandEnvironmentVariables(ExpandCustomTokens(rawPath.Trim()));

            // 有未解析的环境变量（如该系统没有这个变量）时，宁可不扫，也不要猜路径
            if (expanded.IndexOf('%') >= 0)
                return result;

            if (!Path.IsPathRooted(expanded))
                return result;

            var segments = expanded.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                return result;

            // 第一段是盘符（C:）
            var current = new List<string> { segments[0] + "\\" };

            for (var i = 1; i < segments.Length; i++)
            {
                var segment = segments[i];
                var next = new List<string>();
                var hasWildcard = segment.IndexOfAny(new[] { '*', '?' }) >= 0;

                foreach (var dir in current)
                {
                    if (hasWildcard)
                    {
                        foreach (var match in SafeEnumerateDirectories(dir, segment))
                        {
                            if (!FileSystemSafety.IsReparsePoint(match))
                                next.Add(match);
                        }
                    }
                    else
                    {
                        var candidate = Path.Combine(dir, segment);
                        if (Directory.Exists(candidate) && !FileSystemSafety.IsReparsePoint(candidate))
                            next.Add(candidate);
                    }
                }

                current = next;
                if (current.Count == 0)
                    break;
            }

            result.AddRange(current);
            return result;
        }

        /// <summary>
        /// 系统没有对应环境变量的常用目录：
        /// %DOCUMENTS%（“文档”可能被移到 D 盘或 OneDrive）、%LOCALLOW%。
        /// </summary>
        private static string ExpandCustomTokens(string path)
        {
            path = ReplaceToken(path, "%DOCUMENTS%", () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            path = ReplaceToken(path, "%LOCALLOW%", () =>
            {
                var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return string.IsNullOrEmpty(profile) ? null : Path.Combine(profile, "AppData", "LocalLow");
            });
            return path;
        }

        private static string ReplaceToken(string path, string token, Func<string> resolve)
        {
            var index = path.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return path;

            var value = resolve();
            if (string.IsNullOrEmpty(value))
                return path; // 保留未解析的 %TOKEN%，后面会因为含 % 而跳过

            return path.Substring(0, index) + value.TrimEnd('\\') + path.Substring(index + token.Length);
        }

        private static IEnumerable<string> SafeEnumerateDirectories(string dir, string pattern)
        {
            try
            {
                return Directory.GetDirectories(dir, pattern, SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return Array.Empty<string>();
            }
        }
    }
}
