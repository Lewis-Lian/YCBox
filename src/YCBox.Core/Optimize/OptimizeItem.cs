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

    /// <summary>基础优化（对绝大多数人只有好处）还是进阶优化（各有取舍）。</summary>
    public enum OptimizeLevel
    {
        Basic,
        Advanced,
    }

    /// <summary>优化项的依据从哪来。</summary>
    public enum OptimizeSourceKind
    {
        /// <summary>微软官方文档：组策略、Policy CSP、Edge 策略、Win32 API 文档。</summary>
        Official,
        /// <summary>系统设置界面（设置、文件夹选项、控制面板）里某个开关背后的值。</summary>
        Settings,
        /// <summary>微软没有公开说明，社区对照整理出来的值。</summary>
        Community,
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

        /// <summary>Key 类型还原时，从 Path 往上删到这一层为止（只删 YCBox 建出来的空键）。</summary>
        public string DeleteKeyPath { get; internal set; }

        /// <summary>
        /// 不为 0 时，这是一个用文字存的“标志位”值（如粘滞键的 Flags）：优化只清掉这几位，其他位保持用户原来的设置。
        /// </summary>
        public int FlagsOff { get; internal set; }

        /// <summary>改当前用户的设置（备份按账号分开记）；本机和登录界面的设置所有账号共用。</summary>
        public bool IsPerUser => Hive == RegistryHive.CurrentUser;

        public string Describe() =>
            (Hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE\\" : Hive == RegistryHive.Users ? "HKEY_USERS\\" : "HKEY_CURRENT_USER\\") + Path +
            (Kind == OptimizeValueKind.Key ? ""
                : "\\" + (string.IsNullOrEmpty(Name) ? "(默认)" : Name) + (FlagsOff != 0 ? " 去掉标志位 0x" + FlagsOff.ToString("X") : " = " + Optimized));
    }

    /// <summary>一个优化项：一个或几个注册表值，一起改、一起还原。</summary>
    public sealed class OptimizeItem
    {
        public string Id { get; internal set; }
        public string Category { get; internal set; }

        /// <summary>按分类定：进阶分类里的项是进阶优化。</summary>
        public OptimizeLevel Level { get; internal set; }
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

        /// <summary>这一段版本里不适用（含 SkipFrom，不含 SkipTo），例如某个功能在 Win11 早期版本里被去掉了。</summary>
        public Version SkipFrom { get; internal set; }
        public Version SkipTo { get; internal set; }

        /// <summary>Note 只在这一段版本里显示（为 null 表示不限）。</summary>
        public Version NoteFrom { get; internal set; }
        public Version NoteTo { get; internal set; }

        /// <summary>依据的类型。</summary>
        public OptimizeSourceKind SourceKind { get; internal set; }

        /// <summary>依据：文档名称和链接，或对应的设置开关。</summary>
        public string Source { get; internal set; }

        public string SourceLabel
        {
            get
            {
                switch (SourceKind)
                {
                    case OptimizeSourceKind.Official: return "微软官方文档";
                    case OptimizeSourceKind.Settings: return "系统设置里的开关";
                    default: return "社区整理（微软未公开）";
                }
            }
        }

        /// <summary>
        /// 改完注册表后还要运行的系统命令（powercfg 的参数），例如关闭休眠要让 powercfg 删掉休眠文件。
        /// 为 null 表示只改注册表。
        /// </summary>
        public string ApplyCommand { get; internal set; }

        /// <summary>还原时运行的系统命令（powercfg 的参数）。</summary>
        public string RestoreCommand { get; internal set; }

        /// <summary>装了 Edge 才显示。</summary>
        public bool NeedsEdge { get; internal set; }

        public IReadOnlyList<OptimizeSetting> Settings { get; internal set; } = new OptimizeSetting[0];

        public bool AppliesTo(Version os) =>
            os >= MinVersion && (MaxVersion == null || os < MaxVersion) && !(SkipFrom != null && os >= SkipFrom && (SkipTo == null || os < SkipTo));

        /// <summary>这个系统上要显示的注意事项（没有返回 null）。</summary>
        public string NoteFor(Version os) =>
            Note != null && (NoteFrom == null || os >= NoteFrom) && (NoteTo == null || os < NoteTo) ? Note : null;

        public override string ToString() => Id;
    }
}
