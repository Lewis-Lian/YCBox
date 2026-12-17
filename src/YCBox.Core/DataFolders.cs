using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YCBox.Core
{
    /// <summary>设置页“数据与备份”里的一项：YCBox 在 %LocalAppData%\YCBox 下存的一类东西。</summary>
    public sealed class DataFolder
    {
        public string Key { get; internal set; }
        public string Title { get; internal set; }
        public string Description { get; internal set; }

        /// <summary>这一类包含的目录和文件（完整路径）。</summary>
        public IReadOnlyList<string> Paths { get; internal set; }

        /// <summary>能不能在设置里直接清除（备份类的不能：清了就没法恢复，要到对应页面里处理）。</summary>
        public bool CanClear { get; internal set; }

        /// <summary>清除前要提醒的后果。</summary>
        public string ClearWarning { get; internal set; }

        /// <summary>打开文件夹时打开哪一个。</summary>
        public string OpenPath => Paths.FirstOrDefault(p => Directory.Exists(p)) ?? Paths.FirstOrDefault();
    }

    /// <summary>YCBox 自己的数据：大小统计、打开、清除。</summary>
    public static class DataFolders
    {
        public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox");

        public static List<DataFolder> All(string root = null)
        {
            root = root ?? Root;
            string P(params string[] parts) => Path.Combine(new[] { root }.Concat(parts).ToArray());
            var rogue = P("流氓软件克星数据");
            return new List<DataFolder>
            {
                new DataFolder
                {
                    Key = "rogue-backups", Title = "流氓软件和右键菜单的备份",
                    Description = "处理流氓软件、修改右键菜单前的备份，恢复中心靠它还原。要清理请到恢复中心按批次删除。",
                    Paths = new[] { Path.Combine(rogue, "backups") },
                },
                new DataFolder
                {
                    Key = "shell-icons", Title = "外壳图标备份",
                    Description = "从“此电脑”和导航栏移除的图标的备份，打开开关恢复时要用。",
                    Paths = new[] { P("ShellIcons") }, CanClear = true,
                    ClearWarning = "清除后，已经移除的外壳图标就没法在 YCBox 里恢复了（软件重新安装或登录时可能会自己加回来）。",
                },
                new DataFolder
                {
                    Key = "leftover-backups", Title = "卸载残留备份",
                    Description = "软件卸载后清理残留时，删除的注册表项和文件先备份在这里。",
                    Paths = new[] { P("Backups") }, CanClear = true,
                    ClearWarning = "清除后，之前删掉的卸载残留就没法从备份找回了。",
                },
                new DataFolder
                {
                    Key = "logs", Title = "报告和日志",
                    Description = "流氓软件扫描报告、处理日志、更新日志，只用来回看和排查问题。",
                    Paths = new[] { Path.Combine(rogue, "reports"), Path.Combine(rogue, "logs"), P("update.log") }, CanClear = true,
                },
                new DataFolder
                {
                    Key = "rules", Title = "下载的规则",
                    Description = "更新过的垃圾清理规则和流氓软件识别规则。清除后改用程序自带的版本，可以随时再更新。",
                    Paths = new[] { P("Rules"), P("RogueRules") }, CanClear = true,
                    ClearWarning = "清除后改用程序自带的规则（可能比较旧），重启 YCBox 后生效。",
                },
                new DataFolder
                {
                    Key = "certblock", Title = "软件拦截名单",
                    Description = "更新过的厂商证书名单。里面可能有你已经拦截、但上游已删掉的证书，取消拦截时要用，所以不在这里清除。",
                    Paths = new[] { P("CertBlock") },
                },
                new DataFolder
                {
                    Key = "tools", Title = "下载的工具",
                    Description = "在常用工具页下载的 Everything、Rufus、Office Tool Plus、HiBit Uninstaller，连同它们自己的设置。放在程序文件夹的 Tools 里，清除后需要时再下载。",
                    Paths = new[] { Tools.ToolCatalog.Root }, CanClear = true,
                    ClearWarning = "工具正在运行时它的文件删不掉，先关掉它们。",
                },
            };
        }

        /// <summary>占用的字节数（读不了的文件跳过）。</summary>
        public static long Size(DataFolder folder)
        {
            long total = 0;
            foreach (var path in folder.Paths)
            {
                try
                {
                    if (File.Exists(path))
                        total += new FileInfo(path).Length;
                    else if (Directory.Exists(path))
                        total += Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(f => SafeLength(f));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
            return total;
        }

        private static long SafeLength(string file)
        {
            try
            {
                return new FileInfo(file).Length;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return 0;
            }
        }

        /// <summary>清除这一类（不能清除的什么都不做）。返回没删掉的个数（被占用等）。</summary>
        public static int Clear(DataFolder folder)
        {
            if (!folder.CanClear)
                return 0;
            var failed = 0;
            foreach (var path in folder.Paths)
            {
                try
                {
                    if (File.Exists(path))
                        File.Delete(path);
                    else if (Directory.Exists(path))
                        Directory.Delete(path, true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    failed++;
                }
            }
            return failed;
        }
    }
}
