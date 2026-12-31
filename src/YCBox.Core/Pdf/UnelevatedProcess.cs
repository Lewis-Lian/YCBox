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

        /// <summary>
        /// 用去掉管理员权限的当前令牌启动（“安全级别：普通用户”，完整性降到“中”），和当前进程是同一个用户。
        /// 不靠资源管理器，关了 UAC、用别的管理员账户提升时也有效；但 Office 这种要和桌面用户共用进程的程序不能用它。失败时抛 Win32Exception。
        /// </summary>
        public static UnelevatedProcess StartRestricted(string exe, string arguments)
        {
            IntPtr level = IntPtr.Zero, token = IntPtr.Zero, sid = IntPtr.Zero;
            try
            {
                // SAFER_SCOPEID_USER = 2，SAFER_LEVELID_NORMALUSER = 0x20000，SAFER_LEVEL_OPEN = 1
                Check(NativeMethods.SaferCreateLevel(2, 0x20000, 1, out level, IntPtr.Zero));
                Check(NativeMethods.SaferComputeTokenFromLevel(level, IntPtr.Zero, out token, 0, IntPtr.Zero));

                // Safer 只去掉管理员组和特权，完整性级别要自己降（S-1-16-8192 = 中）
                Check(NativeMethods.ConvertStringSidToSid("S-1-16-8192", out sid));
                var label = new NativeMethods.TOKEN_MANDATORY_LABEL { Sid = sid, Attributes = 0x20 /* SE_GROUP_INTEGRITY */ };
                Check(NativeMethods.SetTokenInformation(token, 25 /* TokenIntegrityLevel */, ref label,
                    Marshal.SizeOf(typeof(NativeMethods.TOKEN_MANDATORY_LABEL)) + NativeMethods.GetLengthSid(sid)));

                var startup = new NativeMethods.STARTUPINFO { cb = Marshal.SizeOf(typeof(NativeMethods.STARTUPINFO)) };
                var commandLine = new System.Text.StringBuilder("\"" + exe + "\" " + arguments);
                Check(NativeMethods.CreateProcessAsUser(token, exe, commandLine, IntPtr.Zero, IntPtr.Zero, false, NativeMethods.CREATE_NO_WINDOW,
                    IntPtr.Zero, System.IO.Path.GetDirectoryName(exe), ref startup, out var info));
                NativeMethods.CloseHandle(info.hThread);
                return new UnelevatedProcess(info.hProcess);
            }
            finally
            {
                if (sid != IntPtr.Zero) NativeMethods.LocalFree(sid);
                if (token != IntPtr.Zero) NativeMethods.CloseHandle(token);
                if (level != IntPtr.Zero) NativeMethods.SaferCloseLevel(level);
            }
        }

        private static void Check(bool ok)
        {
            if (!ok)
                throw new Win32Exception(Marshal.GetLastWin32Error());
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

            [StructLayout(LayoutKind.Sequential)]
            public struct TOKEN_MANDATORY_LABEL
            {
                public IntPtr Sid;
                public uint Attributes;
            }

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool SaferCreateLevel(uint scope, uint levelId, uint flags, out IntPtr level, IntPtr reserved);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool SaferComputeTokenFromLevel(IntPtr level, IntPtr inToken, out IntPtr outToken, uint flags, IntPtr reserved);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool SaferCloseLevel(IntPtr level);

            [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            public static extern bool ConvertStringSidToSid(string text, out IntPtr sid);

            [DllImport("advapi32.dll")]
            public static extern int GetLengthSid(IntPtr sid);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool SetTokenInformation(IntPtr token, int infoClass, ref TOKEN_MANDATORY_LABEL info, int length);

            // 命令行要用可写的缓冲区，CreateProcess 会改它
            [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            public static extern bool CreateProcessAsUser(IntPtr token, string applicationName, System.Text.StringBuilder commandLine,
                IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint creationFlags, IntPtr environment,
                string currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);

            [DllImport("kernel32.dll")]
            public static extern IntPtr LocalFree(IntPtr memory);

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
