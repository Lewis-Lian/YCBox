using System;
using System.Collections.Generic;

namespace YCBox.Core.Space
{
    public struct MapRect
    {
        public MapRect(double x, double y, double width, double height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public double X { get; }
        public double Y { get; }
        public double Width { get; }
        public double Height { get; }
        public double Area => Width * Height;
        public bool Contains(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
    }

    public sealed class MapTile
    {
        public MapTile(SpaceNode node, MapRect rect, int depth, int branch)
        {
            Node = node;
            Rect = rect;
            Depth = depth;
            Branch = branch;
        }

        public SpaceNode Node { get; }
        public MapRect Rect { get; }
        /// <summary>0 = 当前文件夹的直接子项。</summary>
        public int Depth { get; }
        /// <summary>属于当前文件夹的第几个子项（决定颜色）。</summary>
        public int Branch { get; }
    }

    /// <summary>
    /// 方块图布局（squarified treemap，Bruls、Huizing、van Wijk 2000）：面积和大小成正比，方块尽量接近正方形。
    /// </summary>
    public static class TreemapLayout
    {
        /// <summary>
        /// 布局当前文件夹：直接子项占满区域；足够大的文件夹再往里画一层（顶部留出标题条）。
        /// </summary>
        public static List<MapTile> Layout(SpaceNode folder, MapRect area, int maxDepth = 2, double headerHeight = 18, double minSize = 3,
            Func<SpaceNode, long> size = null)
        {
            size = size ?? (n => n.Size);
            var tiles = new List<MapTile>();
            if (folder?.Children == null || size(folder) <= 0)
                return tiles;
            var top = Squarify(folder.Children, area, size);
            for (var i = 0; i < top.Count; i++)
                Add(tiles, top[i].Key, top[i].Value, 0, i, maxDepth, headerHeight, minSize, size);
            return tiles;
        }

        private static void Add(List<MapTile> tiles, SpaceNode node, MapRect rect, int depth, int branch, int maxDepth, double header, double minSize,
            Func<SpaceNode, long> size)
        {
            if (rect.Width < 1 || rect.Height < 1)
                return;
            tiles.Add(new MapTile(node, rect, depth, branch));
            if (depth + 1 >= maxDepth || !node.HasChildren || node.IsLink || size(node) <= 0)
                return;
            // 太小的不再往里画，否则全是噪点
            if (rect.Width < 60 || rect.Height < header + 30)
                return;
            var inner = new MapRect(rect.X + 2, rect.Y + header, rect.Width - 4, rect.Height - header - 2);
            foreach (var pair in Squarify(node.Children, inner, size))
            {
                if (pair.Value.Width >= minSize && pair.Value.Height >= minSize)
                    Add(tiles, pair.Key, pair.Value, depth + 1, branch, maxDepth, header, minSize, size);
            }
        }

        /// <summary>把（按大小降序的）节点排进矩形。大小为 0 的跳过。</summary>
        public static List<KeyValuePair<SpaceNode, MapRect>> Squarify(IList<SpaceNode> nodes, MapRect area, Func<SpaceNode, long> size = null)
        {
            size = size ?? (n => n.Size);
            var result = new List<KeyValuePair<SpaceNode, MapRect>>();
            var items = new List<SpaceNode>();
            var sizes = new Dictionary<SpaceNode, double>();
            double total = 0;
            foreach (var n in nodes)
            {
                var s = size(n);
                if (s <= 0)
                    continue;
                items.Add(n);
                sizes[n] = s;
                total += s;
            }
            // 筛选后顺序可能变了：按筛选后的大小重新排
            items.Sort((x, y) => sizes[y].CompareTo(sizes[x]));
            if (items.Count == 0 || area.Width <= 0 || area.Height <= 0)
                return result;

            var scale = area.Area / total; // 每字节对应的面积
            var rect = area;
            var row = new List<SpaceNode>();
            double rowArea = 0;
            var i = 0;
            while (i < items.Count)
            {
                var side = Math.Min(rect.Width, rect.Height);
                var a = sizes[items[i]] * scale;
                if (row.Count == 0 || Worst(row, rowArea, side, scale, sizes) >= WorstWith(row, rowArea, a, side, scale, sizes))
                {
                    row.Add(items[i]);
                    rowArea += a;
                    i++;
                    continue;
                }
                rect = PlaceRow(row, rowArea, rect, scale, result, sizes);
                row.Clear();
                rowArea = 0;
            }
            if (row.Count > 0)
                PlaceRow(row, rowArea, rect, scale, result, sizes);
            return result;
        }

        private static double Worst(List<SpaceNode> row, double rowArea, double side, double scale, Dictionary<SpaceNode, double> sizes)
        {
            double max = 0, min = double.MaxValue;
            foreach (var n in row)
            {
                var a = sizes[n] * scale;
                max = Math.Max(max, a);
                min = Math.Min(min, a);
            }
            return Ratio(max, min, rowArea, side);
        }

        private static double WorstWith(List<SpaceNode> row, double rowArea, double extra, double side, double scale, Dictionary<SpaceNode, double> sizes)
        {
            double max = extra, min = extra;
            foreach (var n in row)
            {
                var a = sizes[n] * scale;
                max = Math.Max(max, a);
                min = Math.Min(min, a);
            }
            return Ratio(max, min, rowArea + extra, side);
        }

        private static double Ratio(double max, double min, double sum, double side)
        {
            var s2 = sum * sum;
            var w2 = side * side;
            return Math.Max(w2 * max / s2, s2 / (w2 * min));
        }

        /// <summary>沿较短边摆一行，返回剩余区域。</summary>
        private static MapRect PlaceRow(List<SpaceNode> row, double rowArea, MapRect rect, double scale, List<KeyValuePair<SpaceNode, MapRect>> result,
            Dictionary<SpaceNode, double> sizes)
        {
            if (rect.Width >= rect.Height)
            {
                // 竖着一列放在左边
                var width = rect.Height > 0 ? rowArea / rect.Height : 0;
                var y = rect.Y;
                foreach (var n in row)
                {
                    var h = width > 0 ? sizes[n] * scale / width : 0;
                    result.Add(new KeyValuePair<SpaceNode, MapRect>(n, new MapRect(rect.X, y, width, h)));
                    y += h;
                }
                return new MapRect(rect.X + width, rect.Y, Math.Max(0, rect.Width - width), rect.Height);
            }
            else
            {
                // 横着一行放在上面
                var height = rect.Width > 0 ? rowArea / rect.Width : 0;
                var x = rect.X;
                foreach (var n in row)
                {
                    var w = height > 0 ? sizes[n] * scale / height : 0;
                    result.Add(new KeyValuePair<SpaceNode, MapRect>(n, new MapRect(x, rect.Y, w, height)));
                    x += w;
                }
                return new MapRect(rect.X, rect.Y + height, rect.Width, Math.Max(0, rect.Height - height));
            }
        }
    }
}
