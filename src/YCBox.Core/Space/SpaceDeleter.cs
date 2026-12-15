using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace YCBox.Core.Space
{
    public sealed class SpaceDeleteResult
    {
        /// <summary>全部删掉了（路径已不存在）。</summary>
        public bool Completed { get; internal set; }
        /// <summary>没能删掉的文件和文件夹数量（通常是正在使用中）。</summary>
        public int Failed { get; internal set; }
        public string FirstError { get; internal set; }
        /// <summary>用户在系统对话框里取消了。</summary>
        public bool Aborted { get; internal set; }
    }

    /// <summary>
    /// 删除空间分析里选中的文件或文件夹。调用前必须先过 <see cref="SpaceProtection.BlockReason"/>。
    /// 移到回收站用系统的 SHFileOperation（和资源管理器一样，可以找回）；
    /// 直接删除自己逐个删，遇到占用的文件跳过继续，最后报告没删掉多少。
    /// </summary>
    public static class SpaceDeleter
    {
        public static Task<SpaceDeleteResult> DeleteAsync(string path, bool toRecycleBin)
        {
            var reason = SpaceProtection.BlockReason(path);
            if (reason != null)
                throw new InvalidOperationException(reason);

            if (!toRecycleBin)
                return Task.Run(() => DeletePermanently(path));
            return RecycleAsync(path);
        }

        /// <summary>
        /// 移到回收站，不做空间分析的保护检查。只给卸载残留清理用：它有自己的、更严格的范围检查
        /// （见 <see cref="YCBox.Core.Uninstall.LeftoverCleaner"/>），而 Program Files 下的残留文件夹正是要删的。
        /// </summary>
        internal static Task<SpaceDeleteResult> RecycleAsync(string path)
        {
            // 系统的文件操作需要 STA 线程，回收站放不下时会弹系统对话框确认
            var tcs = new TaskCompletionSource<SpaceDeleteResult>();
            var thread = new Thread(() =>
            {
                try
                {
                    tcs.SetResult(Recycle(path));
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return tcs.Task;
        }

        private static SpaceDeleteResult Recycle(string path)
        {
            var from = path.TrimEnd('\\') + "\0\0";
            // 可撤销（进回收站）、不弹“确定要删除吗”（我们自己问过了）、不显示进度、
            // 但放不进回收站时一定要警告（否则系统会悄悄永久删除）
            const ushort flags = Native.FOF_ALLOWUNDO | Native.FOF_NOCONFIRMATION | Native.FOF_SILENT | Native.FOF_WANTNUKEWARNING;
            int code;
            bool aborted;
            if (IntPtr.Size == 4)
            {
                // 32 位系统上这个结构是 1 字节对齐
                var op = new Native.SHFILEOPSTRUCT32 { wFunc = Native.FO_DELETE, pFrom = from, fFlags = flags };
                code = Native.SHFileOperation32(ref op);
                aborted = op.fAnyOperationsAborted;
            }
            else
            {
                var op = new Native.SHFILEOPSTRUCT64 { wFunc = Native.FO_DELETE, pFrom = from, fFlags = flags };
                code = Native.SHFileOperation64(ref op);
                aborted = op.fAnyOperationsAborted;
            }
            var exists = Exists(path);
            return new SpaceDeleteResult
            {
                Completed = !exists,
                Aborted = aborted,
                Failed = exists && !aborted ? 1 : 0,
                FirstError = code == 0 || aborted ? null : "系统返回错误 0x" + code.ToString("X"),
            };
        }

        private static SpaceDeleteResult DeletePermanently(string path)
        {
            var result = new SpaceDeleteResult();
            var full = Long(path.TrimEnd('\\'));
            var attributes = Native.GetFileAttributesW(full);
            if (attributes == Native.INVALID_FILE_ATTRIBUTES)
            {
                result.Completed = true;
                return result;
            }
            if ((attributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0)
                DeleteDirectory(full, attributes, result);
            else
                DeleteFile(full, attributes, result);
            result.Completed = !Exists(path);
            return result;
        }

        private static void DeleteDirectory(string dir, uint attributes, SpaceDeleteResult result)
        {
            // 目录联接 / 符号链接只删链接本身，绝不进入（否则会删掉别处的文件）
            if ((attributes & Native.FILE_ATTRIBUTE_REPARSE_POINT) == 0)
            {
                var handle = Native.FindFirstFileExW(dir + "\\*", 1, out var data, 0, IntPtr.Zero, 2);
                if (handle != Native.InvalidHandle)
                {
                    try
                    {
                        do
                        {
                            if (data.cFileName == "." || data.cFileName == "..")
                                continue;
                            var child = dir + "\\" + data.cFileName;
                            if ((data.dwFileAttributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0)
                                DeleteDirectory(child, data.dwFileAttributes, result);
                            else
                                DeleteFile(child, data.dwFileAttributes, result);
                        }
                        while (Native.FindNextFileW(handle, out data));
                    }
                    finally
                    {
                        Native.FindClose(handle);
                    }
                }
            }
            if ((attributes & Native.FILE_ATTRIBUTE_READONLY) != 0)
                Native.SetFileAttributesW(dir, attributes & ~Native.FILE_ATTRIBUTE_READONLY);
            if (!Native.RemoveDirectoryW(dir))
                Fail(result, dir);
        }

        private static void DeleteFile(string file, uint attributes, SpaceDeleteResult result)
        {
            if ((attributes & (Native.FILE_ATTRIBUTE_READONLY | Native.FILE_ATTRIBUTE_HIDDEN | Native.FILE_ATTRIBUTE_SYSTEM)) != 0)
                Native.SetFileAttributesW(file, Native.FILE_ATTRIBUTE_NORMAL);
            if (!Native.DeleteFileW(file))
                Fail(result, file);
        }

        private static void Fail(SpaceDeleteResult result, string path)
        {
            var error = Marshal.GetLastWin32Error();
            if (error == Native.ERROR_DIR_NOT_EMPTY)
                return; // 里面有删不掉的文件，已经单独计过
            result.Failed++;
            if (result.FirstError == null)
                result.FirstError = path.Replace(@"\\?\", "") + "：" + new System.ComponentModel.Win32Exception(error).Message;
        }

        private static bool Exists(string path) =>
            Native.GetFileAttributesW(Long(path.TrimEnd('\\'))) != Native.INVALID_FILE_ATTRIBUTES;

        private static string Long(string path) =>
            path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
            : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path.Substring(2)
            : @"\\?\" + path;

        private static class Native
        {
            public static readonly IntPtr InvalidHandle = new IntPtr(-1);
            public const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
            public const uint FILE_ATTRIBUTE_READONLY = 0x1;
            public const uint FILE_ATTRIBUTE_HIDDEN = 0x2;
            public const uint FILE_ATTRIBUTE_SYSTEM = 0x4;
            public const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
            public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
            public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
            public const int ERROR_DIR_NOT_EMPTY = 145;

            public const uint FO_DELETE = 3;
            public const ushort FOF_SILENT = 0x4;
            public const ushort FOF_NOCONFIRMATION = 0x10;
            public const ushort FOF_ALLOWUNDO = 0x40;
            public const ushort FOF_WANTNUKEWARNING = 0x4000;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
            public struct SHFILEOPSTRUCT32
            {
                public IntPtr hwnd;
                public uint wFunc;
                public string pFrom;
                public string pTo;
                public ushort fFlags;
                [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
                public IntPtr hNameMappings;
                public string lpszProgressTitle;
            }

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct SHFILEOPSTRUCT64
            {
                public IntPtr hwnd;
                public uint wFunc;
                public string pFrom;
                public string pTo;
                public ushort fFlags;
                [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
                public IntPtr hNameMappings;
                public string lpszProgressTitle;
            }

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
            public static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
            public static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 op);

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct WIN32_FIND_DATAW
            {
                public uint dwFileAttributes;
                public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
                public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
                public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
                public uint nFileSizeHigh;
                public uint nFileSizeLow;
                public uint dwReserved0;
                public uint dwReserved1;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr FindFirstFileExW(string fileName, int infoLevel, out WIN32_FIND_DATAW data,
                int searchOp, IntPtr searchFilter, int additionalFlags);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool FindNextFileW(IntPtr handle, out WIN32_FIND_DATAW data);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool FindClose(IntPtr handle);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern uint GetFileAttributesW(string path);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool SetFileAttributesW(string path, uint attributes);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool DeleteFileW(string path);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool RemoveDirectoryW(string path);
        }
    }
}
