using System.Windows.Media;
using YCBox.Core.Space;

namespace YCBox.App.Controls
{
    /// <summary>空间分析的配色：低饱和、白字可读（对比度 ≥ 4.5）。红色印章色不用在这里。</summary>
    public static class SpacePalette
    {
        public static readonly Color[] Branch =
        {
            C("#1F5A44"), // 银行绿
            C("#365571"), // 石板蓝
            C("#4F5B25"), // 橄榄
            C("#245D5B"), // 青
            C("#5C4A78"), // 灰紫
            C("#654C32"), // 赭
            C("#46554E"), // 墨绿灰
        };

        /// <summary>颜色标记：红、橙、绿、蓝。</summary>
        public static readonly Color[] Tags =
        {
            Colors.Transparent,
            C("#A23931"),
            C("#884B10"),
            C("#2C6428"),
            C("#2C5A92"),
        };

        public static Color BranchColor(int branch) => Branch[((branch % Branch.Length) + Branch.Length) % Branch.Length];

        public static Color TypeColor(SpaceFileKind kind)
        {
            switch (kind)
            {
                case SpaceFileKind.Folder: return C("#3E4B45");
                case SpaceFileKind.Media: return C("#5C4A78");
                case SpaceFileKind.Image: return C("#245D5B");
                case SpaceFileKind.Archive: return C("#654C32");
                case SpaceFileKind.System: return C("#46554E");
                case SpaceFileKind.Program: return C("#365571");
                case SpaceFileKind.Document: return C("#4F5B25");
                default: return C("#555A57");
            }
        }

        /// <summary>节点在当前配色下的颜色（颜色标记优先，会传给下级）。</summary>
        public static Color For(SpaceNode node, int branch, bool byType)
        {
            var tag = SpaceFilter.EffectiveTag(node);
            if (tag > 0 && tag < Tags.Length)
                return Tags[tag];
            return byType ? TypeColor(SpaceFileTypes.Kind(node)) : BranchColor(branch);
        }

        private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    }
}
