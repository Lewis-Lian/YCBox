using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace YCBox.Core.Moving
{
    /// <summary>
    /// 查是哪些程序在用某个文件夹里的文件。用系统的“重启管理器”（Vista 起都有），
    /// 和安装程序提示“请关闭以下程序”用的是同一个接口。
    /// </summary>
    public static class FileLocks
    {
        /// <summary>最多检查这么多文件，文件夹很大时只看前面一部分（足够找出常见的占用者）。</summary>
        private const int MaxFiles = 3000;

        /// <summary>返回程序名（去重）；查不出来返回空列表。</summary>
        public static IReadOnlyList<string> WhoIsUsing(string folder)
        {
            var names = new List<string>();
            try
            {
                var files = EnumerateFiles(folder).Take(MaxFiles).ToArray();
                if (files.Length > 0)
                    names.AddRange(Query(files));
            }
            catch (Exception)
            {
                // 查不出来就只给通用提示
            }

            // 程序本身就装在这个文件夹里
            var prefix = folder.TrimEnd('\\') + "\\";
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var file = process.MainModule?.FileName;
                    if (file != null && file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        names.Add(string.IsNullOrEmpty(process.MainWindowTitle) ? Path.GetFileName(file) : process.MainWindowTitle);
                }
                catch (Exception)
                {
                    // 系统进程读不到，跳过
                }
                finally
                {
                    process.Dispose();
                }
            }
            return names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static IEnumerable<string> EnumerateFiles(string folder)
        {
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                string[] files, dirs;
                try
                {
                    files = Directory.GetFiles(dir);
                    dirs = Directory.GetDirectories(dir);
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (var file in files)
                    yield return file;
                foreach (var sub in dirs)
                {
                    try
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0)
                            pending.Push(sub);
                    }
                    catch (Exception)
                    {
                        // 跳过
                    }
                }
            }
        }

        private static IEnumerable<string> Query(string[] files)
        {
            var key = new StringBuilder(64);
            if (RmStartSession(out var session, 0, key) != 0)
                return Array.Empty<string>();
            try
            {
                if (RmRegisterResources(session, (uint)files.Length, files, 0, null, 0, null) != 0)
                    return Array.Empty<string>();
                uint needed = 0, count = 0, reasons = 0;
                RM_PROCESS_INFO[] info = null;
                var code = RmGetList(session, out needed, ref count, null, ref reasons);
                for (var attempt = 0; attempt < 3 && code == 234 /* ERROR_MORE_DATA */; attempt++)
                {
                    count = needed;
                    info = new RM_PROCESS_INFO[count];
                    code = RmGetList(session, out needed, ref count, info, ref reasons);
                }
                if (code != 0 || info == null)
                    return Array.Empty<string>();
                return info.Take((int)count).Select(i => string.IsNullOrWhiteSpace(i.strAppName) ? i.strServiceShortName : i.strAppName).ToList();
            }
            finally
            {
                RmEndSession(session);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RM_UNIQUE_PROCESS
        {
            public int dwProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
            public int ApplicationType;
            public uint AppStatus;
            public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmStartSession(out uint session, int flags, StringBuilder key);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmEndSession(uint session);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmRegisterResources(uint session, uint fileCount, string[] files, uint appCount, RM_UNIQUE_PROCESS[] apps,
            uint serviceCount, string[] services);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RM_PROCESS_INFO[] info, ref uint rebootReasons);
    }
}
