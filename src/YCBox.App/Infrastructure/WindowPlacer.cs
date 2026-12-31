using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace YCBox.App.Infrastructure
{
    /// <summary>
    /// 把窗口放到指定位置。每块屏幕的缩放比例可以不同，WPF 的 Left/Top 又是按窗口当前所在屏幕换算的，
    /// 所以位置统一用实际像素：先把窗口挪到目标屏幕（窗口随之换成那块屏幕的缩放），再设大小，最后定位。
    /// </summary>
    internal static class WindowPlacer
    {
        /// <summary>窗口当前所在屏幕的缩放（1、1.25、1.5……）。</summary>
        public static double Scale(Window window) => VisualTreeHelper.GetDpi(window).DpiScaleX;

        /// <summary>系统缩放（登录时主屏幕的缩放）：旧版没有按屏幕区分，位置都按它算。</summary>
        public static double SystemScale
        {
            get
            {
                var dc = NativeMethods.GetDC(IntPtr.Zero);
                if (dc == IntPtr.Zero)
                    return 1;
                try
                {
                    return NativeMethods.GetDeviceCaps(dc, NativeMethods.LOGPIXELSX) / 96.0;
                }
                finally
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, dc);
                }
            }
        }

        /// <summary>
        /// 放回记住的位置。left、top 是保存时的 Left、Top，scale 是保存时的缩放；width、height 不随屏幕变。
        /// 标题栏在屏幕里露出的不够拖动，或者比所有屏幕合起来还大（屏幕变了）时返回 false，窗口不动。
        /// </summary>
        public static bool Restore(Window window, double left, double top, double width, double height, double scale)
        {
            var title = new NativeMethods.RECT
            {
                Left = Pixels(left, scale),
                Top = Pixels(top, scale),
                Right = Pixels(left + width, scale),
                Bottom = Pixels(top + 32, scale),
            };
            var monitor = NativeMethods.MonitorFromRect(ref title, NativeMethods.MONITOR_DEFAULTTONULL);
            if (monitor == IntPtr.Zero || !TryGetWorkArea(monitor, out var area))
                return false;
            var visible = Math.Min(title.Right, area.Right) - Math.Max(title.Left, area.Left);
            var slack = Pixels(16, scale);
            if (visible < Pixels(120, scale)
                || Pixels(width, scale) > NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN) + slack
                || Pixels(height, scale) > NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN) + slack)
                return false;

            Move(window, title.Left, title.Top);
            window.Width = width;
            window.Height = height;
            Move(window, title.Left, title.Top); // 换缩放时系统可能挪动过窗口
            return true;
        }

        /// <summary>主屏幕居中；放不下就缩小（不小于窗口的最小尺寸）。</summary>
        public static void Center(Window window)
        {
            var monitor = NativeMethods.MonitorFromPoint(new NativeMethods.POINT(), NativeMethods.MONITOR_DEFAULTTOPRIMARY);
            if (!TryGetWorkArea(monitor, out var area))
                return;
            Move(window, area.Left, area.Top);
            var scale = Scale(window);
            double areaWidth = area.Right - area.Left, areaHeight = area.Bottom - area.Top;
            window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, areaWidth / scale));
            window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, areaHeight / scale));
            Move(window,
                area.Left + (int)Math.Max(0, (areaWidth - window.Width * scale) / 2),
                area.Top + (int)Math.Max(0, (areaHeight - window.Height * scale) / 2));
        }

        private static int Pixels(double value, double scale) => (int)Math.Round(value * scale);

        private static void Move(Window window, int x, int y) =>
            NativeMethods.SetWindowPos(new WindowInteropHelper(window).Handle, IntPtr.Zero, x, y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

        private static bool TryGetWorkArea(IntPtr monitor, out NativeMethods.RECT area)
        {
            var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO)) };
            var ok = NativeMethods.GetMonitorInfo(monitor, ref info);
            area = info.rcWork;
            return ok;
        }

        private static class NativeMethods
        {
            public const int MONITOR_DEFAULTTONULL = 0;
            public const int MONITOR_DEFAULTTOPRIMARY = 1;
            public const int SM_CXVIRTUALSCREEN = 78;
            public const int SM_CYVIRTUALSCREEN = 79;
            public const uint SWP_NOSIZE = 0x1;
            public const uint SWP_NOZORDER = 0x4;
            public const uint SWP_NOACTIVATE = 0x10;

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
            public struct MONITORINFO
            {
                public int cbSize;
                public RECT rcMonitor;
                public RECT rcWork;
                public int dwFlags;
            }

            [DllImport("user32.dll")]
            public static extern IntPtr MonitorFromRect(ref RECT rect, int flags);

            [DllImport("user32.dll")]
            public static extern IntPtr MonitorFromPoint(POINT point, int flags);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

            public const int LOGPIXELSX = 88;

            [DllImport("user32.dll")]
            public static extern IntPtr GetDC(IntPtr hwnd);

            [DllImport("user32.dll")]
            public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

            [DllImport("gdi32.dll")]
            public static extern int GetDeviceCaps(IntPtr dc, int index);

            [DllImport("user32.dll")]
            public static extern int GetSystemMetrics(int index);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        }
    }
}
