using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace YCBox.Core.Space
{
    /// <summary>
    /// 空间分析的筛选条件，按文件匹配：
    /// 空格表示“并且”，分号表示“或者”；<c>*.zip</c> 通配符，<c>&gt;500mb</c> / <c>&lt;=2gb</c> 大小，
    /// <c>date&gt;2026-01-01</c> 修改时间，<c>tag:red</c> 颜色标记，<c>!</c> 取反，带空格的词用引号；其他文字按名称包含匹配。
    /// </summary>
    public sealed class SpaceFilter
    {
        public static readonly SpaceFilter Empty = new SpaceFilter(null, new List<List<Func<SpaceNode, bool>>>(), null);

        private readonly List<List<Func<SpaceNode, bool>>> _alternatives;

        private SpaceFilter(string text, List<List<Func<SpaceNode, bool>>> alternatives, string error)
        {
            Text = text;
            _alternatives = alternatives;
            Error = error;
        }

        public string Text { get; }
        public bool IsEmpty => _alternatives.Count == 0;
        /// <summary>写法有问题时的说明（其余部分照常生效）。</summary>
        public string Error { get; }

        public static readonly string[] TagNames = { "", "red", "orange", "green", "blue" };
        public static readonly string[] TagLabels = { "无", "红色", "橙色", "绿色", "蓝色" };

        public static SpaceFilter Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Empty;
            var alternatives = new List<List<Func<SpaceNode, bool>>>();
            string error = null;
            foreach (var part in text.Split(';'))
            {
                var terms = new List<Func<SpaceNode, bool>>();
                foreach (Match m in Regex.Matches(part, "!?\"[^\"]*\"|\\S+"))
                {
                    var token = m.Value;
                    var negate = token.StartsWith("!", StringComparison.Ordinal);
                    if (negate)
                        token = token.Substring(1);
                    token = token.Trim('"');
                    if (token.Length == 0)
                        continue;
                    var predicate = Term(token, ref error);
                    if (predicate == null)
                        continue;
                    terms.Add(negate ? (Func<SpaceNode, bool>)(n => !predicate(n)) : predicate);
                }
                if (terms.Count > 0)
                    alternatives.Add(terms);
            }
            return new SpaceFilter(text.Trim(), alternatives, error);
        }

        private static Func<SpaceNode, bool> Term(string token, ref string error)
        {
            var size = Regex.Match(token, @"^(>=|<=|>|<)\s*(\d+(?:\.\d+)?)\s*(b|k|kb|m|mb|g|gb|t|tb)?$", RegexOptions.IgnoreCase);
            if (size.Success)
            {
                var number = double.Parse(size.Groups[2].Value, CultureInfo.InvariantCulture);
                var unit = size.Groups[3].Value.ToLowerInvariant();
                var power = unit.StartsWith("k") ? 1 : unit.StartsWith("m") ? 2 : unit.StartsWith("g") ? 3 : unit.StartsWith("t") ? 4 : 0;
                var bytes = (long)(number * Math.Pow(1024, power));
                switch (size.Groups[1].Value)
                {
                    case ">=": return n => n.Size >= bytes;
                    case "<=": return n => n.Size <= bytes;
                    case ">": return n => n.Size > bytes;
                    default: return n => n.Size < bytes;
                }
            }
            if (token.StartsWith(">", StringComparison.Ordinal) || token.StartsWith("<", StringComparison.Ordinal))
            {
                error = error ?? "大小的写法：>500mb、<2gb、>=1.5gb";
                return null;
            }

            if (token.StartsWith("date", StringComparison.OrdinalIgnoreCase) && token.Length > 5 && (token[4] == '>' || token[4] == '<'))
            {
                if (!DateTime.TryParseExact(token.Substring(5), new[] { "yyyy-MM-dd", "yyyy-M-d", "yyyy/M/d" }, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date))
                {
                    error = error ?? "日期的写法：date>2026-01-01 或 date<2025-06-30";
                    return null;
                }
                if (token[4] == '>')
                    return n => n.Modified > date;
                return n => n.Modified != DateTime.MinValue && n.Modified < date;
            }

            if (token.StartsWith("tag:", StringComparison.OrdinalIgnoreCase))
            {
                var value = token.Substring(4).ToLowerInvariant();
                var tag = Array.IndexOf(TagNames, value);
                if (tag <= 0 && value.Length == 1 && value[0] >= '1' && value[0] <= '4')
                    tag = value[0] - '0';
                if (tag <= 0)
                {
                    error = error ?? "颜色标记的写法：tag:red、tag:orange、tag:green、tag:blue（或 1–4）";
                    return null;
                }
                return n => EffectiveTag(n) == tag;
            }

            if (token.IndexOf('*') >= 0 || token.IndexOf('?') >= 0)
            {
                var regex = new Regex("^" + Regex.Escape(token).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                return n => n.Name != null && regex.IsMatch(n.Name);
            }

            return n => n.Name != null && n.Name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>文件自己没有标记时，继承最近的上级文件夹的标记。</summary>
        public static int EffectiveTag(SpaceNode node)
        {
            for (var n = node; n != null; n = n.Parent)
            {
                if (n.Tag != 0)
                    return n.Tag;
            }
            return 0;
        }

        /// <summary>文件是否符合条件。“N 个小文件”合计无法逐个判断，有筛选时不算。</summary>
        public bool Matches(SpaceNode file)
        {
            if (IsEmpty)
                return true;
            if (file.IsSmallFiles)
                return false;
            foreach (var terms in _alternatives)
            {
                var all = true;
                foreach (var term in terms)
                {
                    if (!term(file))
                    {
                        all = false;
                        break;
                    }
                }
                if (all)
                    return true;
            }
            return false;
        }
    }

    /// <summary>筛选后每个节点的大小（文件夹 = 下面符合条件的文件之和），按需计算并缓存。</summary>
    public sealed class SpaceSizes
    {
        private readonly Dictionary<SpaceNode, long> _cache = new Dictionary<SpaceNode, long>();

        public SpaceSizes(SpaceFilter filter)
        {
            Filter = filter ?? SpaceFilter.Empty;
        }

        public SpaceFilter Filter { get; }

        public long Of(SpaceNode node)
        {
            if (Filter.IsEmpty)
                return node.Size;
            if (!node.IsDirectory)
                return Filter.Matches(node) ? node.Size : 0;
            if (_cache.TryGetValue(node, out var cached))
                return cached;

            // 先序展开、倒序累加，避免很深的目录递归
            var order = new List<SpaceNode>();
            var stack = new Stack<SpaceNode>();
            stack.Push(node);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (_cache.ContainsKey(n))
                    continue;
                order.Add(n);
                if (n.Children == null)
                    continue;
                foreach (var c in n.Children)
                {
                    if (c.IsDirectory)
                        stack.Push(c);
                }
            }
            for (var i = order.Count - 1; i >= 0; i--)
            {
                var n = order[i];
                long total = 0;
                if (n.Children != null)
                {
                    foreach (var c in n.Children)
                        total += c.IsDirectory ? (_cache.TryGetValue(c, out var s) ? s : 0) : (Filter.Matches(c) ? c.Size : 0);
                }
                _cache[n] = total;
            }
            return _cache[node];
        }

        /// <summary>节点在筛选下是否可见。</summary>
        public bool Visible(SpaceNode node) => Filter.IsEmpty || Of(node) > 0;
    }
}
