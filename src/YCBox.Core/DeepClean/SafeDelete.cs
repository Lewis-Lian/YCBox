using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace YCBox.Core.DeepClean
{
    /// <summary>
    /// 按句柄删除：先打开文件本身（不跟随联接、符号链接），问 Windows 这个句柄实际指向哪里，
    /// 确认在允许清理的文件夹里，再用同一个句柄删掉。检查和删除之间路径被换成联接也删不到别处。
    /// 思路参考 Roomy（MIT，krezio/roomy）的 SafeFs。用到的系统接口 Vista 起都有，Win7 可用。
    /// </summary>
    internal static class SafeDelete
    {
        private const uint DELETE = 0x00010000;
        private const uint FILE_READ_ATTRIBUTES = 0x80;
        private const uint FILE_WRITE_ATTRIBUTES = 0x100;
        private const uint SHARE_ALL = 0x1 | 0x2 | 0x4;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

        private const int FileBasicInfoClass = 0;
        private const int FileDispositionInfoClass = 4;
        private const int FileDispositionInfoExClass = 21;
        private const uint FILE_DISPOSITION_FLAG_DELETE = 0x1;
        private const uint FILE_DISPOSITION_FLAG_POSIX_SEMANTICS = 0x2;
        private const uint FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE = 0x10;

        [StructLayout(LayoutKind.Sequential)]
        private struct FileBasicInfo
        {
            public long CreationTime;
            public long LastAccessTime;
            public long LastWriteTime;
            public long ChangeTime;
            public uint FileAttributes;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint length, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref uint info, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref byte info, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref FileBasicInfo info, uint size);

        private static string Extended(string full) =>
            full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full.Substring(2) : @"\\?\" + full;

        private static string Plain(string s)
        {
            if (s.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
                return @"\\" + s.Substring(8);
            return s.StartsWith(@"\\?\", StringComparison.Ordinal) ? s.Substring(4) : s;
        }

        private static string Trim(string p) => p.Length > 3 ? p.TrimEnd('\\') : p;

        /// <summary>打开条目本身（是联接时打开联接，不是它指向的地方）。</summary>
        private static SafeFileHandle Open(string full, bool forDelete) => CreateFileW(Extended(full),
            FILE_READ_ATTRIBUTES | (forDelete ? DELETE | FILE_WRITE_ATTRIBUTES : 0), SHARE_ALL, IntPtr.Zero, OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);

        /// <summary>文件夹的实际位置：经过联接时是联接指向的地方。打不开或查不到返回 null。</summary>
        public static string RealPath(string folder)
        {
            try
            {
                using (var handle = CreateFileW(Extended(Path.GetFullPath(folder)), FILE_READ_ATTRIBUTES, SHARE_ALL, IntPtr.Zero,
                           OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero))
                    return handle.IsInvalid ? null : FinalPath(handle);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Windows 说这个句柄实际在哪（普通路径写法）。</summary>
        private static string FinalPath(SafeFileHandle handle)
        {
            var sb = new StringBuilder(1024);
            var n = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, 0);
            if (n == 0)
                return null;
            if (n >= sb.Capacity)
            {
                sb = new StringBuilder((int)n + 1);
                n = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, 0);
                if (n == 0 || n >= sb.Capacity)
                    return null;
            }
            return Trim(Plain(sb.ToString()));
        }

        /// <summary>完整的长文件名写法（把 RUNNER~1 这种短名展开）。</summary>
        private static string LongPath(string path)
        {
            var full = Path.GetFullPath(path);
            var sb = new StringBuilder(1024);
            var n = GetLongPathNameW(Extended(full), sb, (uint)sb.Capacity);
            if (n == 0 || n >= sb.Capacity)
                return null;
            return Trim(Plain(sb.ToString()));
        }

        /// <summary>
        /// 文件夹的真实位置；路径上任何一层经过联接、符号链接或挂载点（或者不存在）时返回 null。
        /// 删除前用它确定“允许删的范围”。
        /// </summary>
        public static string TrustedRoot(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                    return null;
                var expected = LongPath(path);
                if (expected == null)
                    return null;
                using (var handle = Open(expected, forDelete: false))
                {
                    if (handle.IsInvalid)
                        return null;
                    var real = FinalPath(handle);
                    if (real == null || !string.Equals(real, expected, StringComparison.OrdinalIgnoreCase))
                        return null;
                }
                return (File.GetAttributes(expected) & FileAttributes.ReparsePoint) != 0 ? null : expected;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary><paramref name="real"/> 是 <paramref name="root"/> 本身或在它里面。</summary>
        public static bool IsInside(string real, string root) =>
            real != null && root != null
            && (string.Equals(real, root, StringComparison.OrdinalIgnoreCase)
                || real.StartsWith(root.EndsWith("\\", StringComparison.Ordinal) ? root : root + "\\", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// 删一个文件或空文件夹，前提是它实际就在 <paramref name="trustedRoot"/> 里面（不能是它本身）。
        /// 联接和符号链接只删链接本身。只读文件也删。正在被别的程序独占的删不掉，返回 false。
        /// </summary>
        public static bool Delete(string path, string trustedRoot)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(trustedRoot))
                return false;
            try
            {
                using (var handle = Open(Path.GetFullPath(path), forDelete: true))
                {
                    if (handle.IsInvalid)
                        return false;
                    var real = FinalPath(handle);
                    if (real == null || !IsInside(real, trustedRoot) || string.Equals(real, trustedRoot, StringComparison.OrdinalIgnoreCase))
                        return false;

                    // Win10 1709 起：立刻从文件夹里消失（即使别的程序开着它），只读也能删
                    var flags = FILE_DISPOSITION_FLAG_DELETE | FILE_DISPOSITION_FLAG_POSIX_SEMANTICS | FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE;
                    if (SetFileInformationByHandle(handle, FileDispositionInfoExClass, ref flags, sizeof(uint)))
                        return true;

                    // Win7/8 和 FAT 等文件系统：老办法，只读的先去掉只读（同样通过这个句柄）
                    ClearReadOnly(handle, path);
                    byte delete = 1;
                    return SetFileInformationByHandle(handle, FileDispositionInfoClass, ref delete, 1);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ClearReadOnly(SafeFileHandle handle, string path)
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(path);
            }
            catch (Exception)
            {
                return;
            }
            if ((attributes & FileAttributes.ReadOnly) == 0)
                return;
            var cleared = (uint)(attributes & ~FileAttributes.ReadOnly);
            // 时间填 0 表示不改；属性为 0 表示不改，所以全去掉时要写“普通”
            var info = new FileBasicInfo { FileAttributes = cleared == 0 ? (uint)FileAttributes.Normal : cleared };
            SetFileInformationByHandle(handle, FileBasicInfoClass, ref info, (uint)Marshal.SizeOf(typeof(FileBasicInfo)));
        }
    }
}
