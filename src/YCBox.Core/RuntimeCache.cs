using System;
using System.Collections.Generic;
using FluentCleaner.Models;

namespace YCBox.Core
{
    /// <summary>
    /// 临时文件夹里的 “.net” 文件夹：打包成单个 exe 的 .NET 程序运行时把自己解压到这里再加载，
    /// 程序开着时删掉它会让程序报错退出。清理永远不进这种文件夹。
    /// （Roomy 0.1.7 修过同样的问题，见 krezio/roomy，MIT。）
    /// </summary>
    public static class RuntimeCache
    {
        public const string FolderName = ".net";

        public static bool IsRuntimeFolder(string folderName) =>
            string.Equals(folderName, FolderName, StringComparison.OrdinalIgnoreCase);

        /// <summary>路径里有一层是 “.net” 文件夹。</summary>
        public static bool IsInside(string path) =>
            !string.IsNullOrEmpty(path) && path.IndexOf("\\" + FolderName + "\\", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>从规则扫描结果里去掉 “.net” 文件夹里的文件，大小跟着重算。</summary>
        public static void Exclude(ScanResult result)
        {
            if (result == null || result.Entry?.VolumeCache != null || result.FilesToDelete.Count == 0)
                return;
            var kept = new List<string>(result.FilesToDelete.Count);
            long removed = 0;
            foreach (var file in result.FilesToDelete)
            {
                if (!IsInside(file))
                {
                    kept.Add(file);
                    continue;
                }
                if (result.FileSizes.TryGetValue(file, out var size))
                    removed += size;
                result.FileSizes.Remove(file);
            }
            if (kept.Count == result.FilesToDelete.Count)
                return;
            result.FilesToDelete = kept;
            result.TotalBytes = Math.Max(0, result.TotalBytes - removed);
        }
    }
}
