using System;
using System.Collections.Generic;

namespace YCBox.Core.Uninstall
{
    /// <summary>
    /// 常见的 Windows 预装应用：中文名、一句话说明、要不要建议保留。
    /// 按包名（Get-AppxPackage 的 Name）查；不在表里的应用用它自己清单里的名字。
    /// </summary>
    public static class StoreAppCatalog
    {
        public sealed class Entry
        {
            public Entry(string name, string description, string keep = null)
            {
                Name = name;
                Description = description;
                KeepReason = keep;
            }

            public string Name { get; }
            public string Description { get; }

            /// <summary>建议保留的原因；可以放心卸载的为 null。</summary>
            public string KeepReason { get; }
        }

        private const string Codec = "照片、播放器打开这种格式要用到它。";
        private const string Xbox = "用 Xbox 或微软账号登录的游戏要用到它。";

        private static readonly Dictionary<string, Entry> Known = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft.WindowsStore"] = new Entry("微软商店", "下载和更新商店应用。", "卸载后装不了商店应用，预装应用也收不到更新。"),
            ["Microsoft.StorePurchaseApp"] = new Entry("商店购买", "微软商店的付款组件。", "微软商店买东西要用到它。"),
            ["Microsoft.DesktopAppInstaller"] = new Entry("应用安装程序", "安装 .appx / .msix 安装包，也提供 winget 命令。", "装 .msix 安装包和用 winget 都要靠它。"),
            ["Microsoft.Windows.Photos"] = new Entry("照片", "看图片和视频，简单剪辑。"),
            ["Microsoft.WindowsCalculator"] = new Entry("计算器", "系统自带的计算器。"),
            ["Microsoft.WindowsNotepad"] = new Entry("记事本", "系统自带的记事本。", "很多软件和文本文件默认用它打开。"),
            ["Microsoft.Paint"] = new Entry("画图", "系统自带的画图工具。"),
            ["Microsoft.MSPaint"] = new Entry("画图 3D", "做简单的 3D 图形。"),
            ["Microsoft.ScreenSketch"] = new Entry("截图工具", "截屏和标注，Win+Shift+S 就是它。"),
            ["Microsoft.WindowsCamera"] = new Entry("相机", "用摄像头拍照、录像。"),
            ["Microsoft.WindowsAlarms"] = new Entry("时钟", "闹钟、计时器和专注时段。"),
            ["Microsoft.WindowsSoundRecorder"] = new Entry("录音机", "用麦克风录音。"),
            ["Microsoft.ZuneMusic"] = new Entry("媒体播放器", "播放音乐和视频（以前叫 Groove 音乐）。"),
            ["Microsoft.ZuneVideo"] = new Entry("电影和电视", "播放本地视频，也卖影视。"),
            ["Microsoft.BingWeather"] = new Entry("天气", "看天气预报。"),
            ["Microsoft.BingNews"] = new Entry("资讯", "微软的新闻资讯应用。"),
            ["Microsoft.BingSearch"] = new Entry("必应搜索", "任务栏搜索里的必应网页搜索。"),
            ["Microsoft.BingFinance"] = new Entry("财经", "看股票和财经新闻。"),
            ["Microsoft.BingSports"] = new Entry("体育", "看体育新闻和比分。"),
            ["Microsoft.GetHelp"] = new Entry("获取帮助", "微软的在线帮助和客服。"),
            ["Microsoft.Getstarted"] = new Entry("使用技巧", "介绍 Windows 新功能的提示应用。"),
            ["Microsoft.MicrosoftOfficeHub"] = new Entry("Microsoft 365", "Office 的入口和推广，不是 Office 本身。"),
            ["Microsoft.Office.OneNote"] = new Entry("OneNote", "微软的笔记应用。"),
            ["Microsoft.MicrosoftSolitaireCollection"] = new Entry("纸牌游戏", "空当接龙、蜘蛛纸牌等，带广告。"),
            ["Microsoft.MicrosoftStickyNotes"] = new Entry("便笺", "贴在桌面上的便签。"),
            ["Microsoft.People"] = new Entry("人脉", "通讯录。"),
            ["Microsoft.Todos"] = new Entry("Microsoft To Do", "待办清单。"),
            ["Microsoft.PowerAutomateDesktop"] = new Entry("Power Automate", "把重复的电脑操作做成自动流程。"),
            ["Microsoft.WindowsFeedbackHub"] = new Entry("反馈中心", "给微软提交问题和建议。"),
            ["Microsoft.WindowsMaps"] = new Entry("地图", "微软地图（国内数据很少）。"),
            ["Microsoft.YourPhone"] = new Entry("手机连接", "在电脑上看手机的消息、照片和通知。"),
            ["Microsoft.WindowsTerminal"] = new Entry("终端", "命令行窗口（PowerShell、命令提示符）。"),
            ["Microsoft.OutlookForWindows"] = new Entry("Outlook（新版）", "微软的邮件和日历应用。"),
            ["microsoft.windowscommunicationsapps"] = new Entry("邮件和日历", "旧版的邮件和日历应用。"),
            ["Microsoft.549981C3F5F10"] = new Entry("Cortana", "微软小娜语音助手，国内基本用不上。"),
            ["Microsoft.Copilot"] = new Entry("Copilot", "微软的 AI 助手。"),
            ["Microsoft.Windows.Ai.Copilot.Provider"] = new Entry("Copilot 组件", "Copilot 的系统组件。"),
            ["MicrosoftCorporationII.QuickAssist"] = new Entry("快速助手", "让别人远程帮你操作电脑。"),
            ["MicrosoftTeams"] = new Entry("Teams（个人版）", "微软的聊天和会议应用。"),
            ["MSTeams"] = new Entry("Teams", "微软的聊天和会议应用。"),
            ["MicrosoftCorporationII.MicrosoftFamily"] = new Entry("家庭安全", "家长管理孩子的设备使用。"),
            ["Clipchamp.Clipchamp"] = new Entry("Clipchamp", "微软的视频剪辑应用。"),
            ["MicrosoftWindows.Client.WebExperience"] = new Entry("小组件", "任务栏左边的天气和资讯面板。"),
            ["Microsoft.Windows.DevHome"] = new Entry("开发人员主页", "给程序员用的仪表板。"),
            ["Microsoft.MixedReality.Portal"] = new Entry("混合现实门户", "连接 VR 头显用的，没有头显用不上。"),
            ["Microsoft.Microsoft3DViewer"] = new Entry("3D 查看器", "查看 3D 模型。"),
            ["Microsoft.SkypeApp"] = new Entry("Skype", "网络电话，已经停止服务。"),
            ["Microsoft.Wallet"] = new Entry("钱包", "微软支付，国内用不上。"),
            ["Microsoft.Messaging"] = new Entry("消息", "旧版的短信应用。"),
            ["Microsoft.OneConnect"] = new Entry("移动套餐", "购买移动数据套餐，国内用不上。"),
            ["Microsoft.Print3D"] = new Entry("3D 打印", "准备 3D 打印的模型。"),
            ["Microsoft.XboxApp"] = new Entry("Xbox 主机小帮手", "旧版 Xbox 应用。"),
            ["Microsoft.GamingApp"] = new Entry("Xbox", "Xbox 和 PC Game Pass 游戏。"),
            ["Microsoft.XboxGamingOverlay"] = new Entry("Xbox Game Bar", "Win+G 打开的游戏工具栏，可以录屏。"),
            ["Microsoft.XboxGameOverlay"] = new Entry("Xbox 游戏覆盖", "Game Bar 的组件。"),
            ["Microsoft.XboxSpeechToTextOverlay"] = new Entry("Xbox 语音转文字", "游戏聊天的语音转文字。"),
            ["Microsoft.Xbox.TCUI"] = new Entry("Xbox 界面组件", "游戏里的 Xbox 好友和成就界面。", Xbox),
            ["Microsoft.XboxIdentityProvider"] = new Entry("Xbox 登录组件", "游戏里登录 Xbox 账号。", Xbox),
            ["Microsoft.HEIFImageExtension"] = new Entry("HEIF 图像扩展", "打开苹果手机拍的 .heic 照片。", Codec),
            ["Microsoft.HEVCVideoExtension"] = new Entry("HEVC 视频扩展", "播放 H.265 编码的视频。", Codec),
            ["Microsoft.VP9VideoExtensions"] = new Entry("VP9 视频扩展", "播放 VP9 编码的视频。", Codec),
            ["Microsoft.AV1VideoExtension"] = new Entry("AV1 视频扩展", "播放 AV1 编码的视频。", Codec),
            ["Microsoft.MPEG2VideoExtension"] = new Entry("MPEG-2 视频扩展", "播放 MPEG-2 编码的视频。", Codec),
            ["Microsoft.WebMediaExtensions"] = new Entry("网页媒体扩展", "播放 OGG、Vorbis、Theora 格式。", Codec),
            ["Microsoft.WebpImageExtension"] = new Entry("WebP 图像扩展", "打开 .webp 图片。", Codec),
            ["Microsoft.RawImageExtension"] = new Entry("RAW 图像扩展", "打开相机拍的 RAW 照片。", Codec),
            ["Microsoft.SecHealthUI"] = new Entry("Windows 安全中心", "杀毒和防火墙的设置界面。", "卸载后打不开 Windows 安全中心。"),
            ["Microsoft.WindowsAppRuntime"] = new Entry("Windows 应用运行时", "其他应用要用到的运行库。", "其他应用要用到它。"),
        };

        private static readonly KeyValuePair<string, Entry>[] Prefixes =
        {
            new KeyValuePair<string, Entry>("Microsoft.LanguageExperiencePack", new Entry("语言包", "Windows 界面的显示语言。", "这是界面语言，卸载后界面可能变回英文。")),
            new KeyValuePair<string, Entry>("Microsoft.WindowsAppRuntime", new Entry("Windows 应用运行时", "其他应用要用到的运行库。", "其他应用要用到它。")),
            new KeyValuePair<string, Entry>("Microsoft.UI.Xaml", new Entry("界面运行库", "其他应用要用到的运行库。", "其他应用要用到它。")),
            new KeyValuePair<string, Entry>("Microsoft.VCLibs", new Entry("VC++ 运行库", "其他应用要用到的运行库。", "其他应用要用到它。")),
            new KeyValuePair<string, Entry>("Microsoft.NET.Native", new Entry(".NET 运行库", "其他应用要用到的运行库。", "其他应用要用到它。")),
        };

        /// <summary>按包名查；查不到返回 null。</summary>
        public static Entry Find(string packageName)
        {
            if (string.IsNullOrEmpty(packageName))
                return null;
            if (Known.TryGetValue(packageName, out var entry))
                return entry;
            foreach (var p in Prefixes)
                if (packageName.StartsWith(p.Key, StringComparison.OrdinalIgnoreCase))
                    return p.Value;
            return null;
        }
    }
}
