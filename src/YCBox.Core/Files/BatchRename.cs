using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace YCBox.Core.Files
{
    /// <summary>改名的方式。</summary>
    public enum RenameMode
    {
        /// <summary>把名字里的某段文字换成另一段。</summary>
        Replace,
        /// <summary>前面、后面加字。</summary>
        Affix,
        /// <summary>统一改成“名字 + 序号”。</summary>
        Number,
        /// <summary>改成修改日期（“2026-12-18 143005”），同一秒的加序号。</summary>
        Date,
    }

    public sealed class RenameRule
    {
        public RenameMode Mode { get; set; }
        public string Find { get; set; } = "";
        public string ReplaceWith { get; set; } = "";
        public bool IgnoreCase { get; set; } = true;
        public string Prefix { get; set; } = "";
        public string Suffix { get; set; } = "";
        /// <summary>序号前面的名字（“照片_”），留空就只有序号。</summary>
        public string BaseName { get; set; } = "";
        public int Start { get; set; } = 1;
        /// <summary>序号位数（2 → 01、02）。</summary>
        public int Digits { get; set; } = 2;
        /// <summary>扩展名也一起处理（默认只改主文件名）。</summary>
        public bool IncludeExtension { get; set; }
    }

    /// <summary>一个文件改名前后。</summary>
    public sealed class RenameEntry
    {
        public RenameEntry(string path, DateTime modified)
        {
            Path = path;
            Modified = modified;
        }

        public string Path { get; }
        public DateTime Modified { get; }
        public string OldName => System.IO.Path.GetFileName(Path);
        public string NewName { get; internal set; }

        /// <summary>不能改的原因（名字里有不能用的字、和别的文件重名）；null 表示可以改。</summary>
        public string Problem { get; internal set; }

        public bool Changes => Problem == null && !string.Equals(NewName, OldName, StringComparison.Ordinal);
    }

    /// <summary>
    /// 批量重命名：先算出每个文件的新名字并检查冲突（预览），确认后再改。
    /// 改的时候先全部改成临时名字再改成新名字，所以 a→b、b→a 这种互换也不会冲突；中途失败会把已改的改回去。
    /// </summary>
    public static class BatchRename
    {
        private static readonly char[] Invalid = System.IO.Path.GetInvalidFileNameChars();
        private static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        /// <summary>按规则算新名字（列表顺序就是序号顺序），并标出有问题的。</summary>
        public static void Plan(IList<RenameEntry> entries, RenameRule rule)
        {
            var dateCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                var ext = System.IO.Path.GetExtension(e.OldName);
                var stem = System.IO.Path.GetFileNameWithoutExtension(e.OldName);
                string name;
                switch (rule.Mode)
                {
                    case RenameMode.Replace:
                    {
                        var target = rule.IncludeExtension ? e.OldName : stem;
                        var replaced = string.IsNullOrEmpty(rule.Find) ? target : ReplaceText(target, rule.Find, rule.ReplaceWith ?? "", rule.IgnoreCase);
                        name = rule.IncludeExtension ? replaced : replaced + ext;
                        break;
                    }
                    case RenameMode.Affix:
                        name = (rule.Prefix ?? "") + stem + (rule.Suffix ?? "") + ext;
                        break;
                    case RenameMode.Number:
                        name = (rule.BaseName ?? "") + (rule.Start + i).ToString(CultureInfo.InvariantCulture).PadLeft(Math.Max(1, Math.Min(9, rule.Digits)), '0') + ext;
                        break;
                    default:
                    {
                        var stamp = e.Modified.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture);
                        dateCounts.TryGetValue(stamp + ext, out var n);
                        dateCounts[stamp + ext] = n + 1;
                        name = (rule.BaseName ?? "") + stamp + (n == 0 ? "" : "_" + (n + 1)) + ext;
                        break;
                    }
                }
                e.NewName = name;
                e.Problem = Check(name);
            }

            // 新名字之间重名，或者和文件夹里别的（不在这次改名范围里的）文件重名
            var byFolder = entries.Where(e => e.Problem == null).GroupBy(e => System.IO.Path.GetDirectoryName(e.Path), StringComparer.OrdinalIgnoreCase);
            foreach (var folder in byFolder)
            {
                var mine = new HashSet<string>(folder.Select(e => e.OldName), StringComparer.OrdinalIgnoreCase);
                foreach (var dup in folder.GroupBy(e => e.NewName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                {
                    foreach (var e in dup)
                        e.Problem = "和列表里另一个文件的新名字一样";
                }
                foreach (var e in folder.Where(e => e.Problem == null))
                {
                    if (mine.Contains(e.NewName))
                        continue;
                    var target = System.IO.Path.Combine(folder.Key, e.NewName);
                    if (File.Exists(target) || Directory.Exists(target))
                        e.Problem = "文件夹里已经有叫这个名字的文件";
                }
            }
        }

        private static string Check(string name)
        {
            if (string.IsNullOrWhiteSpace(System.IO.Path.GetFileNameWithoutExtension(name)) && !name.StartsWith(".", StringComparison.Ordinal))
                return "新名字是空的";
            if (string.IsNullOrWhiteSpace(name))
                return "新名字是空的";
            var bad = name.FirstOrDefault(c => Invalid.Contains(c));
            if (bad != default(char))
                return "名字里不能有 " + (bad < ' ' ? "控制字符" : bad.ToString());
            if (name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))
                return "名字不能以点或空格结尾";
            if (Reserved.Contains(System.IO.Path.GetFileNameWithoutExtension(name).ToUpperInvariant()))
                return "这是 Windows 保留的名字";
            if (name.Length > 200)
                return "名字太长了";
            return null;
        }

        private static string ReplaceText(string text, string find, string with, bool ignoreCase)
        {
            if (!ignoreCase)
                return text.Replace(find, with);
            var result = new System.Text.StringBuilder();
            var i = 0;
            while (true)
            {
                var j = text.IndexOf(find, i, StringComparison.OrdinalIgnoreCase);
                if (j < 0)
                    break;
                result.Append(text, i, j - i).Append(with);
                i = j + find.Length;
            }
            return result.Append(text, i, text.Length - i).ToString();
        }

        /// <summary>按计划改名，返回实际改了的（旧路径 → 新路径），可以拿去撤销。出错时已改的全部改回去再抛出。</summary>
        public static List<KeyValuePair<string, string>> Apply(IEnumerable<RenameEntry> entries)
        {
            var moves = entries.Where(e => e.Changes)
                .Select(e => new KeyValuePair<string, string>(e.Path, System.IO.Path.Combine(System.IO.Path.GetDirectoryName(e.Path), e.NewName)))
                .ToList();
            return Move(moves);
        }

        /// <summary>撤销：把 Apply 返回的改回去。</summary>
        public static void Undo(IEnumerable<KeyValuePair<string, string>> done)
        {
            Move(done.Select(m => new KeyValuePair<string, string>(m.Value, m.Key)).ToList());
        }

        private static List<KeyValuePair<string, string>> Move(List<KeyValuePair<string, string>> moves)
        {
            // 第一步：全部改成临时名字
            var staged = new List<(string from, string temp, string to)>();
            try
            {
                foreach (var m in moves)
                {
                    var temp = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(m.Key), "~ycbox-rename-" + Guid.NewGuid().ToString("N").Substring(0, 10));
                    File.Move(m.Key, temp);
                    staged.Add((m.Key, temp, m.Value));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                foreach (var s in staged)
                    TryMove(s.temp, s.from);
                throw new IOException(RenameError(ex), ex);
            }

            // 第二步：临时名字改成新名字
            var done = new List<(string from, string temp, string to)>();
            try
            {
                foreach (var s in staged)
                {
                    if (File.Exists(s.to) || Directory.Exists(s.to))
                        throw new IOException("“" + System.IO.Path.GetFileName(s.to) + "”已经存在");
                    File.Move(s.temp, s.to);
                    done.Add(s);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                foreach (var d in done)
                    TryMove(d.to, d.from);
                foreach (var s in staged.Except(done))
                    TryMove(s.temp, s.from);
                throw new IOException(RenameError(ex), ex);
            }
            return moves;
        }

        private static string RenameError(Exception ex) =>
            ex is UnauthorizedAccessException
                ? "没有权限改名（文件可能是只读的，或者在受保护的文件夹里）。已经全部改回原来的名字。"
                : "有文件改不了名（可能正被别的程序打开）：" + ex.Message + "。已经全部改回原来的名字。";

        private static void TryMove(string from, string to)
        {
            try
            {
                if (File.Exists(from))
                    File.Move(from, to);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }
    }
}
