using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace YCBox.Core
{
    /// <summary>
    /// YCBox 在这台电脑上一共腾出了多少空间（垃圾清理和深度清理真正删掉的大小，移到回收站的不算）。
    /// 单独存一个小文件 Data\lifetime.txt，不和设置文件抢写。记不下来也不影响清理。
    /// 思路参考 Roomy（MIT，krezio/roomy）的 LifetimeStats。
    /// </summary>
    public static class LifetimeStats
    {
        public const string FileName = "lifetime.txt";

        private static readonly object Gate = new object();

        /// <summary>总数变了（首页跟着刷新）。</summary>
        public static event EventHandler Changed;

        public static string FilePath => AppPaths.Data(FileName);

        public static long Total => Read(FilePath);

        /// <summary>加上这次腾出的空间，返回新的总数。永远不抛异常。</summary>
        public static long Add(long bytes)
        {
            var total = Add(FilePath, bytes);
            try
            {
                Changed?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception)
            {
            }
            return total;
        }

        internal static long Add(string file, long bytes)
        {
            lock (Gate)
            {
                var total = Read(file);
                if (bytes <= 0)
                    return total;
                total = total > long.MaxValue - bytes ? long.MaxValue : total + bytes;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    // 先写临时文件再换过去：写到一半断电也不会把总数清零
                    var temp = file + ".tmp";
                    File.WriteAllText(temp, total.ToString(CultureInfo.InvariantCulture), Encoding.ASCII);
                    if (File.Exists(file))
                        File.Replace(temp, file, null);
                    else
                        File.Move(temp, file);
                }
                catch (Exception)
                {
                }
                return total;
            }
        }

        internal static long Read(string file)
        {
            try
            {
                if (!File.Exists(file))
                    return 0;
                return long.TryParse(File.ReadAllText(file).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }
}
