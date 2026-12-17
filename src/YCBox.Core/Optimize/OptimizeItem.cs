using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace YCBox.Core.Optimize
{
    /// <summary>改完之后怎样生效。</summary>
    public enum OptimizeEffect
    {
        /// <summary>马上生效（或下次打开相关程序时）。</summary>
        Immediate,
        /// <summary>重启资源管理器后生效。</summary>
        Explorer,
        /// <summary>注销重新登录后生效。</summary>
        SignOut,
        /// <summary>重启电脑后生效。</summary>
        Reboot,
    }

    public enum OptimizeValueKind
    {
        DWord,
        String,
        /// <summary>注册表键存在就算优化了（例如 Win11 经典右键菜单）。</summary>
        Key,
    }

    public enum OptimizeState
    {
        NotOptimized,
        /// <summary>只改了一部分（几个值里有的是优化值，有的不是）。</summary>
        Partial,
        Optimized,
    }

    /// <summary>优化项里的一个注册表值。</summary>
    public sealed class OptimizeSetting
    {
        public RegistryHive Hive { get; internal set; }
        public string Path { get; internal set; }

        /// <summary>值名；空字符串是键的默认值。Key 类型时不用。</summary>
        public string Name { get; internal set; }

        public OptimizeValueKind Kind { get; internal set; }

        /// <summary>优化后的值（int 或 string）。</summary>
        public object Optimized { get; internal set; }

        /// <summary>Windows 默认的值；null 表示默认没有这个值（还原时删掉）。</summary>
        public object Default { get; internal set; }

        /// <summary>Key 类型还原时删除的键（连同子键）。</summary>
        public string DeleteKeyPath { get; internal set; }

        public string Describe() =>
            (Hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE\\" : "HKEY_CURRENT_USER\\") + Path +
            (Kind == OptimizeValueKind.Key ? "" : "\\" + (string.IsNullOrEmpty(Name) ? "(默认)" : Name) + " = " + Optimized);
    }

    /// <summary>一个优化项：一个或几个注册表值，一起改、一起还原。</summary>
    public sealed class OptimizeItem
    {
        public string Id { get; internal set; }
        public string Category { get; internal set; }
        public string Title { get; internal set; }
        public string Description { get; internal set; }

        /// <summary>需要注意的地方（有就在界面上用琥珀色显示，应用前也会提醒）。</summary>
        public string Note { get; internal set; }

        /// <summary>推荐：对绝大多数人只有好处，“勾选推荐项”会选上它。</summary>
        public bool Recommended { get; internal set; }

        public OptimizeEffect Effect { get; internal set; }

        /// <summary>适用的最低 Windows 版本（含）。</summary>
        public Version MinVersion { get; internal set; } = OptimizeCatalog.Win7;

        /// <summary>适用的最高 Windows 版本（不含）；null 表示没有上限。</summary>
        public Version MaxVersion { get; internal set; }

        public IReadOnlyList<OptimizeSetting> Settings { get; internal set; } = new OptimizeSetting[0];

        public bool AppliesTo(Version os) => os >= MinVersion && (MaxVersion == null || os < MaxVersion);

        public override string ToString() => Id;
    }
}
