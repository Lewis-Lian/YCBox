using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using YCBox.Core.Space;

namespace YCBox.Core.Uninstall
{
    public sealed class LeftoverCleanResult
    {
        public int Removed { get; internal set; }
        public int Failed { get; internal set; }

        /// <summary>移到回收站的文件夹合计大小（清空回收站后才真正腾出）。</summary>
        public long RecycledBytes { get; internal set; }

        /// <summary>删除注册表前导出的备份（.reg，双击可以恢复）；没有删注册表时为 null。</summary>
        public string RegistryBackup { get; internal set; }

        public List<string> Errors { get; } = new List<string>();
    }

    /// <summary>
    /// 删除选中的残留：文件夹和快捷方式移到回收站（能找回）；注册表键先用 reg export 备份成 .reg 文件再删（双击备份就能恢复）。
    /// 每一条删除前都重新检查范围规则，不在规则内的一律不删。
    /// </summary>
    public static class LeftoverCleaner
    {
        /// <summary>注册表备份放在 %LocalAppData%\YCBox\Backups。</summary>
        public static string BackupFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "Backups");

        public static async Task<LeftoverCleanResult> DeleteAsync(IEnumerable<Leftover> items, string appName)
        {
            var result = new LeftoverCleanResult();
            var list = items.ToList();

            // 注册表：先整体备份，备份失败的那一条不删
            var keys = list.Where(i => i.Kind == LeftoverKind.RegistryKey).ToList();
            if (keys.Count > 0)
            {
                var backedUp = await Task.Run(() => Backup(keys, appName, result));
                foreach (var key in keys)
                {
                    if (!backedUp.Contains(key))
                    {
                        Fail(result, key, "没能备份，为了安全没有删除");
                        continue;
                    }
                    var error = await Task.Run(() => DeleteKey(key));
                    if (error == null)
                        result.Removed++;
                    else
                        Fail(result, key, error);
                }
            }

            foreach (var item in list.Where(i => i.Kind != LeftoverKind.RegistryKey))
            {
                var exists = item.Kind == LeftoverKind.Folder ? Directory.Exists(item.Path) : File.Exists(item.Path);
                if (!exists)
                {
                    // 已经随外层文件夹一起删掉了
                    result.Removed++;
                    continue;
                }
                var block = BlockReason(item);
                if (block != null)
                {
                    Fail(result, item, block);
                    continue;
                }
                try
                {
                    var r = await SpaceDeleter.RecycleAsync(item.Path);
                    if (r.Completed)
                    {
                        result.Removed++;
                        result.RecycledBytes += item.SizeBytes;
                    }
                    else
                        Fail(result, item, r.Aborted ? "已取消" : "有文件正在使用，关掉相关程序后再试");
                }
                catch (Exception ex)
                {
                    Fail(result, item, ex.Message);
                }
            }
            return result;
        }

        private static void Fail(LeftoverCleanResult result, Leftover item, string why)
        {
            result.Failed++;
            result.Errors.Add(item.Path + "：" + why);
        }

        /// <summary>删除前的最后一道检查。</summary>
        internal static string BlockReason(Leftover item)
        {
            switch (item.Kind)
            {
                case LeftoverKind.Folder:
                    return LeftoverRules.IsDeletableFolder(item.Path, item.IsInstallLocation) ? null : "这个位置是系统或公共文件夹，不删除";
                case LeftoverKind.Shortcut:
                    return string.Equals(Path.GetExtension(item.Path), ".lnk", StringComparison.OrdinalIgnoreCase) ? null : "不是快捷方式";
                default:
                    return IsDeletableKey(item) ? null : "这个注册表位置是系统或公共的，不删除";
            }
        }

        /// <summary>只允许删 Software\某某\… 这一级以下的键，或软件自己的卸载登记。</summary>
        internal static bool IsDeletableKey(Leftover item)
        {
            var sub = item.SubKey ?? "";
            if (item.IsUninstallEntry)
                return sub.StartsWith(InstalledApp.UninstallPath + "\\", StringComparison.OrdinalIgnoreCase)
                       && sub.Length > InstalledApp.UninstallPath.Length + 1;
            var parts = sub.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !string.Equals(parts[0], "Software", StringComparison.OrdinalIgnoreCase))
                return false;
            var first = parts[1];
            if (string.Equals(first, "Wow6432Node", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 3)
                    return false;
                first = parts[2];
            }
            if (LeftoverRules.NoDescend.Contains(first))
                return false;
            // 公共的厂商键本身（例如 Software\Tencent）不删，里面的可以
            var depth = parts.Length - (string.Equals(parts[1], "Wow6432Node", StringComparison.OrdinalIgnoreCase) ? 2 : 1);
            return !(depth == 1 && LeftoverRules.NameBlacklist.Contains(first));
        }

        private static string DeleteKey(Leftover item)
        {
            if (!IsDeletableKey(item))
                return "这个注册表位置是系统或公共的，不删除";
            try
            {
                using (var root = RegistryKey.OpenBaseKey(item.Hive, item.View))
                {
                    using (var existing = root.OpenSubKey(item.SubKey))
                    {
                        if (existing == null)
                            return null;
                    }
                    root.DeleteSubKeyTree(item.SubKey, false);
                }
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "没有权限删除";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        /// <summary>把要删的注册表键导出到一个 .reg 文件；返回备份成功的那些。</summary>
        internal static HashSet<Leftover> Backup(List<Leftover> keys, string appName, LeftoverCleanResult result)
        {
            var ok = new HashSet<Leftover>();
            Directory.CreateDirectory(BackupFolder);
            var safeName = new string((appName ?? "软件").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
            if (safeName.Length > 40)
                safeName = safeName.Substring(0, 40);
            var target = Path.Combine(BackupFolder, "注册表备份 " + DateTime.Now.ToString("yyyyMMdd-HHmmss") + " " + safeName + ".reg");

            var body = new StringBuilder();
            body.Append("Windows Registry Editor Version 5.00\r\n");
            foreach (var key in keys)
            {
                var temp = Path.Combine(Path.GetTempPath(), "ycbox-" + Guid.NewGuid().ToString("N") + ".reg");
                try
                {
                    if (!Export(key, temp))
                    {
                        // 键已经不在了也算“备份过”：没有东西要删
                        if (!KeyExists(key))
                            ok.Add(key);
                        continue;
                    }
                    var text = File.ReadAllText(temp, Encoding.Unicode);
                    var start = text.IndexOf("\r\n", StringComparison.Ordinal);
                    body.Append(start >= 0 ? text.Substring(start) : text);
                    ok.Add(key);
                }
                catch (Exception)
                {
                }
                finally
                {
                    try
                    {
                        File.Delete(temp);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            if (ok.Count > 0)
            {
                File.WriteAllText(target, body.ToString(), Encoding.Unicode);
                result.RegistryBackup = target;
            }
            return ok;
        }

        private static bool KeyExists(Leftover key)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(key.Hive, key.View))
                using (var k = root.OpenSubKey(key.SubKey))
                    return k != null;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static bool Export(Leftover key, string file)
        {
            var root = key.Hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
            var view = key.View == RegistryView.Registry32 ? " /reg:32" : Environment.Is64BitOperatingSystem ? " /reg:64" : "";
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"),
                "export \"" + root + "\\" + key.SubKey + "\" \"" + file + "\" /y" + view)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            using (var p = Process.Start(info))
            {
                p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                if (!p.WaitForExit(30000))
                {
                    try
                    {
                        p.Kill();
                    }
                    catch (Exception)
                    {
                    }
                    return false;
                }
                return p.ExitCode == 0 && File.Exists(file);
            }
        }
    }
}
