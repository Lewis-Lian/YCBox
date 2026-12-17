using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace YCBox.Core.Optimize
{
    /// <summary>
    /// 检查 YCBox 是不是用正在登录 Windows 的账号运行的。标准用户打开 YCBox、提权时输入另一个管理员账号的密码，
    /// YCBox 就是以那个管理员的身份运行的：这时“当前用户”的设置会改到那个管理员账号上。
    /// </summary>
    public static class SessionUser
    {
        /// <summary>两个账号不一样时返回提示文字，一样（或查不到）返回 null。</summary>
        public static string MismatchWarning()
        {
            try
            {
                return MismatchWarning(ProcessAccount(), SessionAccount());
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static string MismatchWarning(string process, string session)
        {
            if (string.IsNullOrEmpty(process) || string.IsNullOrEmpty(session) || string.Equals(process, session, StringComparison.OrdinalIgnoreCase))
                return null;
            var p = ShortName(process);
            var s = ShortName(session);
            return "YCBox 现在是以“" + p + "”的身份运行的（提权时输入了这个账号的密码），但登录 Windows 的是“" + s + "”。" +
                   "改“当前用户”的设置（多数隐私、任务栏、资源管理器项）只会改到“" + p + "”上，“" + s + "”看不到变化；" +
                   "系统与更新、Edge 这类整台电脑的设置不受影响。";
        }

        public static bool IsSessionUser() => MismatchWarning() == null;

        internal static string ShortName(string account) => account.Substring(account.LastIndexOf('\\') + 1);

        private static string ProcessAccount()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return id.Name;
        }

        private static string SessionAccount()
        {
            var session = Process.GetCurrentProcess().SessionId;
            var user = Query(session, WTSUserName);
            if (string.IsNullOrEmpty(user))
                return null;
            var domain = Query(session, WTSDomainName);
            return string.IsNullOrEmpty(domain) ? user : domain + "\\" + user;
        }

        private const int WTSUserName = 5;
        private const int WTSDomainName = 7;

        private static string Query(int session, int infoClass)
        {
            if (!WTSQuerySessionInformationW(IntPtr.Zero, session, infoClass, out var buffer, out _))
                return null;
            try
            {
                return Marshal.PtrToStringUni(buffer);
            }
            finally
            {
                WTSFreeMemory(buffer);
            }
        }

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr memory);
    }
}
