using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using RogueCleanerV2;

namespace YCBox.Core.Rogue
{
    /// <summary>现在用的是哪份厂商规则。</summary>
    public sealed class RogueRuleSource
    {
        /// <summary>流氓软件克星的提交（随程序发布的是短哈希）。</summary>
        public string Commit { get; internal set; }

        public DateTimeOffset Date { get; internal set; }

        /// <summary>上游版本号，比如 2.0.16（看不出来是 null）。</summary>
        public string Version { get; internal set; }

        public bool IsDownloaded { get; internal set; }
        public int RuleCount { get; internal set; }
    }

    /// <summary>
    /// 流氓软件克星的厂商规则（RuleCatalog.Vendors）：“流氓软件”扫描靠它认厂商，“右键菜单”判断是不是第三方也靠它。
    /// 上游把规则写死在源码里；YCBox 不改上游源码，而是用反射把规则表换成下载的新规则。
    /// 换之前都要过一遍检查（上游自带的识别自检 + 常见正规软件不能被认成流氓厂商），不通过就退回原来的规则。
    /// 下载的规则存在 %LocalAppData%\YCBox\RogueRules，比随程序发布的新才用。
    /// </summary>
    public static class RogueRules
    {
        public const string FolderName = "RogueRules";
        public const string RulesFile = "rules.json";
        public const string SourceFile = "source.txt";

        /// <summary>随程序发布的规则对应的上游提交（更新 third_party/RogueCleaner 时一起改）。</summary>
        public const string BundledCommit = "683fe9c";
        public const string BundledVersion = "2.0.16";
        public static readonly DateTimeOffset BundledDate = new DateTimeOffset(2026, 8, 13, 0, 59, 12, TimeSpan.Zero);

        /// <summary>规则至少要有这么多个厂商，少了说明上游出了问题。</summary>
        internal const int MinRules = 15;
        internal const int MaxPatterns = 5000;

        public static string DownloadedDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", FolderName);

        private static readonly object Gate = new object();
        private static readonly FieldInfo VendorsField = typeof(RuleCatalog).GetField("Vendors", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly Type RuleType = typeof(RuleCatalog).GetNestedType("VendorRule", BindingFlags.NonPublic);
        private static bool _loaded;
        private static RogueRuleSource _current;

        /// <summary>随程序发布的规则（第一次碰规则表之前记下来）。</summary>
        private static readonly List<VendorRuleData> Bundled = Snapshot();

        /// <summary>现在用的是哪份规则（会先加载下载过的规则）。</summary>
        public static RogueRuleSource Current
        {
            get
            {
                EnsureLoaded();
                lock (Gate)
                    return _current;
            }
        }

        /// <summary>加载下载过的规则时出的问题（规则文件坏了、新规则没通过检查），给用户看的；没问题是 null。</summary>
        public static string LoadProblem { get; private set; }

        /// <summary>
        /// 下载过、比随程序发布的新，就换上。扫描和读取右键菜单前调用；只做一次。
        /// </summary>
        public static void EnsureLoaded()
        {
            lock (Gate)
            {
                if (_loaded)
                    return;
                _loaded = true;
                _current = BundledSource();
                var saved = ReadSource(DownloadedDir);
                if (saved == null || saved.Date <= BundledDate)
                    return;
                try
                {
                    var rules = ReadRules(Path.Combine(DownloadedDir, RulesFile));
                    var failures = TryApply(rules);
                    if (failures.Count > 0)
                    {
                        LoadProblem = "下载的规则没通过检查，已改用随程序发布的规则：" + failures[0];
                        return;
                    }
                    saved.RuleCount = rules.Count;
                    _current = saved;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidDataException)
                {
                    LoadProblem = "下载的规则读不出来，已改用随程序发布的规则。";
                }
            }
        }

        private static RogueRuleSource BundledSource() => new RogueRuleSource
        {
            Commit = BundledCommit, Date = BundledDate, Version = BundledVersion, RuleCount = Bundled.Count,
        };

        /// <summary>现在规则表里的规则。</summary>
        public static List<VendorRuleData> Snapshot()
        {
            var list = new List<VendorRuleData>();
            foreach (var item in (Array)VendorsField.GetValue(null))
            {
                list.Add(new VendorRuleData
                {
                    Name = (string)Field("Name").GetValue(item),
                    Snark = (string)Field("Snark").GetValue(item),
                    Boost = (int)Field("Boost").GetValue(item),
                    BehaviorOnly = (bool)Field("BehaviorOnly").GetValue(item),
                    Patterns = ((string[])Field("Patterns").GetValue(item) ?? new string[0]).ToArray(),
                    BadComponents = ((string[])Field("BadComponents").GetValue(item) ?? new string[0]).ToArray(),
                });
            }
            return list;
        }

        /// <summary>随程序发布的规则（副本，改了不影响原表）。</summary>
        /// <summary>
        /// 文字（名称、路径、公司名等）里出现了哪个厂商的关键词（只认真正的厂商规则，不认“弹窗/守护”这类行为规则）；没有是 null。
        /// 4 个字符以内的英文数字关键词要独立出现（“115” 不能匹配 “e1150.dll”）。
        /// </summary>
        public static string MatchVendor(params string[] texts)
        {
            EnsureLoaded();
            List<VendorRuleData> rules;
            lock (Gate)
                rules = Snapshot();
            foreach (var rule in rules.Where(r => !r.BehaviorOnly))
            {
                foreach (var text in texts)
                {
                    if (string.IsNullOrWhiteSpace(text))
                        continue;
                    if (rule.Patterns.Any(p => ContainsPattern(text, p)))
                        return rule.Name;
                }
            }
            return null;
        }

        private static bool IsAsciiWordChar(char c) => c < 128 && char.IsLetterOrDigit(c);

        internal static bool ContainsPattern(string text, string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern))
                return false;
            var shortWord = pattern.Length <= 4 && pattern.All(c => c < 128 && char.IsLetterOrDigit(c));
            var start = 0;
            while (true)
            {
                var index = text.IndexOf(pattern, start, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                    return false;
                if (!shortWord)
                    return true;
                var end = index + pattern.Length;
                // 边界只看英文字母和数字：“115网盘”里的 115 算独立出现
                if ((index == 0 || !IsAsciiWordChar(text[index - 1])) && (end >= text.Length || !IsAsciiWordChar(text[end])))
                    return true;
                start = index + 1;
            }
        }

        public static List<VendorRuleData> BundledRules() => Bundled.Select(r => new VendorRuleData
        {
            Name = r.Name, Snark = r.Snark, Boost = r.Boost, BehaviorOnly = r.BehaviorOnly,
            Patterns = r.Patterns.ToArray(), BadComponents = r.BadComponents.ToArray(),
        }).ToList();

        private static FieldInfo Field(string name) =>
            RuleType.GetField(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingFieldException("VendorRule", name);

        private static void Set(List<VendorRuleData> rules)
        {
            var array = Array.CreateInstance(RuleType, rules.Count);
            for (var i = 0; i < rules.Count; i++)
            {
                var rule = Activator.CreateInstance(RuleType, true);
                Field("Name").SetValue(rule, rules[i].Name);
                Field("Snark").SetValue(rule, rules[i].Snark ?? "");
                Field("Boost").SetValue(rule, rules[i].Boost);
                Field("BehaviorOnly").SetValue(rule, rules[i].BehaviorOnly);
                Field("Patterns").SetValue(rule, rules[i].Patterns.ToArray());
                Field("BadComponents").SetValue(rule, (rules[i].BadComponents ?? new string[0]).ToArray());
                array.SetValue(rule, i);
            }
            VendorsField.SetValue(null, array);
        }

        /// <summary>
        /// 换上新规则并检查；不通过就换回原来的规则。返回不通过的原因（空表示已换上）。
        /// </summary>
        internal static List<string> TryApply(List<VendorRuleData> rules)
        {
            var failures = CheckShape(rules);
            if (failures.Count > 0)
                return failures;
            lock (Gate)
            {
                var old = Snapshot();
                Set(rules);
                try
                {
                    failures.AddRange(RuleCatalog.RunIdentitySelfTests());
                    failures.AddRange(CheckLegitSoftware());
                }
                catch (Exception ex)
                {
                    failures.Add("检查规则时出错：" + ex.Message);
                }
                if (failures.Count > 0)
                    Set(old);
                return failures;
            }
        }

        /// <summary>规则本身的形状：数量、名字、关键词长度。</summary>
        internal static List<string> CheckShape(List<VendorRuleData> rules)
        {
            var failures = new List<string>();
            if (rules == null || rules.Count < MinRules)
            {
                failures.Add("规则只有 " + (rules?.Count ?? 0) + " 条，太少了");
                return failures;
            }
            var names = new HashSet<string>(StringComparer.Ordinal);
            var total = 0;
            foreach (var rule in rules)
            {
                if (string.IsNullOrWhiteSpace(rule.Name) || rule.Name.Length > 40 || !names.Add(rule.Name))
                    failures.Add("规则名字不对：" + rule.Name);
                if (rule.Boost < 0 || rule.Boost > 100)
                    failures.Add(rule.Name + " 的加分不在 0–100 之间");
                if (rule.Patterns == null || rule.Patterns.Length == 0)
                    failures.Add(rule.Name + " 没有关键词");
                foreach (var pattern in (rule.Patterns ?? new string[0]).Concat(rule.BadComponents ?? new string[0]))
                {
                    total++;
                    if (pattern == null || pattern.Trim().Length < 2 || pattern.Length > 200 || pattern.Any(char.IsControl))
                        failures.Add(rule.Name + " 有个关键词不对：“" + pattern + "”");
                }
            }
            if (total > MaxPatterns)
                failures.Add("关键词太多（" + total + " 个）");
            return failures;
        }

        /// <summary>常见的正规软件：不管规则怎么改，都不能被认成流氓厂商（否则会建议用户删掉它们的启动项和右键菜单）。</summary>
        internal static readonly string[][] LegitSoftware =
        {
            // 发布者, 产品名, 程序路径
            new[] { "Microsoft Corporation", "Microsoft Windows", @"C:\Windows\explorer.exe" },
            new[] { "Microsoft Corporation", "Microsoft Office", @"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE" },
            new[] { "Microsoft Corporation", "Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" },
            new[] { "Microsoft Corporation", "Windows Defender", @"C:\Program Files\Windows Defender\MSASCuiL.exe" },
            new[] { "Microsoft Corporation", "OneDrive", @"C:\Program Files\Microsoft OneDrive\OneDrive.exe" },
            new[] { "Google LLC", "Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe" },
            new[] { "Mozilla Corporation", "Mozilla Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe" },
            new[] { "NVIDIA Corporation", "NVIDIA Graphics Driver", @"C:\Program Files\NVIDIA Corporation\Display.NvContainer\NVDisplay.Container.exe" },
            new[] { "Intel Corporation", "Intel Graphics", @"C:\Windows\System32\igfxEM.exe" },
            new[] { "Advanced Micro Devices, Inc.", "AMD Software", @"C:\Program Files\AMD\CNext\CNext\RadeonSoftware.exe" },
            new[] { "Realtek Semiconductor", "Realtek High Definition Audio Driver", @"C:\Program Files\Realtek\Audio\HDA\RtkNGUI64.exe" },
            new[] { "Igor Pavlov", "7-Zip", @"C:\Program Files\7-Zip\7-zip.dll" },
            new[] { "Notepad++ Team", "Notepad++", @"C:\Program Files\Notepad++\notepad++.exe" },
            new[] { "VideoLAN", "VLC media player", @"C:\Program Files\VideoLAN\VLC\vlc.exe" },
            new[] { "Python Software Foundation", "Python 3.12", @"C:\Program Files\Python312\python.exe" },
            new[] { "Valve Corporation", "Steam", @"C:\Program Files (x86)\Steam\steam.exe" },
            new[] { "Logitech", "Logitech G HUB", @"C:\Program Files\LGHUB\lghub.exe" },
        };

        internal static List<string> CheckLegitSoftware()
        {
            var failures = new List<string>();
            foreach (var app in LegitSoftware)
            {
                var result = RuleCatalog.ResolveIdentity(new VendorEvidence()
                    .AddPublisher(app[0]).AddProduct(app[1]).AddHuman(app[1]).AddFile(app[2]).AddCommand("\"" + app[2] + "\""));
                if (result.Confirmed)
                    failures.Add("正规软件 " + app[1] + " 被认成了“" + result.Vendor + "”");
            }
            return failures;
        }

        // ---- 保存 / 读取 ----

        public sealed class RulesDocument
        {
            public string Version { get; set; }
            public List<VendorRuleData> Rules { get; set; }
        }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        internal static void Save(string dir, List<VendorRuleData> rules, string version, string commit, DateTimeOffset date, byte[] license)
        {
            Directory.CreateDirectory(dir);
            void Write(string name, byte[] bytes)
            {
                var temp = Path.Combine(dir, name + ".tmp");
                File.WriteAllBytes(temp, bytes);
                var target = Path.Combine(dir, name);
                if (File.Exists(target))
                    File.Delete(target);
                File.Move(temp, target);
            }
            // 先删 source.txt：中途失败时不会拿旧来源配新规则
            var sourcePath = Path.Combine(dir, SourceFile);
            if (File.Exists(sourcePath))
                File.Delete(sourcePath);
            Write(RulesFile, JsonSerializer.SerializeToUtf8Bytes(new RulesDocument { Version = version, Rules = rules }, JsonOptions));
            Write("LICENSE", license);
            Write(SourceFile, new UTF8Encoding(false).GetBytes(string.Join("\r\n",
                commit, date.ToString("o", CultureInfo.InvariantCulture), version ?? "",
                "https://github.com/" + RogueRuleUpdater.Repository + "/blob/" + commit + "/" + RogueRuleUpdater.SourcePath) + "\r\n"));
        }

        internal static List<VendorRuleData> ReadRules(string file)
        {
            var doc = JsonSerializer.Deserialize<RulesDocument>(File.ReadAllBytes(file));
            if (doc?.Rules == null)
                throw new InvalidDataException("规则文件是空的。");
            foreach (var rule in doc.Rules)
            {
                rule.Patterns = rule.Patterns ?? new string[0];
                rule.BadComponents = rule.BadComponents ?? new string[0];
            }
            return doc.Rules;
        }

        /// <summary>读 source.txt（提交、时间、版本号）；没有或看不懂返回 null。</summary>
        internal static RogueRuleSource ReadSource(string dir)
        {
            try
            {
                var file = Path.Combine(dir, SourceFile);
                if (!File.Exists(file) || !File.Exists(Path.Combine(dir, RulesFile)))
                    return null;
                var lines = File.ReadAllLines(file);
                if (lines.Length < 2 || !DateTimeOffset.TryParse(lines[1], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                    return null;
                return new RogueRuleSource
                {
                    Commit = lines[0].Trim(),
                    Date = date,
                    Version = lines.Length > 2 && lines[2].Trim().Length > 0 ? lines[2].Trim() : null,
                    IsDownloaded = true,
                };
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>更新成功后：记下新来源（规则已经在 TryApply 里换上了）。</summary>
        internal static void MarkCurrent(RogueRuleSource source)
        {
            lock (Gate)
            {
                _loaded = true;
                _current = source;
                LoadProblem = null;
            }
        }

        /// <summary>测试用：换回随程序发布的规则。</summary>
        internal static void ResetForTests()
        {
            lock (Gate)
            {
                Set(Bundled);
                _loaded = true;
                _current = BundledSource();
                LoadProblem = null;
            }
        }
    }
}
