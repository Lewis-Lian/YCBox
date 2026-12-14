using System.Collections.Generic;

namespace YCBox.Core.Models
{
    /// <summary>风险等级：Safe 默认勾选；Caution 默认不勾选，需要向用户说明。</summary>
    public enum RiskLevel
    {
        Safe,
        Caution
    }

    /// <summary>一条清理规则，描述“一类垃圾”。</summary>
    public sealed class CleanRule
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public RiskLevel Risk { get; set; } = RiskLevel.Safe;
        public List<CleanTarget> Targets { get; set; } = new List<CleanTarget>();
    }

    /// <summary>规则中的一个清理目标目录。</summary>
    public sealed class CleanTarget
    {
        /// <summary>目录路径，支持环境变量（%TEMP%）和目录通配符（User Data\*\Cache）。</summary>
        public string Path { get; set; }

        /// <summary>文件名匹配模式，默认 *。</summary>
        public string Pattern { get; set; } = "*";

        /// <summary>是否包含子目录。</summary>
        public bool Recursive { get; set; } = true;

        /// <summary>只清理超过该时长未修改的文件，0 表示不限制。</summary>
        public int MinAgeHours { get; set; }
    }
}
