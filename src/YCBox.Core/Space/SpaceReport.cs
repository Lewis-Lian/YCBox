using System;
using System.Globalization;
using System.IO;

namespace YCBox.Core.Space
{
    /// <summary>导出 CSV 报告（Excel 可直接打开）。</summary>
    public static class SpaceReport
    {
        public static int WriteCsv(TextWriter writer, SpaceNode root, SpaceFilter filter)
        {
            var sizes = new SpaceSizes(filter);
            writer.WriteLine("路径,大小（字节）,文件数,类型,修改时间,标记");
            var rows = 0;
            foreach (var node in root.Descendants())
            {
                if (!sizes.Visible(node))
                    continue;
                var kind = node.IsSmallFiles ? "小文件合计" : node.IsLink ? "目录链接" : node.IsDirectory ? "目录" : "文件";
                writer.Write(Csv(node.FullPath));
                writer.Write(',');
                writer.Write(sizes.Of(node).ToString(CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.Write(node.FileCount.ToString(CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.Write(kind);
                writer.Write(',');
                writer.Write(node.Modified == DateTime.MinValue ? "" : node.Modified.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.WriteLine(node.Tag > 0 && node.Tag <= 4 ? SpaceFilter.TagLabels[node.Tag] : "");
                rows++;
            }
            return rows;
        }

        private static string Csv(string value)
        {
            if (value == null)
                return "";
            return value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }
    }
}
