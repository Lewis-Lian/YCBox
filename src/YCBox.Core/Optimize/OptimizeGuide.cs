using System;
using System.Collections.Generic;
using System.Linq;

namespace YCBox.Core.Optimize
{
    /// <summary>优化向导第一步问的“你的情况”，可以多选，也可以都不选。</summary>
    [Flags]
    public enum OptimizeProfile
    {
        None = 0,
        /// <summary>常打游戏。</summary>
        Gamer = 1,
        /// <summary>电脑比较老，想要更流畅。</summary>
        OldPc = 2,
        /// <summary>笔记本。</summary>
        Laptop = 4,
        /// <summary>在意隐私，尽量少给微软发数据。</summary>
        Privacy = 8,
        /// <summary>懂一些电脑。</summary>
        PowerUser = 16,
    }

    /// <summary>向导里的一项：对应优化清单里的一项，加上“适合谁”的建议和按情况默认勾不勾。</summary>
    public sealed class GuideEntry
    {
        internal GuideEntry(string id, string advice, OptimizeProfile suits, string group)
        {
            Id = id;
            Advice = advice;
            Suits = suits;
            Group = group;
        }

        public string Id { get; }

        /// <summary>适合谁、什么情况别选，用大白话说。</summary>
        public string Advice { get; }

        /// <summary>选了其中任何一种情况就默认勾选（推荐项不管选没选都勾）。</summary>
        public OptimizeProfile Suits { get; }

        /// <summary>这一步里的小标题。</summary>
        public string Group { get; }

        /// <summary>按用户选的情况，这一项要不要默认勾选。</summary>
        public bool SuitsProfile(OptimizeProfile profile) => (Suits & profile) != 0;
    }

    /// <summary>向导的一步：一个主题下的几项。</summary>
    public sealed class GuideStep
    {
        internal GuideStep(string key, string title, string heading, string intro, IReadOnlyList<GuideEntry> entries)
        {
            Key = key;
            Title = title;
            Heading = heading;
            Intro = intro;
            Entries = entries;
        }

        public string Key { get; }

        /// <summary>步骤条上的短名字。</summary>
        public string Title { get; }

        public string Heading { get; }
        public string Intro { get; }
        public IReadOnlyList<GuideEntry> Entries { get; }
    }

    /// <summary>
    /// 优化向导：先问几个关于自己的问题，再按主题一步步过一遍全部优化项（基础和进阶都有），
    /// 每项说明适合谁，按回答预先勾好，最后确认一次一起优化。
    /// 推荐项总是默认勾选；进阶项只在选了对应情况时才勾。
    /// </summary>
    public static class OptimizeGuide
    {
        private const OptimizeProfile Gamer = OptimizeProfile.Gamer;
        private const OptimizeProfile OldPc = OptimizeProfile.OldPc;
        private const OptimizeProfile Laptop = OptimizeProfile.Laptop;
        private const OptimizeProfile Privacy = OptimizeProfile.Privacy;
        private const OptimizeProfile PowerUser = OptimizeProfile.PowerUser;

        /// <summary>推荐项没写建议时显示的话。</summary>
        public const string RecommendedAdvice = "推荐：几乎人人适用，对日常使用没有影响。";

        private sealed class Builder
        {
            private readonly List<GuideEntry> _list = new List<GuideEntry>();
            private string _group;

            public Builder Group(string name)
            {
                _group = name;
                return this;
            }

            public Builder Add(string id, string advice = null, OptimizeProfile suits = OptimizeProfile.None)
            {
                _list.Add(new GuideEntry(id, advice, suits, _group));
                return this;
            }

            public IReadOnlyList<GuideEntry> Build() => _list;
        }

        public static IReadOnlyList<GuideStep> Steps { get; } = new[]
        {
            new GuideStep("ads", "广告打扰", "少点广告和打扰",
                "Windows 和 Edge 自带不少推广、提示和资讯。关掉它们不影响任何正常功能。",
                new Builder()
                    .Group("Windows 的推广和提示")
                    .Add("privacy-ad-id")
                    .Add("privacy-tailored")
                    .Add("privacy-tips")
                    .Add("privacy-lockscreen")
                    .Add("privacy-silent-install")
                    .Add("privacy-start-suggestions")
                    .Add("privacy-settings-ads")
                    .Add("privacy-welcome")
                    .Add("privacy-feedback")
                    .Add("privacy-search-highlights")
                    .Add("privacy-start-iris")
                    .Add("privacy-start-account")
                    .Add("privacy-finish-setup")
                    .Group("任务栏和文件夹里的推广")
                    .Add("taskbar-widgets", "推荐：想看天气可以留着，但它会在后台刷新资讯。")
                    .Add("taskbar-news", "推荐：想看天气可以留着，但它会在后台刷新资讯。")
                    .Add("taskbar-meet-now")
                    .Add("explorer-sync-ads")
                    .Add("explorer-office-files", "用 OneDrive、Office 在线文档的人留着更方便；只用本机文件的可以关。", Privacy)
                    .Add("privacy-copilot", "不用 Copilot 就关掉；常用它的留着。")
                    .Group("Edge 浏览器")
                    .Add("edge-first-run")
                    .Add("edge-startup-boost", "推荐：Edge 打开时会慢一点点，换来开机更轻快。")
                    .Add("edge-background", "推荐：Edge 的扩展和通知在关掉浏览器后就不再运行。")
                    .Add("edge-recommendations")
                    .Add("edge-shopping")
                    .Add("edge-newtab-content")
                    .Add("edge-sidebar", "用不到边栏里的 Copilot 和小工具就隐藏。")
                    .Build()),

            new GuideStep("privacy", "隐私", "少给微软发数据",
                "前几项人人适用。“进阶”几项会让一些排错和反馈功能用不了，在意隐私再选。",
                new Builder()
                    .Group("基础")
                    .Add("privacy-activity")
                    .Add("privacy-web-search", "推荐：想在开始菜单里直接搜网页的留着。")
                    .Add("privacy-ceip")
                    .Add("system-delivery-optimization", "推荐：只是不再用你的上传带宽帮别人下载更新，自己的更新照常。")
                    .Add("explorer-recent", "电脑有别人用的建议开；只有自己用的话，“最近使用”列表其实挺方便。", Privacy)
                    .Group("进阶（有取舍）")
                    .Add("privacy-telemetry", "在意隐私的开。Windows 照样能正常更新。", Privacy)
                    .Add("telemetry-service", "在意隐私的开。参加 Windows 预览体验计划的别开。", Privacy)
                    .Add("telemetry-app", "在意隐私的开，对日常使用几乎没有影响。", Privacy)
                    .Add("telemetry-error-reporting", "在意隐私的开。程序经常崩溃、要找原因的先别开。", Privacy)
                    .Add("system-remote-assistance", "从来不让别人远程帮忙的可以关；要远程帮忙时用“快速助手”也行。", Privacy | PowerUser)
                    .Build()),

            new GuideStep("habits", "使用习惯", "任务栏和文件夹，按习惯来",
                "这些没有好坏之分，看你怎么用顺手。文件夹的几项推荐大多数人打开。",
                new Builder()
                    .Group("文件夹")
                    .Add("explorer-extensions", "推荐：能分清文件到底是什么类型，不容易被伪装成文档的病毒骗。")
                    .Add("explorer-this-pc")
                    .Add("explorer-autoplay", "推荐：插 U 盘不会自动运行里面的东西，更安全。")
                    .Add("explorer-classic-menu", "推荐：习惯 Win10 右键菜单的人一定要开。")
                    .Add("explorer-hidden", "懂电脑的建议开；新手看到 AppData 这类文件夹可能误删。", PowerUser)
                    .Add("explorer-full-path", "经常在很多文件夹之间找文件的开。", PowerUser)
                    .Add("explorer-shortcut-suffix", "只是改快捷方式的名字，看个人喜好。", PowerUser)
                    .Group("任务栏")
                    .Add("taskbar-end-task", "常遇到程序卡死的开，比打开任务管理器快。", PowerUser | Gamer)
                    .Add("taskbar-combine-when-full", "习惯 Win7、Win10 那样每个窗口一个按钮的开。")
                    .Add("taskbar-all-tray-icons", "想一眼看到所有后台程序的开；图标多时会占地方。", PowerUser)
                    .Add("taskbar-search-icon", "任务栏比较挤时开，搜索时点放大镜或按 Win+S。")
                    .Add("taskbar-task-view", "不用多桌面、不点这个按钮的可以隐藏。")
                    .Add("taskbar-chat", "不用 Teams 聊天就隐藏。")
                    .Add("taskbar-seconds", "需要看秒的人开，比如抢票、对时间。")
                    .Build()),

            new GuideStep("speed", "流畅和游戏", "更流畅，玩游戏更顺手",
                "老电脑关掉一些特效会明显顺滑；玩游戏的建议关掉后台录制和误触的快捷键。",
                new Builder()
                    .Group("更流畅")
                    .Add("perf-menu-delay")
                    .Add("perf-min-animate", "老电脑、只有集成显卡的建议开；新电脑看不出区别。", OldPc)
                    .Add("perf-transparency", "老电脑建议开；新电脑看不出区别。", OldPc)
                    .Add("perf-aero-peek", "常误碰任务栏最右端、窗口突然变透明的开。", OldPc)
                    .Add("perf-background-apps", "笔记本省电、老电脑省内存。要收商店应用通知（邮件、闹钟）的别开。", Laptop | OldPc)
                    .Add("perf-startup-delay", "固态硬盘、启动项不多的电脑开；机械硬盘保持默认。")
                    .Add("system-separate-explorer", "资源管理器经常卡死、连带任务栏一起没反应的开。内存小的别开。")
                    .Group("游戏和键盘鼠标")
                    .Add("perf-game-dvr", "推荐：不用 Xbox 游戏栏录游戏视频的都适合。")
                    .Add("system-sticky-keys")
                    .Add("input-filter-keys")
                    .Add("input-mouse-accel", "玩射击游戏的建议开，瞄准更稳；办公为主保持默认。", Gamer)
                    .Add("input-numlock", "带独立小键盘的台式机开；没有小键盘的笔记本别开。")
                    .Build()),

            new GuideStep("system", "更新和系统", "更新和系统维护",
                "这几项都有取舍，大多是解决特定问题的。不确定就别勾，保持默认。",
                new Builder()
                    .Group("Windows 更新")
                    .Add("system-no-auto-reboot", "大多数人都适合：更新照样装，只是等你自己重启。", PowerUser | Gamer)
                    .Add("system-no-driver-updates", "驱动被 Windows 更新换坏过（比如显卡、声卡）的开。")
                    .Add("update-no-mrt", "装着别的杀毒软件、不需要它每月扫描的开。")
                    .Group("系统维护")
                    .Add("system-crash-no-reboot", "懂电脑的建议开，蓝屏时能看清错误代码。", PowerUser)
                    .Add("system-fast-startup", "装双系统、开机后驱动经常出问题的开；开机会慢几秒。")
                    .Add("system-hibernate-off", "台式机 C 盘紧张的可以开；笔记本常合盖休眠的别开。")
                    .Add("system-no-pca", "懂电脑、嫌兼容性提示烦的开。", PowerUser)
                    .Add("system-long-paths", "写代码、解压很深的文件夹时报“路径太长”的开。")
                    .Build()),
        };

        public static GuideEntry Find(string id) => Steps.SelectMany(s => s.Entries).FirstOrDefault(e => e.Id == id);

        /// <summary>这一项要不要默认勾选：推荐项总是勾；其余看选的情况。</summary>
        public static bool DefaultOn(OptimizeItem item, OptimizeProfile profile)
        {
            if (item.Recommended)
                return true;
            var entry = Find(item.Id);
            return entry != null && entry.SuitsProfile(profile);
        }

        /// <summary>这一项的建议：写了就用写的；推荐项没写用通用的话；其余没写返回 null。</summary>
        public static string AdviceFor(OptimizeItem item)
        {
            var entry = Find(item.Id);
            if (!string.IsNullOrEmpty(entry?.Advice))
                return entry.Advice;
            return item.Recommended ? RecommendedAdvice : null;
        }
    }
}
