namespace YCBox.Core.Space
{
    /// <summary>哪些重解析点算“指向别处的链接”（不展开，避免重复计算或扫到别的盘）。</summary>
    public static class SpaceLinks
    {
        public const uint MountPoint = 0xA0000003; // 目录联接、挂载点
        public const uint Symlink = 0xA000000C;    // 符号链接

        /// <summary>未知的类型（0）也按链接处理，宁可少算不重复算。</summary>
        public static bool IsLinkTag(uint tag) => tag == 0 || tag == MountPoint || tag == Symlink;
    }
}
