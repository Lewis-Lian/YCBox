using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace YCBox.Core.Startup
{
    /// <summary>读取 .lnk 快捷方式的目标和参数（系统自带的 ShellLink 组件）。</summary>
    internal static class ShellLink
    {
        public static bool TryRead(string lnkPath, out string target, out string arguments)
        {
            target = null;
            arguments = null;
            object link = null;
            try
            {
                link = new CShellLink();
                ((IPersistFile)link).Load(lnkPath, 0); // STGM_READ
                var shell = (IShellLinkW)link;
                var sb = new StringBuilder(1024);
                shell.GetPath(sb, sb.Capacity, IntPtr.Zero, SLGP_RAWPATH);
                target = Environment.ExpandEnvironmentVariables(sb.ToString());
                sb.Clear();
                shell.GetArguments(sb, sb.Capacity);
                arguments = sb.ToString();
                return !string.IsNullOrEmpty(target);
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (link != null)
                    Marshal.FinalReleaseComObject(link);
            }
        }

        /// <summary>创建快捷方式（测试用）。</summary>
        internal static void Create(string lnkPath, string target, string arguments)
        {
            var link = new CShellLink();
            try
            {
                var shell = (IShellLinkW)link;
                shell.SetPath(target);
                shell.SetArguments(arguments ?? "");
                ((IPersistFile)link).Save(lnkPath, true);
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }

        private const uint SLGP_RAWPATH = 0x4;

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class CShellLink
        {
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr findData, uint flags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int showCmd);
            void SetShowCmd(int showCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int cch, out int iconIndex);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int iconIndex);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relPath, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
