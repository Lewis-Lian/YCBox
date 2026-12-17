using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace YCBox.Core.Optimize
{
    /// <summary>改完设置后让系统知道：广播“设置变了”，或者重启资源管理器。</summary>
    public static class ShellRefresh
    {
        /// <summary>广播 WM_SETTINGCHANGE：不少设置（策略、任务栏）收到后会自己刷新。</summary>
        public static void NotifySettingsChanged()
        {
            foreach (var area in new[] { "Policy", "TraySettings", "WindowMetrics", null })
            {
                try
                {
                    SendMessageTimeout(new IntPtr(0xffff), 0x001A, UIntPtr.Zero, area, 0x0002, 1000, out _);
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>
        /// 重启资源管理器（任务栏和桌面会闪一下，已经打开的文件夹窗口会关掉）。
        /// 结束进程后系统会自动把它拉起来；几秒内没起来才自己以普通权限启动一个。
        /// </summary>
        public static async Task RestartExplorerAsync()
        {
            var session = Process.GetCurrentProcess().SessionId;
            // 结束进程、等它退出放到后台线程，界面不会卡住
            await Task.Run(() =>
            {
                foreach (var p in Process.GetProcessesByName("explorer"))
                {
                    try
                    {
                        if (SafeSession(p) != session)
                            continue;
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch (Exception)
                    {
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
            });
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(500);
                if (ExplorerRunning(session))
                    return;
            }
            await Task.Run(StartExplorer);
        }

        private static bool ExplorerRunning(int session)
        {
            var all = Process.GetProcessesByName("explorer");
            try
            {
                return all.Any(p => SafeSession(p) == session);
            }
            finally
            {
                foreach (var p in all)
                    p.Dispose();
            }
        }

        /// <summary>
        /// 以普通权限启动资源管理器。YCBox 是管理员身份运行的，直接启动的话桌面和任务栏也会带管理员权限，
        /// 之后从桌面打开的程序全都是管理员权限。所以借任务计划程序，用登录用户自己的交互令牌、受限权限
        /// （/IT /RL LIMITED）启动一次，再把临时任务删掉。Win7 也支持。
        /// </summary>
        private static void StartExplorer()
        {
            if (!SessionUser.IsSessionUser())
                throw new InvalidOperationException("YCBox 不是用登录 Windows 的账号运行的，不能替这个账号启动资源管理器。");
            var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (!IsElevatedWithSplitToken())
            {
                // 没开 UAC 或本来就没提权：直接启动就是普通权限
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                return;
            }
            string user;
            using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
                user = id.Name;
            const string task = "YCBox_StartExplorer";
            try
            {
                Schtasks("/Create /F /TN " + task + " /TR \"" + exe + "\" /SC ONCE /ST 00:00 /IT /RL LIMITED /RU \"" + user + "\"");
                Schtasks("/Run /TN " + task);
                System.Threading.Thread.Sleep(1500);
            }
            finally
            {
                try
                {
                    Schtasks("/Delete /F /TN " + task);
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>命令行工具输出用的代码页（中文系统是 GBK）。</summary>
        private static System.Text.Encoding Oem
        {
            get
            {
                try
                {
                    return System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                }
                catch (Exception)
                {
                    return System.Text.Encoding.Default;
                }
            }
        }

        private static void Schtasks(string arguments)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Oem,
                StandardErrorEncoding = Oem,
            };
            using (var p = Process.Start(psi))
            {
                var error = p.StandardError.ReadToEnd();
                p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(15000))
                    throw new TimeoutException("任务计划程序没有响应。");
                if (p.ExitCode != 0)
                    throw new InvalidOperationException("任务计划程序出错：" + error.Trim());
            }
        }

        private const uint TokenQuery = 0x0008;
        private const int TokenElevationTypeClass = 18;
        private const int TokenElevationTypeFull = 2;

        private static bool IsElevatedWithSplitToken()
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out var token))
                return false;
            try
            {
                return GetTokenInformation(token, TokenElevationTypeClass, out int type, sizeof(int), out _) && type == TokenElevationTypeFull;
            }
            finally
            {
                CloseHandle(token);
            }
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

        private static int SafeSession(Process p)
        {
            try
            {
                return p.SessionId;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
    }
}
