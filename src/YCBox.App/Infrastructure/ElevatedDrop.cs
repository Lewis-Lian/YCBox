using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace YCBox.App.Infrastructure
{
    /// <summary>
    /// 以管理员身份运行时，Windows 不让普通权限的资源管理器把文件拖进来（UIPI），WPF 的拖放收不到任何东西。
    /// 这里改用老式的 WM_DROPFILES：撤掉 WPF 的拖放目标，声明窗口接受文件，并放行这几条消息。
    /// 没以管理员身份运行时什么都不做，照常用 WPF 的拖放。
    /// </summary>
    internal static class ElevatedDrop
    {
        private const int WM_DROPFILES = 0x0233;
        private const int WM_COPYDATA = 0x004A;
        private const int WM_COPYGLOBALDATA = 0x0049;
        private const uint MSGFLT_ALLOW = 1;

        public static void Attach(Window window, Action<string[]> drop)
        {
            if (!IsElevated())
                return;
            window.SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                var source = HwndSource.FromHwnd(hwnd);
                if (source == null)
                    return;
                try
                {
                    NativeMethods.ChangeWindowMessageFilterEx(hwnd, WM_DROPFILES, MSGFLT_ALLOW, IntPtr.Zero);
                    NativeMethods.ChangeWindowMessageFilterEx(hwnd, WM_COPYDATA, MSGFLT_ALLOW, IntPtr.Zero);
                    NativeMethods.ChangeWindowMessageFilterEx(hwnd, WM_COPYGLOBALDATA, MSGFLT_ALLOW, IntPtr.Zero);
                }
                catch (EntryPointNotFoundException)
                {
                    return; // Vista 以前没有，YCBox 最低 Win7，不会走到
                }
                source.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
                {
                    if (msg != WM_DROPFILES)
                        return IntPtr.Zero;
                    var files = Files(wParam);
                    handled = true;
                    if (files.Length > 0)
                    {
                        window.Activate();
                        drop(files);
                    }
                    return IntPtr.Zero;
                });
                // WPF 自己注册的 OLE 拖放目标会让资源管理器走 OLE（被拦截），撤掉后才会改发 WM_DROPFILES
                window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
                {
                    NativeMethods.RevokeDragDrop(hwnd);
                    NativeMethods.DragAcceptFiles(hwnd, true);
                }));
            };
        }

        private static string[] Files(IntPtr drop)
        {
            try
            {
                var count = NativeMethods.DragQueryFile(drop, 0xFFFFFFFF, null, 0);
                var files = new string[count];
                for (uint i = 0; i < count; i++)
                {
                    var length = NativeMethods.DragQueryFile(drop, i, null, 0);
                    var sb = new StringBuilder((int)length + 1);
                    NativeMethods.DragQueryFile(drop, i, sb, (uint)sb.Capacity);
                    files[i] = sb.ToString();
                }
                return files;
            }
            finally
            {
                NativeMethods.DragFinish(drop);
            }
        }

        private static bool IsElevated()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static class NativeMethods
        {
            [DllImport("user32.dll", SetLastError = true)]
            public static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, int message, uint action, IntPtr changeFilterStruct);

            [DllImport("shell32.dll")]
            public static extern void DragAcceptFiles(IntPtr hwnd, bool accept);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
            public static extern uint DragQueryFile(IntPtr drop, uint index, StringBuilder file, uint size);

            [DllImport("shell32.dll")]
            public static extern void DragFinish(IntPtr drop);

            [DllImport("ole32.dll")]
            public static extern int RevokeDragDrop(IntPtr hwnd);
        }
    }
}
