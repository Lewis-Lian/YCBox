using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FluentCleaner.Models;
using YCBox.Core.Space;

namespace YCBox.App.Controls
{
    /// <summary>
    /// 空间分析方块图：面积和占用成正比。单击选中，双击进入文件夹，方向键移动选择，Enter 进入。
    /// 直接用 DrawingContext 绘制，上万个方块在老电脑上也流畅。进入/返回文件夹时有缩放过渡。
    /// </summary>
    public sealed class SpaceTreemap : FrameworkElement
    {
        private static readonly Color Paper = (Color)ColorConverter.ConvertFromString("#FFFFFF");
        private static readonly Brush PaperBrush = Freeze(new SolidColorBrush(Paper));
        private static readonly Pen GapPen = Freeze(new Pen(PaperBrush, 1));
        private static readonly Brush InkBrush = Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1B1B1B")));
        private static readonly Pen SelectPen = Freeze(new Pen(InkBrush, 3));
        private static readonly Pen SelectHalo = Freeze(new Pen(Brushes.White, 5));
        private static readonly Pen HoverPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF))), 2));
        private static readonly Typeface LabelFace = new Typeface(new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private static readonly Typeface LabelBold = new Typeface(new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        private List<MapTile> _tiles = new List<MapTile>();
        private Size _laidOutFor;
        private SpaceNode _laidOutFolder;
        private int _laidOutRevision = -1;
        private object _laidOutKey;
        private int _laidOutDepth;
        private MapTile _hover;

        public SpaceTreemap()
        {
            ClipToBounds = true;
            Focusable = true;
            FocusVisualStyle = null;
            ToolTip = string.Empty;
            System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 300);
            System.Windows.Controls.ToolTipService.SetPlacement(this, System.Windows.Controls.Primitives.PlacementMode.Mouse);
        }

        // ---- 属性 ----

        public static readonly DependencyProperty FolderProperty = DependencyProperty.Register(
            nameof(Folder), typeof(SpaceNode), typeof(SpaceTreemap),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) =>
                ((SpaceTreemap)d).OnFolderChanged((SpaceNode)e.OldValue, (SpaceNode)e.NewValue)));

        /// <summary>当前显示的文件夹。</summary>
        public SpaceNode Folder
        {
            get => (SpaceNode)GetValue(FolderProperty);
            set => SetValue(FolderProperty, value);
        }

        public static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(
            nameof(Selected), typeof(SpaceNode), typeof(SpaceTreemap),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

        public SpaceNode Selected
        {
            get => (SpaceNode)GetValue(SelectedProperty);
            set => SetValue(SelectedProperty, value);
        }

        public static readonly DependencyProperty RevisionProperty = DependencyProperty.Register(
            nameof(Revision), typeof(int), typeof(SpaceTreemap), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>树内容、配色或标记变了时加一，强制重新布局。</summary>
        public int Revision
        {
            get => (int)GetValue(RevisionProperty);
            set => SetValue(RevisionProperty, value);
        }

        public static readonly DependencyProperty DepthProperty = DependencyProperty.Register(
            nameof(Depth), typeof(int), typeof(SpaceTreemap), new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>往里画几层。</summary>
        public int Depth
        {
            get => (int)GetValue(DepthProperty);
            set => SetValue(DepthProperty, value);
        }

        public static readonly DependencyProperty ColorByTypeProperty = DependencyProperty.Register(
            nameof(ColorByType), typeof(bool), typeof(SpaceTreemap), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

        public bool ColorByType
        {
            get => (bool)GetValue(ColorByTypeProperty);
            set => SetValue(ColorByTypeProperty, value);
        }

        public static readonly DependencyProperty SizeOfProperty = DependencyProperty.Register(
            nameof(SizeOf), typeof(Func<SpaceNode, long>), typeof(SpaceTreemap), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>每个节点按多大画（有筛选时只算符合条件的文件）。</summary>
        public Func<SpaceNode, long> SizeOf
        {
            get => (Func<SpaceNode, long>)GetValue(SizeOfProperty);
            set => SetValue(SizeOfProperty, value);
        }

        public static readonly DependencyProperty AnimationsEnabledProperty = DependencyProperty.Register(
            nameof(AnimationsEnabled), typeof(bool), typeof(SpaceTreemap), new PropertyMetadata(true));

        public bool AnimationsEnabled
        {
            get => (bool)GetValue(AnimationsEnabledProperty);
            set => SetValue(AnimationsEnabledProperty, value);
        }

        public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
            nameof(OpenCommand), typeof(ICommand), typeof(SpaceTreemap));

        /// <summary>双击方块 / Enter 时执行，参数是那个节点。</summary>
        public ICommand OpenCommand
        {
            get => (ICommand)GetValue(OpenCommandProperty);
            set => SetValue(OpenCommandProperty, value);
        }

        private long SizeFor(SpaceNode node) => SizeOf?.Invoke(node) ?? node.Size;

        // ---- 布局 ----

        private void EnsureLayout()
        {
            var key = SizeOf;
            if (_laidOutFolder == Folder && _laidOutFor == RenderSize && _laidOutRevision == Revision && Equals(_laidOutKey, key)
                && _laidOutDepth == Depth)
                return;
            _laidOutFolder = Folder;
            _laidOutFor = RenderSize;
            _laidOutRevision = Revision;
            _laidOutKey = key;
            _laidOutDepth = Depth;
            _hover = null;
            _tiles = Folder == null || RenderSize.Width < 1 || RenderSize.Height < 1
                ? new List<MapTile>()
                : TreemapLayout.Layout(Folder, new MapRect(0, 0, RenderSize.Width, RenderSize.Height), Math.Max(1, Depth), 20, 3, SizeFor);
        }

        /// <summary>鼠标位置上最深的方块对应的节点。</summary>
        public SpaceNode NodeAt(Point p) => HitTile(p)?.Node;

        /// <summary>选中方块的位置（键盘打开右键菜单时用）。</summary>
        public Point? SelectedCenter()
        {
            EnsureLayout();
            var tile = _tiles.LastOrDefault(t => t.Node == Selected);
            if (tile == null)
                return null;
            return new Point(tile.Rect.X + Math.Min(tile.Rect.Width / 2, 40), tile.Rect.Y + Math.Min(tile.Rect.Height / 2, 24));
        }

        // ---- 绘制 ----

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(PaperBrush, null, new Rect(RenderSize));
            EnsureLayout();
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            MapTile selected = null;
            foreach (var tile in _tiles)
            {
                var r = ToRect(tile.Rect);
                dc.DrawRectangle(Freeze(new SolidColorBrush(Fill(tile))), GapPen, r);
                DrawLabel(dc, tile, r, dpi);
                if (Selected != null && tile.Node == Selected)
                    selected = tile;
            }
            if (_hover != null && _hover != selected)
                dc.DrawRectangle(null, HoverPen, Inset(ToRect(_hover.Rect), 1));
            if (selected != null)
            {
                var r = Inset(ToRect(selected.Rect), 1.5);
                dc.DrawRectangle(null, SelectHalo, r);
                dc.DrawRectangle(null, SelectPen, r);
            }
            else if (IsKeyboardFocused && _tiles.Count > 0)
            {
                // 有键盘焦点但还没选中：外框提示可以用方向键
                dc.DrawRectangle(null, SelectPen, Inset(new Rect(RenderSize), 1.5));
            }
        }

        private Color Fill(MapTile tile)
        {
            var color = SpacePalette.For(tile.Node, tile.Branch, ColorByType);
            return Blend(color, Paper, Mix(tile));
        }

        /// <summary>和纸色的混合比例：内层、文件稍浅（封顶 18%，白字仍有 4.5:1 以上），“小文件”合计明显浅（改用深色字）。</summary>
        private static double Mix(MapTile tile)
        {
            if (tile.Node.IsSmallFiles)
                return 0.5;
            return Math.Min(0.18, tile.Depth * 0.09 + (tile.Node.IsDirectory ? 0 : 0.05));
        }

        private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        private void DrawLabel(DrawingContext dc, MapTile tile, Rect r, double dpi)
        {
            // 方块够大才写字：文件夹写在顶部标题条，其他写在左上角
            if (r.Width < 56 || r.Height < 20)
                return;
            var ink = tile.Node.IsSmallFiles ? InkBrush : Brushes.White;
            var hasInner = tile.Node.HasChildren && !tile.Node.IsLink && tile.Depth + 1 < Math.Max(1, Depth) && r.Width >= 60 && r.Height >= 50;
            var label = tile.Node.IsLink ? tile.Node.Name + "（链接）" : tile.Node.Name;
            var name = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                tile.Depth == 0 ? LabelBold : LabelFace, 12, ink, dpi)
            {
                MaxTextWidth = Math.Max(1, r.Width - 10),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(name, new Point(r.X + 5, r.Y + 3));

            var sizeText = ScanResult.FormatBytes(SizeFor(tile.Node));
            if (hasInner)
            {
                // 有内层方块的文件夹：大小写在标题条右侧
                var size = new FormattedText(sizeText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelFace, 12, ink, dpi);
                if (size.Width + name.Width + 24 < r.Width)
                    dc.DrawText(size, new Point(r.Right - size.Width - 6, r.Y + 3));
            }
            else if (r.Height >= 40 && r.Width >= 64)
            {
                var size = new FormattedText(sizeText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelFace, 12, ink, dpi)
                {
                    MaxTextWidth = Math.Max(1, r.Width - 10),
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                };
                dc.DrawText(size, new Point(r.X + 5, r.Y + 20));
            }
        }

        private static Rect ToRect(MapRect r) => new Rect(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));

        private static Rect Inset(Rect r, double by) =>
            r.Width > by * 2 && r.Height > by * 2 ? new Rect(r.X + by, r.Y + by, r.Width - by * 2, r.Height - by * 2) : r;

        private MapTile HitTile(Point p)
        {
            EnsureLayout();
            MapTile hit = null;
            foreach (var tile in _tiles)
            {
                if (tile.Rect.Contains(p.X, p.Y) && (hit == null || tile.Depth >= hit.Depth))
                    hit = tile;
            }
            return hit;
        }

        // ---- 缩放过渡 ----

        private void OnFolderChanged(SpaceNode old, SpaceNode now)
        {
            if (old == null || now == null || old == now || !AnimationsEnabled || !SystemParameters.ClientAreaAnimation
                || RenderSize.Width < 1 || RenderSize.Height < 1)
                return;
            var width = RenderSize.Width;
            var height = RenderSize.Height;

            MapRect? from = null;
            var zoomIn = now.IsUnder(old);
            if (zoomIn)
            {
                // 进入：新内容从旧布局里那个方块的位置放大到全图
                var tiles = _laidOutFolder == old ? _tiles : new List<MapTile>();
                var tile = tiles.LastOrDefault(t => t.Node == now) ?? tiles.FirstOrDefault(t => t.Depth == 0 && now.IsUnder(t.Node));
                from = tile?.Rect;
            }
            else if (old.IsUnder(now))
            {
                // 返回：新布局里旧文件夹那块先铺满全图，再缩回原位
                EnsureLayout();
                var tile = _tiles.LastOrDefault(t => t.Node == old) ?? _tiles.FirstOrDefault(t => t.Depth == 0 && old.IsUnder(t.Node));
                from = tile?.Rect;
            }
            if (from == null || from.Value.Width < 1 || from.Value.Height < 1)
                return;

            var r = from.Value;
            double sx, sy, tx, ty;
            if (zoomIn)
            {
                sx = r.Width / width;
                sy = r.Height / height;
                tx = r.X;
                ty = r.Y;
            }
            else
            {
                sx = width / r.Width;
                sy = height / r.Height;
                tx = -r.X * sx;
                ty = -r.Y * sy;
            }

            var scale = new ScaleTransform(sx, sy);
            var move = new TranslateTransform(tx, ty);
            var group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(move);
            RenderTransform = group;

            var duration = new Duration(TimeSpan.FromMilliseconds(320));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation To(double value) => new DoubleAnimation(value, duration) { EasingFunction = ease };
            var last = To(0);
            last.Completed += (_, __) => RenderTransform = Transform.Identity;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, To(1));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, To(1));
            move.BeginAnimation(TranslateTransform.XProperty, To(0));
            move.BeginAnimation(TranslateTransform.YProperty, last);
        }

        // ---- 鼠标 ----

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
            var total = Folder == null ? 0 : SizeFor(Folder);
            var share = total > 0 ? (double)SizeFor(node) / total : 0;
            var text = node.FullPath + "\n" + ScanResult.FormatBytes(SizeFor(node)) + "，占当前文件夹 " + share.ToString("P1");
            if (node.IsDirectory && !node.IsLink)
                text += "，" + node.FileCount.ToString("N0") + " 个文件\n双击进入，右键查看更多操作";
            else
                text += "\n右键查看更多操作";
            return text;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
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

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            Focus();
            var hit = HitTile(e.GetPosition(this));
            if (hit != null)
                Selected = hit.Node;
        }

        // ---- 键盘 ----

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            InvalidateVisual();
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            InvalidateVisual();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled)
                return;
            switch (e.Key)
            {
                case Key.Left:
                case Key.Right:
                case Key.Up:
                case Key.Down:
                    Move(e.Key);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    if (Selected != null && OpenCommand?.CanExecute(Selected) == true)
                        OpenCommand.Execute(Selected);
                    e.Handled = true;
                    break;
            }
        }

        /// <summary>在同一层的方块里，选中方向上最近的一块。</summary>
        private void Move(Key key)
        {
            EnsureLayout();
            var current = _tiles.LastOrDefault(t => t.Node == Selected);
            if (current == null)
            {
                Selected = _tiles.FirstOrDefault(t => t.Depth == 0)?.Node;
                return;
            }
            var cx = current.Rect.X + current.Rect.Width / 2;
            var cy = current.Rect.Y + current.Rect.Height / 2;
            MapTile best = null;
            var bestScore = double.MaxValue;
            foreach (var t in _tiles)
            {
                if (t == current || t.Depth != current.Depth)
                    continue;
                var x = t.Rect.X + t.Rect.Width / 2;
                var y = t.Rect.Y + t.Rect.Height / 2;
                double primary, secondary;
                switch (key)
                {
                    case Key.Left: primary = cx - x; secondary = Math.Abs(cy - y); break;
                    case Key.Right: primary = x - cx; secondary = Math.Abs(cy - y); break;
                    case Key.Up: primary = cy - y; secondary = Math.Abs(cx - x); break;
                    default: primary = y - cy; secondary = Math.Abs(cx - x); break;
                }
                if (primary <= 0.5)
                    continue;
                var score = primary + secondary * 2;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = t;
                }
            }
            if (best != null)
                Selected = best.Node;
        }

        private static T Freeze<T>(T freezable) where T : Freezable
        {
            freezable.Freeze();
            return freezable;
        }
    }
}
