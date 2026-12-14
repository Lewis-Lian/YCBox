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

            var expanded = Environment.ExpandEnvironmentVariables(rawPath.Trim());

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
