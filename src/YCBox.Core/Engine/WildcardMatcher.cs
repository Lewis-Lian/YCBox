using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace YCBox.Core.Engine
{
    /// <summary>匹配相对路径的通配符（* 匹配任意字符，包括目录分隔符；? 匹配单个字符），不区分大小写。</summary>
    internal sealed class WildcardMatcher
    {
        private readonly List<Regex> _patterns;

        public WildcardMatcher(IEnumerable<string> patterns)
        {
            _patterns = (patterns ?? Enumerable.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => new Regex(
                    "^" + Regex.Escape(p.Trim().Replace('/', '\\').Trim('\\')).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .ToList();
        }

        public bool IsEmpty => _patterns.Count == 0;

        public bool IsMatch(string relativePath)
        {
            foreach (var pattern in _patterns)
            {
                if (pattern.IsMatch(relativePath))
                    return true;
            }
            return false;
        }
    }
}
