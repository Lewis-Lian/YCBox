using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YCBox.Core
{
    /// <summary>设置页“数据与备份”里的一项：YCBox 在数据目录（默认是程序文件夹的 Data）下存的一类东西。</summary>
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
        public static string Root => AppPaths.DataRoot;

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
                    Description = "恢复中心的备份，请在恢复中心按批次删除。",
                    Paths = new[] { Path.Combine(rogue, "backups") },
                },
                new DataFolder
                {
                    Key = "shell-icons", Title = "外壳图标备份",
                    Description = "已移除图标的备份。",
                    Paths = new[] { P("ShellIcons") }, CanClear = true,
                    ClearWarning = "清除后无法恢复已移除的图标。",
                },
                new DataFolder
                {
                    Key = "leftover-backups", Title = "卸载残留备份",
                    Description = "卸载残留的备份。",
                    Paths = new[] { P("Backups") }, CanClear = true,
                    ClearWarning = "清除后无法找回已删除的残留。",
                },
                new DataFolder
                {
                    Key = "logs", Title = "报告和日志",
                    Description = "扫描报告和日志。",
                    Paths = new[] { Path.Combine(rogue, "reports"), Path.Combine(rogue, "logs"), P("update.log"), P("office.log") }, CanClear = true,
                },
                new DataFolder
                {
                    Key = "rules", Title = "下载的规则",
                    Description = "已更新的清理规则和识别规则。",
                    Paths = new[] { P("Rules"), P("RogueRules") }, CanClear = true,
                    ClearWarning = "清除后使用内置规则，重启后生效。",
                },
                new DataFolder
                {
                    Key = "certblock", Title = "软件拦截名单",
                    Description = "已更新的证书名单（取消拦截时需要，不可清除）。",
                    Paths = new[] { P("CertBlock") },
                },
                new DataFolder
                {
                    Key = "tools", Title = "下载的工具",
                    Description = "常用工具页下载的工具及其设置。",
                    Paths = new[] { Tools.ToolCatalog.Root }, CanClear = true,
                    ClearWarning = "请先关闭正在运行的工具。",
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
