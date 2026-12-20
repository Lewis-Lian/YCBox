using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace YCBox.Core
{
    /// <summary>
    /// 把程序出的错写进数据目录的 crash.log（只留在本机，不上传），用户可以把这个文件发给我们排查。
    /// 写日志本身永远不抛异常。思路参考 Roomy（MIT，krezio/roomy）的 CrashLog。
    /// </summary>
    public static class CrashLog
    {
        public const string FileName = "crash.log";

        /// <summary>超过这个大小就只留后面一半（从一条记录的开头切）。</summary>
        internal const int MaxBytes = 512 * 1024;

        internal const string EntryMark = "==== ";

        private static readonly object Gate = new object();

        public static string FilePath => AppPaths.Data(FileName);

        /// <summary>记一条错误；返回是否写成功。</summary>
        public static bool Write(Exception error, string where) => Write(FilePath, error, where, DateTime.Now);

        internal static bool Write(string file, Exception error, string where, DateTime now)
        {
            try
            {
                var entry = new StringBuilder();
                entry.Append(EntryMark).Append(now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                    .Append("  ").Append(where ?? "未知位置").AppendLine();
                entry.Append("版本 ").Append(Update.UpdateChecker.Format(Update.UpdateChecker.CurrentVersion))
                    .Append(" · Windows ").Append(Environment.OSVersion.Version)
                    .Append(Environment.Is64BitOperatingSystem ? " 64 位" : " 32 位").AppendLine();
                entry.AppendLine(error?.ToString() ?? "（没有异常信息）");
                entry.AppendLine();
                lock (Gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.AppendAllText(file, entry.ToString(), Encoding.UTF8);
                    Trim(file);
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>文件太大时只留后面的记录，切口落在某条记录的开头，不会留下半行。</summary>
        internal static void Trim(string file)
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length <= MaxBytes)
                return;
            var text = File.ReadAllText(file, Encoding.UTF8);
            var start = text.IndexOf(Environment.NewLine + EntryMark, text.Length / 2, StringComparison.Ordinal);
            var kept = start < 0 ? "" : text.Substring(start + Environment.NewLine.Length);
            File.WriteAllText(file, kept, Encoding.UTF8);
        }
    }
}
