using System;
using System.Collections.Generic;
using System.Globalization;

namespace YCBox.Core.Pdf
{
    /// <summary>一段连续的页（从 1 数，包含两头）。</summary>
    public struct PageRange
    {
        public PageRange(int first, int last)
        {
            First = first;
            Last = last;
        }

        public int First { get; }
        public int Last { get; }
        public int Count => Last - First + 1;

        /// <summary>拆分出来的文件名后缀：“第3页”“第1-5页”。</summary>
        public string Label => First == Last ? "第" + First + "页" : "第" + First + "-" + Last + "页";

        public override string ToString() => First == Last ? First.ToString(CultureInfo.InvariantCulture) : First + "-" + Last;
    }

    /// <summary>
    /// 解析用户输入的页码范围：“1-3, 5, 8-”（8- 表示第 8 页到最后一页）。
    /// 中文逗号、顿号、空格、“~”和中文破折号都认。
    /// </summary>
    public static class PageRanges
    {
        /// <summary>解析成功返回 true；失败时 error 是给用户看的原因。</summary>
        public static bool TryParse(string text, int pageCount, out List<PageRange> ranges, out string error)
        {
            ranges = new List<PageRange>();
            error = null;
            if (pageCount <= 0)
            {
                error = "这个文件没有页面。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(text))
            {
                error = "请填写要拆出来的页码，例如 1-3, 5。";
                return false;
            }

            var normalized = text
                .Replace('，', ',').Replace('、', ',').Replace(';', ',').Replace('；', ',')
                .Replace('~', '-').Replace('～', '-').Replace('—', '-').Replace('–', '-').Replace('－', '-');
            foreach (var raw in normalized.Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var part = raw.Trim();
                int first, last;
                var dash = part.IndexOf('-');
                if (dash < 0)
                {
                    if (!TryPage(part, out first))
                        return Fail(out error, "“" + part + "”不是页码。");
                    last = first;
                }
                else
                {
                    var left = part.Substring(0, dash).Trim();
                    var right = part.Substring(dash + 1).Trim();
                    if (left.Length == 0)
                        first = 1;
                    else if (!TryPage(left, out first))
                        return Fail(out error, "“" + part + "”不是页码范围。");
                    if (right.Length == 0)
                        last = pageCount;
                    else if (!TryPage(right, out last))
                        return Fail(out error, "“" + part + "”不是页码范围。");
                }
                if (first > last)
                    return Fail(out error, "“" + part + "”前面的页码比后面的大。");
                if (first > pageCount)
                    return Fail(out error, "第 " + first + " 页不存在，这个文件只有 " + pageCount + " 页。");
                ranges.Add(new PageRange(first, Math.Min(last, pageCount)));
            }
            if (ranges.Count == 0)
                return Fail(out error, "请填写要拆出来的页码，例如 1-3, 5。");
            return true;
        }

        /// <summary>每 n 页一份：10 页、每 3 页 → 1-3、4-6、7-9、10。</summary>
        public static List<PageRange> Every(int n, int pageCount)
        {
            var list = new List<PageRange>();
            if (n <= 0)
                n = 1;
            for (var first = 1; first <= pageCount; first += n)
                list.Add(new PageRange(first, Math.Min(pageCount, first + n - 1)));
            return list;
        }

        private static bool TryPage(string s, out int page)
        {
            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out page) && page >= 1;
        }

        private static bool Fail(out string error, string message)
        {
            error = message;
            return false;
        }
    }
}
