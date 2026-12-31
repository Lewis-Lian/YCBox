using System;
using System.IO;
using System.Text.Json;

namespace YCBox.Core
{
    /// <summary>
    /// YCBox 的设置，存在 数据目录的 settings.json。文件坏了、版本不认识都按默认值来，不影响使用。
    /// </summary>
    public sealed class AppSettings
    {
        /// <summary>
        /// 启动后打开的页面：0 垃圾清理 … 6 右键菜单（和左侧导航顺序一致），7 首页（原来的“快速开始”，后加的，所以排在最后）。
        /// 新用户默认打开首页；以前保存过设置的用户保持原来的选择。
        /// </summary>
        public int StartPage { get; set; } = HomePage;

        /// <summary>记住窗口大小和位置。</summary>
        public bool RememberWindow { get; set; } = true;

        public double? WindowLeft { get; set; }
        public double? WindowTop { get; set; }
        public double? WindowWidth { get; set; }
        public double? WindowHeight { get; set; }

        /// <summary>保存位置时窗口所在屏幕的缩放（1.25 = 125%）。旧版没有这一项。</summary>
        public double? WindowScale { get; set; }
        public bool WindowMaximized { get; set; }

        /// <summary>打开 YCBox 时自动检查新版本。</summary>
        public bool AutoCheckUpdate { get; set; } = true;

        /// <summary>每周自动更新一次三套规则（垃圾清理规则、软件拦截名单、流氓软件识别规则）。</summary>
        public bool AutoUpdateRules { get; set; }

        /// <summary>常用工具里放在 GitHub 上的工具（Rufus、Office Tool Plus）先从国内开源镜像站下载。</summary>
        public bool ToolsPreferMirror { get; set; } = true;

        /// <summary>上次自动更新规则的时间。</summary>
        public DateTimeOffset? LastRulesUpdate { get; set; }

        /// <summary>上次尝试自动更新规则的时间（不管成没成功）。</summary>
        public DateTimeOffset? LastRulesAttempt { get; set; }

        public const int PageCount = 13;

        /// <summary>StartPage 里“首页”的编号（以前叫“快速开始”，存的编号不变）。</summary>
        public const int HomePage = 7;

        /// <summary>StartPage 里“常用工具”的编号。</summary>
        public const int ToolsPage = 8;

        /// <summary>StartPage 里“打印修复”的编号。</summary>
        public const int PrinterPage = 9;

        /// <summary>StartPage 里“系统优化”的编号。</summary>
        public const int OptimizePage = 10;

        /// <summary>StartPage 里“办公应用”的编号。</summary>
        public const int AppsPage = 11;

        /// <summary>StartPage 里“深度清理”的编号。</summary>
        public const int DeepCleanPage = 12;

        public static string DefaultPath => AppPaths.Data("settings.json");

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };

        public static AppSettings Load(string path = null)
        {
            path = path ?? DefaultPath;
            try
            {
                if (File.Exists(path))
                {
                    var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllBytes(path)) ?? new AppSettings();
                    settings.Normalize();
                    return settings;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
            }
            return new AppSettings();
        }

        /// <summary>保存（先写临时文件再替换，写一半断电也不会坏）。失败返回 false，不抛异常。</summary>
        public bool Save(string path = null)
        {
            path = path ?? DefaultPath;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temp = path + ".tmp";
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions));
                if (File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>该不该自动更新规则了：开着、离上次成功超过 7 天，而且离上次尝试超过 1 天（失败了隔天再试）。</summary>
        public bool RulesUpdateDue(DateTimeOffset now) =>
            AutoUpdateRules && Passed(LastRulesUpdate, now, 7) && Passed(LastRulesAttempt, now, 1);

        /// <summary>从没有过、过了这么多天，或者系统时间被往回调过。</summary>
        private static bool Passed(DateTimeOffset? last, DateTimeOffset now, int days) =>
            last == null || now - last.Value >= TimeSpan.FromDays(days) || last.Value > now;

        private void Normalize()
        {
            if (StartPage < 0 || StartPage >= PageCount)
                StartPage = HomePage;
            bool Bad(double? value) => value.HasValue && (double.IsNaN(value.Value) || double.IsInfinity(value.Value));
            if (Bad(WindowLeft) || Bad(WindowTop) || Bad(WindowWidth) || Bad(WindowHeight) || WindowWidth <= 0 || WindowHeight <= 0)
                WindowLeft = WindowTop = WindowWidth = WindowHeight = null;
            if (Bad(WindowScale) || WindowScale < 0.5 || WindowScale > 10)
                WindowScale = null;
        }
    }
}
