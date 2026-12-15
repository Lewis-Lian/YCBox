using System;
using System.Linq;

namespace YCBox.Core.Space
{
    /// <summary>删除之后更新已扫描的树，不用整盘重扫。</summary>
    public static class SpaceTree
    {
        /// <summary>
        /// 用 <paramref name="replacement"/>（同一路径重新扫描的结果；为 null 表示已经不存在）替换 <paramref name="node"/>，
        /// 并把大小和文件数的变化一路加到根。返回替换后的节点（可能为 null）。
        /// </summary>
        public static SpaceNode Replace(SpaceNode node, SpaceNode replacement)
        {
            if (node == null)
                throw new ArgumentNullException(nameof(node));
            var parent = node.Parent ?? throw new InvalidOperationException("不能替换根节点。");
            var index = parent.Children.IndexOf(node);
            if (index < 0)
                throw new InvalidOperationException("节点不在它的父文件夹里。");

            var sizeDelta = (replacement?.Size ?? 0) - node.Size;
            var countDelta = (replacement?.FileCount ?? 0) - node.FileCount;

            if (replacement == null)
            {
                parent.Children.RemoveAt(index);
            }
            else
            {
                replacement.Name = node.Name;
                replacement.FullPath = node.FullPath;
                replacement.Parent = parent;
                parent.Children[index] = replacement;
            }
            node.Parent = null;

            for (var n = parent; n != null; n = n.Parent)
            {
                n.Size += sizeDelta;
                n.FileCount += countDelta;
                n.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
            }
            return replacement;
        }

        /// <summary>按完整路径在树里找节点（不区分大小写）；找不到返回 null。</summary>
        public static SpaceNode Find(SpaceNode root, string fullPath)
        {
            if (root == null || string.IsNullOrEmpty(fullPath))
                return null;
            var target = fullPath.TrimEnd('\\');
            var rootPath = root.FullPath.TrimEnd('\\');
            if (target.Equals(rootPath, StringComparison.OrdinalIgnoreCase))
                return root;
            if (!target.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase))
                return null;
            var node = root;
            foreach (var part in target.Substring(rootPath.Length + 1).Split('\\'))
            {
                node = node.Children?.FirstOrDefault(c => !c.IsSmallFiles && c.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
                if (node == null)
                    return null;
            }
            return node;
        }
    }
}
