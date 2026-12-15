using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using FluentCleaner.Models;
using YCBox.Core.Space;

namespace YCBox.App.Controls
{
    /// <summary>
    /// 空间分析方块图：面积和占用成正比。单击选中，双击进入文件夹。
    /// 直接用 DrawingContext 绘制，上万个方块在老电脑上也流畅。
    /// </summary>
    public sealed class SpaceTreemap : FrameworkElement
    {
        /// <summary>分支颜色：取自“存折”配色的低饱和色，白字都能看清（对比度 ≥ 4.5）。红色留给印章，琥珀留给提醒，这里不用。</summary>
        public static readonly Color[] Palette =
        {
            (Color)ColorConverter.ConvertFromString("#1F5A44"), // 银行绿
            (Color)ColorConverter.ConvertFromString("#365571"), // 石板蓝
            (Color)ColorConverter.ConvertFromString("#4F5B25"), // 橄榄
            (Color)ColorConverter.ConvertFromString("#245D5B"), // 青
            (Color)ColorConverter.ConvertFromString("#5C4A78"), // 灰紫
            (Color)ColorConverter.ConvertFromString("#654C32"), // 赭
            (Color)ColorConverter.ConvertFromString("#46554E"), // 墨绿灰
        };

        private static readonly Color Paper = (Color)ColorConverter.ConvertFromString("#F7FAF8");
        private static readonly Brush PaperBrush = Freeze(new SolidColorBrush(Paper));
        private static readonly Pen GapPen = Freeze(new Pen(PaperBrush, 1));
        private static readonly Pen SelectPen = Freeze(new Pen(Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1C2622"))), 3));
        private static readonly Pen HoverPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF))), 2));
        private static readonly Typeface LabelFace = new Typeface(new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private static readonly Typeface LabelBold = new Typeface(new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        private List<MapTile> _tiles = new List<MapTile>();
        private Size _laidOutFor;
        private SpaceNode _laidOutFolder;
        private int _laidOutRevision;
        private MapTile _hover;

        public SpaceTreemap()
        {
            ClipToBounds = true;
            ToolTip = string.Empty;
            System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 300);
            System.Windows.Controls.ToolTipService.SetPlacement(this, System.Windows.Controls.Primitives.PlacementMode.Mouse);
        }

        public static readonly DependencyProperty FolderProperty = DependencyProperty.Register(
            nameof(Folder), typeof(SpaceNode), typeof(SpaceTreemap),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>当前显示的文件夹。</summary>
        public SpaceNode Folder
        {
            get => (SpaceNode)GetValue(FolderProperty);
            set => SetValue(FolderProperty, value);
        }

        public static readonly DependencyProperty RevisionProperty = DependencyProperty.Register(
            nameof(Revision), typeof(int), typeof(SpaceTreemap),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>树内容变了（例如删除后）时加一，强制重新布局。</summary>
        public int Revision
        {
            get => (int)GetValue(RevisionProperty);
            set => SetValue(RevisionProperty, value);
        }

        public static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(
            nameof(Selected), typeof(SpaceNode), typeof(SpaceTreemap),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

        public SpaceNode Selected
        {
            get => (SpaceNode)GetValue(SelectedProperty);
            set => SetValue(SelectedProperty, value);
        }

        public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
            nameof(OpenCommand), typeof(ICommand), typeof(SpaceTreemap));

        /// <summary>双击方块时执行，参数是那个节点。</summary>
        public ICommand OpenCommand
        {
            get => (ICommand)GetValue(OpenCommandProperty);
            set => SetValue(OpenCommandProperty, value);
        }

        public static Color BranchColor(int branch) => Palette[((branch % Palette.Length) + Palette.Length) % Palette.Length];

        private void EnsureLayout()
        {
            if (_laidOutFolder == Folder && _laidOutFor == RenderSize && _laidOutRevision == Revision)
                return;
            _laidOutFolder = Folder;
            _laidOutRevision = Revision;
            _laidOutFor = RenderSize;
            _hover = null;
            _tiles = Folder == null
                ? new List<MapTile>()
                : TreemapLayout.Layout(Folder, new MapRect(0, 0, RenderSize.Width, RenderSize.Height), maxDepth: 2, headerHeight: 20);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(PaperBrush, null, new Rect(RenderSize));
            EnsureLayout();
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            MapTile selected = null;
            foreach (var tile in _tiles)
            {
                var r = ToRect(tile.Rect);
                var fill = Fill(tile);
                dc.DrawRectangle(fill, GapPen, r);
                DrawLabel(dc, tile, r, dpi);
                if (Selected != null && tile.Node == Selected)
                    selected = tile;
            }
            if (_hover != null && _hover != selected)
                dc.DrawRectangle(null, HoverPen, Inset(ToRect(_hover.Rect), 1));
            if (selected != null)
                dc.DrawRectangle(null, SelectPen, Inset(ToRect(selected.Rect), 1.5));
        }

        private static Brush Fill(MapTile tile)
        {
            var color = BranchColor(tile.Branch);
            // 越深的层越浅；文件比文件夹浅一点；“小文件”合计更浅
            return Freeze(new SolidColorBrush(Blend(color, Paper, Mix(tile))));
        }

        /// <summary>
        /// 和纸色的混合比例：内层、文件稍浅（白字仍有 4.5:1 以上），“小文件”合计明显浅（改用深色字）。
        /// </summary>
        private static double Mix(MapTile tile)
        {
            if (tile.Node.IsSmallFiles)
                return 0.5;
            return tile.Depth * 0.12 + (tile.Node.IsDirectory ? 0 : 0.06);
        }

        private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        private static void DrawLabel(DrawingContext dc, MapTile tile, Rect r, double dpi)
        {
            // 方块够大才写字：文件夹写在顶部标题条，其他写在左上角
            if (r.Width < 56 || r.Height < 20)
                return;
            Brush ink = Brushes.White;
            if (tile.Node.IsSmallFiles)
                ink = DarkInk;
            var name = new FormattedText(tile.Node.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                tile.Depth == 0 ? LabelBold : LabelFace, 12, ink, dpi)
            {
                MaxTextWidth = Math.Max(1, r.Width - 10),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(name, new Point(r.X + 5, r.Y + 3));

            if (r.Height >= 40 && r.Width >= 64 && !(tile.Node.HasChildren && tile.Depth == 0 && r.Height >= 50))
            {
                var size = new FormattedText(ScanResult.FormatBytes(tile.Node.Size), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    LabelFace, 12, ink, dpi) { MaxTextWidth = Math.Max(1, r.Width - 10), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(size, new Point(r.X + 5, r.Y + 20));
            }
            else if (tile.Node.HasChildren && tile.Depth == 0 && r.Width >= 140)
            {
                // 有内层方块的文件夹：大小写在标题条右侧
                var size = new FormattedText(ScanResult.FormatBytes(tile.Node.Size), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    LabelFace, 12, ink, dpi);
                if (size.Width + name.Width + 24 < r.Width)
                    dc.DrawText(size, new Point(r.Right - size.Width - 6, r.Y + 3));
            }
        }

        private static readonly Brush DarkInk = Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1C2622")));

        private static Rect ToRect(MapRect r) => new Rect(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));

        private static Rect Inset(Rect r, double by) =>
            r.Width > by * 2 && r.Height > by * 2 ? new Rect(r.X + by, r.Y + by, r.Width - by * 2, r.Height - by * 2) : r;

        /// <summary>鼠标位置上最深的方块。</summary>
        private MapTile HitTile(Point p)
        {
            MapTile hit = null;
            foreach (var tile in _tiles)
            {
                if (tile.Rect.Contains(p.X, p.Y) && (hit == null || tile.Depth >= hit.Depth))
                    hit = tile;
            }
            return hit;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var hit = HitTile(e.GetPosition(this));
            if (hit == _hover)
                return;
            _hover = hit;
            ToolTip = hit == null ? null : TooltipText(hit.Node);
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = null;
            InvalidateVisual();
        }

        private string TooltipText(SpaceNode node)
        {
            var share = Folder != null && Folder.Size > 0 ? (double)node.Size / Folder.Size : 0;
            var text = node.Name + "\n" + ScanResult.FormatBytes(node.Size) + "，占当前文件夹 " + share.ToString("P1");
            if (node.IsDirectory)
                text += "\n双击进入";
            return text;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            var hit = HitTile(e.GetPosition(this));
            if (hit == null)
                return;
            if (e.ClickCount >= 2)
            {
                if (OpenCommand?.CanExecute(hit.Node) == true)
                    OpenCommand.Execute(hit.Node);
            }
            else
            {
                Selected = hit.Node;
            }
            e.Handled = true;
        }

        private static T Freeze<T>(T freezable) where T : Freezable
        {
            freezable.Freeze();
            return freezable;
        }
    }
}
