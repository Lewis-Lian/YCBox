using System.Collections.Generic;

namespace YCBox.Core.Models
{
    public sealed class FileEntry
    {
        public FileEntry(string path, long size)
        {
            Path = path;
            Size = size;
        }

        public string Path { get; }
        public long Size { get; }
    }

    /// <summary>单条规则的扫描结果。</summary>
    public sealed class RuleScanResult
    {
        public RuleScanResult(CleanRule rule)
        {
            Rule = rule;
        }

        public CleanRule Rule { get; }
        public List<FileEntry> Files { get; } = new List<FileEntry>();

        /// <summary>实际扫描到的目标根目录（展开后），清理后用于删除空子目录。</summary>
        public List<string> RecursiveRoots { get; } = new List<string>();

        public long TotalBytes { get; internal set; }
        public int FileCount => Files.Count;
    }

    /// <summary>清理结果汇总。</summary>
    public sealed class CleanReport
    {
        public int DeletedFiles { get; internal set; }
        public int SkippedFiles { get; internal set; }
        public long FreedBytes { get; internal set; }
        public List<string> Errors { get; } = new List<string>();
    }
}
