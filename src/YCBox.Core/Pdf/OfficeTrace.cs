using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace YCBox.Core.Pdf
{
    /// <summary>
    /// Office 转换的排查记录：每一步做了什么、COM 返回了什么错误码、前后有哪些 Office 进程。
    /// 转换结束后追加到 Data\office.log（只留最近一段），出问题时让用户把这个文件发过来。
    /// </summary>
    internal static class OfficeTrace
    {
        private static readonly object Gate = new object();
        private static readonly List<string> Lines = new List<string>();
        private static readonly Stopwatch Clock = new Stopwatch();
        private const long MaxLogBytes = 256 * 1024;

        public static string LogPath => AppPaths.Data("office.log");

        public static void Begin(string what)
        {
            lock (Gate)
            {
                Lines.Clear();
                Clock.Restart();
            }
            Add("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + what);
            Add("进程：" + (Environment.Is64BitProcess ? "64" : "32") + " 位，管理员=" + Safe(UnelevatedProcess.CurrentIsElevated)
                + "，系统 " + Environment.OSVersion.VersionString);
        }

        public static void Add(string line)
        {
            lock (Gate)
                Lines.Add("[" + Clock.ElapsedMilliseconds.ToString().PadLeft(6) + "ms] " + line);
        }

        /// <summary>把异常记成一行：类型、HRESULT、消息。</summary>
        public static void Error(string step, Exception ex)
        {
            if (ex == null)
                return;
            var code = ex is COMException com ? " 0x" + ((uint)com.ErrorCode).ToString("X8") : " 0x" + ((uint)ex.HResult).ToString("X8");
            Add(step + " 失败：" + ex.GetType().Name + code + " " + (ex.Message ?? "").Replace("\r", " ").Replace("\n", " "));
        }

        public static void Processes(string label, params string[] names)
        {
            var parts = new List<string>();
            foreach (var name in names)
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        string started = "?";
                        try
                        {
                            started = p.StartTime.ToString("HH:mm:ss");
                        }
                        catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                        {
                        }
                        parts.Add(name + "#" + p.Id + "(" + started + (p.MainWindowHandle == IntPtr.Zero ? "，无窗口" : "") + ")");
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
            Add(label + "：" + (parts.Count == 0 ? "无" : string.Join(" ", parts)));
        }

        /// <summary>转换程序（普通权限）写出的记录，并进这一次。</summary>
        public static void Merge(string file)
        {
            if (!File.Exists(file))
            {
                Add("转换程序没有留下记录");
                return;
            }
            try
            {
                foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                    Add("  | " + line);
            }
            catch (IOException ex)
            {
                Error("读取转换程序的记录", ex);
            }
        }

        public static string Text
        {
            get
            {
                lock (Gate)
                    return string.Join(Environment.NewLine, Lines);
            }
        }

        /// <summary>写到指定文件（转换程序用）。</summary>
        public static void SaveTo(string file)
        {
            try
            {
                File.WriteAllText(file, Text, new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }

        /// <summary>追加到 office.log；太大时只留后半段。</summary>
        public static void Flush()
        {
            try
            {
                var path = LogPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                {
                    var old = File.ReadAllText(path, Encoding.UTF8);
                    File.WriteAllText(path, old.Substring(old.Length / 2), new UTF8Encoding(false));
                }
                File.AppendAllText(path, Text + Environment.NewLine + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
            }
        }

        private static string Safe(Func<bool> f)
        {
            try
            {
                return f() ? "是" : "否";
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
            {
                return "?";
            }
        }
    }
}
