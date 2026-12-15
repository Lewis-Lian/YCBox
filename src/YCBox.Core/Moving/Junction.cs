using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace YCBox.Core.Moving
{
    /// <summary>
    /// 目录联接（junction）：在原位置留一个“入口”，程序访问时系统自动转到另一个盘上的真实文件夹。
    /// 不需要管理员权限，Win7 起都支持，只能指向本机磁盘。
    /// </summary>
    public static class Junction
    {
        private const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;
        private const uint FSCTL_GET_REPARSE_POINT = 0x000900A8;
        private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_ALL = 0x7;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const string NonParsedPrefix = @"\??\";

        /// <summary>在 <paramref name="link"/>（必须不存在）建立指向 <paramref name="target"/>（必须存在）的目录联接。</summary>
        public static void Create(string link, string target)
        {
            target = Path.GetFullPath(target).TrimEnd('\\');
            if (!Directory.Exists(target))
                throw new DirectoryNotFoundException("目标文件夹不存在：" + target);
            if (Directory.Exists(link) || File.Exists(link))
                throw new IOException("原位置已经有同名的文件或文件夹：" + link);

            Directory.CreateDirectory(link);
            try
            {
                var substitute = Encoding.Unicode.GetBytes(NonParsedPrefix + target + "\\");
                var print = Encoding.Unicode.GetBytes(target);
                // REPARSE_DATA_BUFFER（MountPointReparseBuffer）：两段名字各自以 \0 结尾
                var pathBuffer = substitute.Length + 2 + print.Length + 2;
                var dataLength = 8 + pathBuffer;
                var buffer = new byte[8 + dataLength];
                BitConverter.GetBytes(IO_REPARSE_TAG_MOUNT_POINT).CopyTo(buffer, 0);
                BitConverter.GetBytes((ushort)dataLength).CopyTo(buffer, 4);
                BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8);                          // SubstituteNameOffset
                BitConverter.GetBytes((ushort)substitute.Length).CopyTo(buffer, 10);         // SubstituteNameLength
                BitConverter.GetBytes((ushort)(substitute.Length + 2)).CopyTo(buffer, 12);   // PrintNameOffset
                BitConverter.GetBytes((ushort)print.Length).CopyTo(buffer, 14);              // PrintNameLength
                substitute.CopyTo(buffer, 16);
                print.CopyTo(buffer, 16 + substitute.Length + 2);

                using (var handle = Open(link, GENERIC_WRITE))
                {
                    if (!DeviceIoControl(handle, FSCTL_SET_REPARSE_POINT, buffer, buffer.Length, null, 0, out _, IntPtr.Zero))
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "无法建立链接：" + new Win32Exception(Marshal.GetLastWin32Error()).Message);
                }
            }
            catch
            {
                try
                {
                    Directory.Delete(link);
                }
                catch (Exception)
                {
                    // 留下的是空文件夹，不影响
                }
                throw;
            }
        }

        /// <summary>是目录联接时返回它指向的文件夹（不带结尾的 \）；不是联接或不存在返回 null。</summary>
        public static string GetTarget(string path)
        {
            var attributes = GetFileAttributesW(path);
            if (attributes == uint.MaxValue || (attributes & 0x400) == 0 || (attributes & 0x10) == 0)
                return null;
            using (var handle = Open(path, GENERIC_READ))
            {
                var buffer = new byte[16 * 1024];
                if (!DeviceIoControl(handle, FSCTL_GET_REPARSE_POINT, null, 0, buffer, buffer.Length, out _, IntPtr.Zero))
                    return null;
                if (BitConverter.ToUInt32(buffer, 0) != IO_REPARSE_TAG_MOUNT_POINT)
                    return null;
                int offset = BitConverter.ToUInt16(buffer, 8);
                int length = BitConverter.ToUInt16(buffer, 10);
                var target = Encoding.Unicode.GetString(buffer, 16 + offset, length);
                if (target.StartsWith(NonParsedPrefix, StringComparison.Ordinal))
                    target = target.Substring(NonParsedPrefix.Length);
                return target.TrimEnd('\\');
            }
        }

        public static bool IsJunction(string path) => GetTarget(path) != null;

        /// <summary>删除联接本身（不会碰它指向的文件）。</summary>
        public static void Remove(string link)
        {
            if (!IsJunction(link))
                throw new IOException("这不是目录链接：" + link);
            // 删除空目录 = 只删掉链接
            if (!RemoveDirectoryW(link))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        private static SafeFileHandle Open(string path, uint access)
        {
            var handle = CreateFileW(path, access, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            if (handle.IsInvalid)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return handle;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize,
            out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFileAttributesW(string name);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool RemoveDirectoryW(string name);
    }
}
