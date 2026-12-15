using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace YCBox.Core.Space
{
    /// <summary>说明的语气：能清理、个人文件、不要动。</summary>
    public enum HintKind
    {
        Info,
        /// <summary>可以用“垃圾清理”处理。</summary>
        Cleanable,
        /// <summary>系统或软件需要，不要手动删除。</summary>
        Keep,
    }

    public sealed class SpaceHint
    {
        public SpaceHint(HintKind kind, string text)
        {
            Kind = kind;
            Text = text;
        }

        public HintKind Kind { get; }
        public string Text { get; }
    }

    /// <summary>
    /// 常见大文件夹/大文件的中文说明：是什么、能不能删、该用什么方式处理。
    /// 路径按“相对于系统盘”匹配，用户目录用 * 代替用户名。
    /// </summary>
    public static class SpaceHints
    {
        private static readonly List<KeyValuePair<Regex, SpaceHint>> Rules = new List<KeyValuePair<Regex, SpaceHint>>();

        static SpaceHints()
        {
            Add(@"Windows\WinSxS", HintKind.Keep, "系统组件存储。显示的大小偏大（很多文件是硬链接，被重复计算）。不要手动删除，可用垃圾清理里的“Windows 更新清理”缩小。");
            Add(@"Windows\Installer", HintKind.Keep, "软件的安装缓存。删除后软件可能无法卸载或修复，不要手动删除。");
            Add(@"Windows\SoftwareDistribution", HintKind.Cleanable, "Windows 更新的下载缓存，可以用“垃圾清理”清理。");
            Add(@"Windows\Temp", HintKind.Cleanable, "系统临时文件，可以用“垃圾清理”清理。");
            Add(@"Windows\Logs", HintKind.Cleanable, "系统日志，可以用“垃圾清理”清理。");
            Add(@"Windows\System32\DriverStore", HintKind.Keep, "驱动程序仓库。不要手动删除，旧驱动可在垃圾清理的高级视图里清理。");
            Add(@"Windows\System32", HintKind.Keep, "Windows 核心文件，不要动。");
            Add(@"Windows\SysWOW64", HintKind.Keep, "Windows 32 位兼容文件，不要动。");
            Add(@"Windows", HintKind.Keep, "Windows 系统文件。不要手动删除，可清理的部分请用“垃圾清理”。");
            Add(@"Windows.old", HintKind.Cleanable, "以前的 Windows 安装，可在垃圾清理的高级视图里清理（之后无法回退系统）。");
            Add(@"pagefile.sys", HintKind.Keep, "虚拟内存文件，由系统管理，不要删除。");
            Add(@"swapfile.sys", HintKind.Keep, "系统交换文件，由系统管理，不要删除。");
            Add(@"hiberfil.sys", HintKind.Info, "休眠文件。不用“休眠”功能的话，可以关闭休眠让它消失。");
            Add(@"$Recycle.Bin", HintKind.Cleanable, "回收站。确认没有要找回的文件后，可以清空。");
            Add(@"System Volume Information", HintKind.Keep, "系统还原点。可以在“系统属性 → 系统保护”里调小占用。");
            Add(@"Program Files", HintKind.Keep, "已安装的软件。请通过“设置 → 应用”或“控制面板 → 卸载程序”删除。");
            Add(@"Program Files (x86)", HintKind.Keep, "已安装的 32 位软件。请通过卸载程序删除。");
            Add(@"ProgramData\Package Cache", HintKind.Keep, "软件安装包缓存，删除后软件可能无法修复或卸载。");
            Add(@"ProgramData", HintKind.Keep, "软件的公共数据，不要整个删除。");
            Add(@"Users\*\AppData\Local\Temp", HintKind.Cleanable, "临时文件，可以用“垃圾清理”清理。");
            Add(@"Users\*\AppData\Local\Microsoft\Windows\INetCache", HintKind.Cleanable, "网页缓存，可以用“垃圾清理”清理。");
            Add(@"Users\*\AppData", HintKind.Info, "软件的设置和缓存。占用大时先试试“垃圾清理”；也可以进去右键具体软件的文件夹，搬到其他盘。");
            Add(@"Users\*\Documents\WeChat Files", HintKind.Info, "微信的聊天图片和文件。可以在微信“设置 → 文件管理”里改到其他盘。");
            Add(@"Users\*\Documents\Tencent Files", HintKind.Info, "QQ 的聊天图片和文件。可以在 QQ 设置里改到其他盘。");
            Add(@"Users\*\Downloads", HintKind.Info, "下载的文件。看看有没有用完的安装包和压缩包。");
            Add(@"Users\*\Desktop", HintKind.Info, "桌面上的文件。");
            Add(@"Users\*\Documents", HintKind.Info, "你的文档。");
            Add(@"Users\*\Pictures", HintKind.Info, "你的图片。");
            Add(@"Users\*\Videos", HintKind.Info, "你的视频。");
            Add(@"Users\*\Music", HintKind.Info, "你的音乐。");
            Add(@"Users\*\OneDrive", HintKind.Info, "OneDrive 同步文件夹。只在云端的文件不占空间。");
            Add(@"Users", HintKind.Info, "各个用户的文件和软件数据。");
        }

        private static void Add(string relative, HintKind kind, string text)
        {
            var pattern = "^" + Regex.Escape(relative).Replace(@"\*", @"[^\\]+") + "$";
            Rules.Add(new KeyValuePair<Regex, SpaceHint>(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), new SpaceHint(kind, text)));
        }

        /// <summary>系统盘根目录，例如 "C:\"。</summary>
        public static string SystemRoot { get; set; } = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

        /// <summary>按完整路径查说明；不在系统盘或没有匹配时返回 null。</summary>
        public static SpaceHint For(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath) || !fullPath.StartsWith(SystemRoot, StringComparison.OrdinalIgnoreCase))
                return null;
            var relative = fullPath.Substring(SystemRoot.Length).TrimEnd('\\');
            if (relative.Length == 0)
                return null;
            foreach (var rule in Rules)
            {
                if (rule.Key.IsMatch(relative))
                    return rule.Value;
            }
            return null;
        }
    }
}
