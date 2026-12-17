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
        /// 结束进程后系统会自动把它拉起来；几秒内没起来才自己启动一个。
        /// </summary>
        public static async Task RestartExplorerAsync()
        {
            var session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcessesByName("explorer").Where(p => SafeSession(p) == session))
            {
                try
                {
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
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(500);
                if (Process.GetProcessesByName("explorer").Any(p => SafeSession(p) == session))
                    return;
            }
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            {
                UseShellExecute = true,
            });
        }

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
