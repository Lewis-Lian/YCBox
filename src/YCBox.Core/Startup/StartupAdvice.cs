using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YCBox.Core.Startup
{
    /// <summary>给常见启动项的建议：哪些最好留着，哪些只是自动更新。</summary>
    public static class StartupAdvice
    {
        private sealed class Rule
        {
            public string[] Files;
            public string Text;
        }

        private static readonly Rule[] Keep =
        {
            new Rule
            {
                Files = new[]
                {
                    "360tray.exe", "360sd.exe", "360rp.exe", "zhudongfangyu.exe", "hipstray.exe", "hipsdaemon.exe", "wsctrl.exe", "wsctrlsvc.exe",
                    "usysdiag.exe", "qqpctray.exe", "qqpcrtp.exe", "kxetray.exe", "kxescore.exe", "kwsprotect64.exe", "avp.exe", "avpui.exe",
                    "egui.exe", "ekrn.exe", "avastui.exe", "avgui.exe", "mcshield.exe", "bdagent.exe", "securityhealthsystray.exe",
                },
                Text = "安全软件，禁用后电脑会失去实时防护。",
            },
            new Rule
            {
                Files = new[] { "rtkauduservice64.exe", "rtkaudioservice64.exe", "ravcpl64.exe", "ravbg64.exe", "rtkngui64.exe", "rthdvcpl.exe", "waveshsvc64.exe", "maxxaudioproapp.exe" },
                Text = "声卡程序，禁用后插拔耳机可能不会自动切换。",
            },
            new Rule
            {
                Files = new[] { "syntpenh.exe", "syntphelper.exe", "etdctrl.exe", "etdservice.exe", "etdctrlhelper.exe", "apntex.exe", "hidfind.exe" },
                Text = "触摸板程序，禁用后触摸板的手势可能失效。",
            },
            new Rule
            {
                Files = new[] { "nvdisplay.container.exe", "atiesrxx.exe", "atieclxx.exe", "igfxcuiservice.exe" },
                Text = "显卡驱动的服务，禁用后显卡控制面板可能打不开。",
            },
            new Rule
            {
                Files = new[] { "ctfmon.exe" },
                Text = "输入法，禁用后可能没法切换中文输入。",
            },
        };

        private static readonly Dictionary<string, string> KeepByFile =
            Keep.SelectMany(r => r.Files.Select(f => new { f, r.Text })).ToDictionary(x => x.f, x => x.Text, StringComparer.OrdinalIgnoreCase);

        private static readonly string[] UpdaterWords = { "update", "updater", "upgrade", "升级", "更新" };

        internal static void Apply(StartupItem item)
        {
            var file = item.FilePath == null ? "" : Path.GetFileName(item.FilePath);
            if (KeepByFile.TryGetValue(file, out var text))
            {
                item.KeepAdvice = text;
                return;
            }
            var words = (item.Name + " " + item.DisplayName + " " + file).ToLowerInvariant();
            if (UpdaterWords.Any(w => words.Contains(w)))
                item.IsUpdater = true;
        }
    }
}
