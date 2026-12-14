using System;
using System.IO;

namespace YCBox.Core
{
    /// <summary>规则库文件位置：随程序发布的版本在 Rules\，在线更新的版本在 %LOCALAPPDATA%\YCBox\Rules\（优先）。</summary>
    public static class RuleFiles
    {
        public const string Winapp2FileName = "Winapp2.ini";
        public const string WinsysFileName = "Winsys.ini";

        /// <summary>与 FluentCleaner 相同的更新源。</summary>
        public const string Winapp2UpdateUrl = "https://raw.githubusercontent.com/builtbybel/FluentCleaner/master/Winapp2.ini";

        public static string BundledDir { get; set; } = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Rules");

        public static string UserDir { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "Rules");

        public static string ResolveWinapp2()
        {
            var updated = Path.Combine(UserDir, Winapp2FileName);
            return File.Exists(updated) ? updated : Path.Combine(BundledDir, Winapp2FileName);
        }

        public static string ResolveWinsys() => Path.Combine(BundledDir, WinsysFileName);

        /// <summary>读取规则库文件头部的 "; Version: xxx"。</summary>
        public static string ReadVersion(string path)
        {
            try
            {
                using (var reader = new StreamReader(path))
                {
                    for (var i = 0; i < 10; i++)
                    {
                        var line = reader.ReadLine();
                        if (line == null)
                            break;
                        var index = line.IndexOf("Version:", StringComparison.OrdinalIgnoreCase);
                        if (line.StartsWith(";") && index >= 0)
                            return line.Substring(index + "Version:".Length).Trim();
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return "未知";
        }
    }
}
