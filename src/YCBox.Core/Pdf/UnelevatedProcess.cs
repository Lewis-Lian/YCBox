using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace YCBox.Core.Pdf
{
    /// <summary>
    /// 从管理员身份的 YCBox 以普通权限启动一个程序：借资源管理器（桌面）的令牌，和用户双击打开程序是同一个身份。
    /// Office 以管理员身份运行时问题很多（首次运行的初始化窗口看不见、和普通 Office 抢同一个进程），所以转换交给普通权限的进程去做。
    /// </summary>
    internal sealed class UnelevatedProcess : IDisposable
    {
        private IntPtr _process;

        private UnelevatedProcess(IntPtr process)
        {
            _process = process;
        }

        /// <summary>当前进程是不是以管理员身份运行（开着 UAC 时提升过）。</summary>
        public static bool CurrentIsElevated()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>
        /// 以桌面用户的普通权限启动。拿不到桌面令牌（没有资源管理器）、或者桌面用户和当前用户不是同一个人（用别的管理员账户提升的）时返回 null，调用方应改为在本进程里做。
        /// </summary>
        public static UnelevatedProcess Start(string exe, string arguments)
        {
            var shell = NativeMethods.GetShellWindow();
            if (shell == IntPtr.Zero)
                return Fail("没有桌面窗口");
            NativeMethods.GetWindowThreadProcessId(shell, out var shellPid);
            if (shellPid == 0)
                return Fail("读不到桌面进程");

            IntPtr shellProcess = IntPtr.Zero, shellToken = IntPtr.Zero, primary = IntPtr.Zero;
            try
            {
                shellProcess = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, shellPid);
                if (shellProcess == IntPtr.Zero)
                    return Fail("OpenProcess");
                if (!NativeMethods.OpenProcessToken(shellProcess, NativeMethods.TOKEN_DUPLICATE | NativeMethods.TOKEN_QUERY, out shellToken))
                    return Fail("OpenProcessToken");
                if (!NativeMethods.DuplicateTokenEx(shellToken, NativeMethods.TOKEN_ALL_FOR_PROCESS, IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */, out primary))
                    return Fail("DuplicateTokenEx");

                // 必须是同一个用户：临时文件夹、Office 设置都在这个用户名下
                using (var shellUser = new WindowsIdentity(primary))
                using (var me = WindowsIdentity.GetCurrent())
                {
                    if (shellUser.User == null || !shellUser.User.Equals(me.User))
                        return Fail("桌面用户和当前用户不同");
                }

                var startup = new NativeMethods.STARTUPINFO { cb = Marshal.SizeOf(typeof(NativeMethods.STARTUPINFO)) };
                var commandLine = "\"" + exe + "\" " + arguments;
                if (!NativeMethods.CreateProcessWithTokenW(primary, 0, exe, commandLine, NativeMethods.CREATE_NO_WINDOW | NativeMethods.CREATE_UNICODE_ENVIRONMENT,
                        IntPtr.Zero, System.IO.Path.GetDirectoryName(exe), ref startup, out var info))
                    return Fail("CreateProcessWithTokenW");
                NativeMethods.CloseHandle(info.hThread);
                return new UnelevatedProcess(info.hProcess);
            }
            catch (Exception ex) when (ex is Win32Exception || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                OfficeTrace.Error("普通权限启动", ex);
                return null;
            }
            finally
            {
                if (primary != IntPtr.Zero) NativeMethods.CloseHandle(primary);
                if (shellToken != IntPtr.Zero) NativeMethods.CloseHandle(shellToken);
                if (shellProcess != IntPtr.Zero) NativeMethods.CloseHandle(shellProcess);
            }
        }

        private static UnelevatedProcess Fail(string step)
        {
            OfficeTrace.Add("普通权限启动：" + step + " 失败，错误 " + Marshal.GetLastWin32Error());
            return null;
        }

        /// <summary>等最多 milliseconds 毫秒，结束了返回 true。</summary>
        public bool WaitForExit(int milliseconds) => NativeMethods.WaitForSingleObject(_process, (uint)milliseconds) == 0;

        public int ExitCode => NativeMethods.GetExitCodeProcess(_process, out var code) ? (int)code : -1;

        public void Kill() => NativeMethods.TerminateProcess(_process, 1);

        public void Dispose()
        {
            if (_process != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(_process);
                _process = IntPtr.Zero;
            }
        }

        private static class NativeMethods
        {
            public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
            public const uint TOKEN_DUPLICATE = 0x0002;
            public const uint TOKEN_QUERY = 0x0008;
            // TOKEN_QUERY | TOKEN_DUPLICATE | TOKEN_ASSIGN_PRIMARY | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID
            public const uint TOKEN_ALL_FOR_PROCESS = 0x0008 | 0x0002 | 0x0001 | 0x0080 | 0x0100;
            public const uint CREATE_NO_WINDOW = 0x08000000;
            public const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct STARTUPINFO
            {
                public int cb;
                public string lpReserved;
                public string lpDesktop;
                public string lpTitle;
                public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
                public short wShowWindow, cbReserved2;
                public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct PROCESS_INFORMATION
            {
                public IntPtr hProcess;
                public IntPtr hThread;
                public int dwProcessId;
                public int dwThreadId;
            }

            [DllImport("user32.dll")]
            public static extern IntPtr GetShellWindow();

            [DllImport("user32.dll")]
            public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out IntPtr newToken);

            [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            public static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string applicationName, string commandLine, uint creationFlags,
                IntPtr environment, string currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool TerminateProcess(IntPtr process, uint exitCode);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool CloseHandle(IntPtr handle);
        }
    }
}
