using System.Windows.Media;
using YCBox.Core.Space;

namespace YCBox.App.Controls
{
    /// <summary>空间分析的配色：低饱和、白字可读（对比度 ≥ 4.5）。和界面的 Win11 配色同一套色相。</summary>
    public static class SpacePalette
    {
        public static readonly Color[] Branch =
        {
            C("#005A9E"), // 系统蓝
            C("#5B3FC4"), // 紫
            C("#0B6A0B"), // 绿
            C("#025F63"), // 青
            C("#93278A"), // 洋红
            C("#9C420B"), // 橙
            C("#4A5866"), // 石板灰
        };

        /// <summary>颜色标记：红、橙、绿、蓝。</summary>
        public static readonly Color[] Tags =
        {
            Colors.Transparent,
            C("#A4262C"),
            C("#7A4A00"),
            C("#2C6428"),
            C("#2C5A92"),
        };

        public static Color BranchColor(int branch) => Branch[((branch % Branch.Length) + Branch.Length) % Branch.Length];

        public static Color TypeColor(SpaceFileKind kind)
        {
            switch (kind)
            {
                case SpaceFileKind.Folder: return C("#3B4652");
                case SpaceFileKind.Media: return C("#93278A");
                case SpaceFileKind.Image: return C("#025F63");
                case SpaceFileKind.Archive: return C("#9C420B");
                case SpaceFileKind.System: return C("#4A5866");
                case SpaceFileKind.Program: return C("#005A9E");
                case SpaceFileKind.Document: return C("#0B6A0B");
                default: return C("#555A60");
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
