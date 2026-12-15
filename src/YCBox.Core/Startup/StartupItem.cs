using System;
using Microsoft.Win32;

namespace YCBox.Core.Startup
{
    /// <summary>启动项登记在哪里。</summary>
    public enum StartupKind
    {
        /// <summary>注册表 Run 键。</summary>
        Run,
        /// <summary>“启动”文件夹里的快捷方式或文件。</summary>
        Folder,
        /// <summary>开机或登录时触发的计划任务。</summary>
        Task,
        /// <summary>自动启动的服务。</summary>
        Service,
    }

    /// <summary>一个开机自动运行的项目。</summary>
    public sealed class StartupItem
    {
        public StartupKind Kind { get; set; }

        /// <summary>登记时用的名字：注册表值名、文件名、任务名或服务名。</summary>
        public string Name { get; set; }

        /// <summary>给人看的名字：优先用程序的“文件说明”，没有时用登记名。</summary>
        public string DisplayName { get; set; }

        /// <summary>完整命令行（快捷方式为目标 + 参数）。</summary>
        public string Command { get; set; }

        /// <summary>从命令行里解析出的程序文件；解析不出时为空。</summary>
        public string FilePath { get; set; }

        /// <summary>程序的公司名称（文件属性里的“版权/公司”）。</summary>
        public string Publisher { get; set; }

        /// <summary>任务或服务自带的说明。</summary>
        public string Description { get; set; }

        public bool Enabled { get; set; }

        /// <summary>程序文件已经不存在（软件卸载后残留）。</summary>
        public bool FileMissing { get; set; }

        /// <summary>对所有用户生效（HKLM、公共启动文件夹、计划任务、服务）。</summary>
        public bool AllUsers { get; set; }

        /// <summary>位置说明，如“注册表 · 当前用户”。</summary>
        public string LocationText { get; set; }

        /// <summary>建议保留的原因（安全软件、声卡、触摸板等）；没有时为空。</summary>
        public string KeepAdvice { get; set; }

        /// <summary>看起来是软件的自动更新程序。</summary>
        public bool IsUpdater { get; set; }

        // ---- 各类登记的定位信息 ----

        internal RegistryHive Hive { get; set; }
        internal RegistryView View { get; set; }
        /// <summary>Run 键路径（不含 AutorunsDisabled）。</summary>
        internal string KeyPath { get; set; }
        /// <summary>StartupApproved 下对应的子键名：Run / Run32 / StartupFolder。</summary>
        internal string ApprovedKey { get; set; }
        /// <summary>值或文件放在 AutorunsDisabled 里（被 YCBox 在 Win7 上、或被 Autoruns 禁用）。</summary>
        internal bool InDisabledStore { get; set; }
        /// <summary>启动文件夹（不含 AutorunsDisabled）。</summary>
        internal string Folder { get; set; }
        /// <summary>启动文件夹里的文件完整路径。</summary>
        internal string EntryPath { get; set; }
        /// <summary>计划任务的完整路径，如 \GoogleUpdateTaskMachineCore。</summary>
        internal string TaskPath { get; set; }

        /// <summary>只有程序已经不存在的注册表项和启动文件夹项可以删除。</summary>
        public bool CanDelete => FileMissing && (Kind == StartupKind.Run || Kind == StartupKind.Folder);

        /// <summary>唯一标识，用来在刷新后找回同一项。</summary>
        public string Key
        {
            get
            {
                switch (Kind)
                {
                    case StartupKind.Run:
                        return "run|" + Hive + "|" + View + "|" + Name;
                    case StartupKind.Folder:
                        return "folder|" + Folder + "|" + Name;
                    case StartupKind.Task:
                        return "task|" + TaskPath;
                    default:
                        return "service|" + Name;
                }
            }
        }

        public override string ToString() => DisplayName + " (" + LocationText + ")";
    }
}
