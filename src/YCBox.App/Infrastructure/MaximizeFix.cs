using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace YCBox.App.Infrastructure
{
    /// <summary>
    /// 自绘标题栏（WindowChrome）的窗口最大化时会超出屏幕一圈：把最大化尺寸改成工作区。
    /// 主窗口和“我的应用”里的各个小工具窗口共用。
    /// </summary>
    internal static class MaximizeFix
    {
        private const int WM_GETMINMAXINFO = 0x0024;

        /// <summary>窗口句柄建好后（SourceInitialized 里）调用。fullscreen 返回 true 时最大化铺满整个显示器（空间分析全屏）。</summary>
        public static void Attach(Window window, Func<bool> fullscreen = null)
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source?.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                // 不标记 handled：WPF 自己还要在这条消息里填最小 / 最大拖动尺寸（MinWidth 等）
                if (msg == WM_GETMINMAXINFO)
                    FitMaximized(hwnd, lParam, fullscreen != null && fullscreen());
                return IntPtr.Zero;
            });
        }

        /// <summary>
        /// 去掉系统标题栏后，最大化的窗口默认会往屏幕外多出一圈边框的宽度，内容被切掉。
        /// 这里把最大化尺寸改成所在显示器的工作区（不盖任务栏）；空间分析全屏时用整个显示器。
        /// </summary>
        private static void FitMaximized(IntPtr hwnd, IntPtr lParam, bool fullscreen)
        {
            var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO)) };
            if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
                return;

            var area = fullscreen ? info.rcMonitor : info.rcWork;
            if (!fullscreen && area.Equals(info.rcMonitor))
                area = LeaveRoomForAutoHideTaskbar(area);

            var mmi = (NativeMethods.MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(NativeMethods.MINMAXINFO));
            mmi.ptMaxPosition.X = area.Left - info.rcMonitor.Left;
            mmi.ptMaxPosition.Y = area.Top - info.rcMonitor.Top;
            mmi.ptMaxSize.X = area.Right - area.Left;
            mmi.ptMaxSize.Y = area.Bottom - area.Top;
            Marshal.StructureToPtr(mmi, lParam, true);
        }

        /// <summary>任务栏设成自动隐藏时工作区就是整个屏幕；窗口要是正好盖满，鼠标移到边上任务栏也出不来，所以在任务栏那边让出 1 像素。</summary>
        private static NativeMethods.RECT LeaveRoomForAutoHideTaskbar(NativeMethods.RECT area)
        {
            var data = new NativeMethods.APPBARDATA { cbSize = Marshal.SizeOf(typeof(NativeMethods.APPBARDATA)) };
            if ((NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref data).ToInt64() & NativeMethods.ABS_AUTOHIDE) == 0)
                return area;
            if (NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETTASKBARPOS, ref data) == IntPtr.Zero)
                data.uEdge = NativeMethods.ABE_BOTTOM;
            switch (data.uEdge)
            {
                case NativeMethods.ABE_LEFT: area.Left += 1; break;
                case NativeMethods.ABE_TOP: area.Top += 1; break;
                case NativeMethods.ABE_RIGHT: area.Right -= 1; break;
                default: area.Bottom -= 1; break;
            }
            return area;
        }

        private static class NativeMethods
        {
            public const int MONITOR_DEFAULTTONEAREST = 2;
            public const int ABM_GETSTATE = 0x4;
            public const int ABM_GETTASKBARPOS = 0x5;
            public const int ABS_AUTOHIDE = 0x1;
            public const int ABE_LEFT = 0;
            public const int ABE_TOP = 1;
            public const int ABE_RIGHT = 2;
            public const int ABE_BOTTOM = 3;

            [StructLayout(LayoutKind.Sequential)]
            public struct POINT
            {
                public int X;
                public int Y;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct RECT
            {
                public int Left;
                public int Top;
                public int Right;
                public int Bottom;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct MINMAXINFO
            {
                public POINT ptReserved;
                public POINT ptMaxSize;
                public POINT ptMaxPosition;
                public POINT ptMinTrackSize;
                public POINT ptMaxTrackSize;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct MONITORINFO
            {
                public int cbSize;
                public RECT rcMonitor;
                public RECT rcWork;
                public int dwFlags;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct APPBARDATA
            {
                public int cbSize;
                public IntPtr hWnd;
                public uint uCallbackMessage;
                public int uEdge;
                public RECT rc;
                public IntPtr lParam;
            }

            [DllImport("user32.dll")]
            public static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

            [DllImport("shell32.dll")]
            public static extern IntPtr SHAppBarMessage(int message, ref APPBARDATA data);
        }
    }
}
