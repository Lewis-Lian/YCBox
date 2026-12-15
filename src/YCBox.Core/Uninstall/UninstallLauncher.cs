using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using YCBox.Core.Startup;

namespace YCBox.Core.Uninstall
{
    public sealed class UninstallException : Exception
    {
        public UninstallException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// 运行软件自带的卸载程序。只用软件自己登记的卸载命令，不做“静默卸载”：
    /// 卸载程序的每一步（保留设置、选组件、重启提示）都由用户自己在它的窗口里确认。
    /// </summary>
    public static class UninstallLauncher
    {
        public static Process Start(InstalledApp app)
        {
            var info = BuildStartInfo(app);
            try
            {
                return Process.Start(info);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                throw new UninstallException("卸载程序没有启动（在系统提示里选了“否”）。");
            }
            catch (Win32Exception ex)
            {
                throw new UninstallException("卸载程序启动不了：" + ex.Message + "。");
            }
        }

        internal static ProcessStartInfo BuildStartInfo(InstalledApp app)
        {
            if (app.IsMsi)
            {
                var code = AppScanner.ProductCode(app);
                if (code == null)
                    throw new UninstallException("找不到这个软件的安装包代码，没法用 Windows Installer 卸载。");
                // 登记的命令常是 MsiExec.exe /I{...}（打开“修复/更改”界面），卸载要用 /X
                return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/x" + code) { UseShellExecute = true };
            }

            if (string.IsNullOrWhiteSpace(app.UninstallString))
                throw new UninstallException("这个软件没有登记卸载程序。");
            var text = Environment.ExpandEnvironmentVariables(app.UninstallString.Trim());
            CommandLine.Split(text, out var file, out var args);
            if (string.IsNullOrEmpty(file))
                throw new UninstallException("看不懂这个软件登记的卸载命令：" + app.UninstallString);
            // 不用 ResolveFile：rundll32 形式的卸载命令要原样运行 rundll32；没写完整路径的（如 MsiExec.exe）交给系统按 PATH 找
            if (Path.IsPathRooted(file) && !InstalledApp.SafeExists(file))
                throw new UninstallException("卸载程序已经不在了：" + file + "\n软件文件可能被手动删过。可以直接清理它留下的残留。");
            return new ProcessStartInfo(file, (args ?? "").Trim())
            {
                UseShellExecute = true,
                WorkingDirectory = Path.IsPathRooted(file) ? Path.GetDirectoryName(file) : "",
            };
        }
    }
}
