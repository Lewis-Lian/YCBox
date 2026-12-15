using System.Collections.Generic;

namespace YCBox.Core.Space
{
    public enum SpaceFileKind
    {
        Folder,
        Media,
        Image,
        Archive,
        System,
        Program,
        Document,
        Other,
    }

    /// <summary>按扩展名把文件分成几大类（“按文件类型配色”用）。</summary>
    public static class SpaceFileTypes
    {
        private static readonly Dictionary<string, SpaceFileKind> Map = new Dictionary<string, SpaceFileKind>();

        static SpaceFileTypes()
        {
            Add(SpaceFileKind.Media, ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".rmvb", ".ts", ".m4v", ".webm",
                ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".wma", ".ape");
            Add(SpaceFileKind.Image, ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".raw", ".psd", ".svg", ".ico");
            Add(SpaceFileKind.Archive, ".zip", ".7z", ".rar", ".iso", ".gz", ".tar", ".xz", ".bz2", ".cab", ".wim", ".esd", ".vhd", ".vhdx", ".img");
            Add(SpaceFileKind.System, ".sys", ".dll", ".mui", ".cat", ".manifest", ".etl", ".evtx", ".log", ".dat", ".db", ".tmp");
            Add(SpaceFileKind.Program, ".exe", ".msi", ".msp", ".appx", ".msix", ".apk", ".jar", ".bat", ".cmd", ".ps1");
            Add(SpaceFileKind.Document, ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".csv",
                ".wps", ".et", ".dps", ".epub", ".chm");
        }

        private static void Add(SpaceFileKind kind, params string[] extensions)
        {
            foreach (var e in extensions)
                Map[e] = kind;
        }

        public static SpaceFileKind Kind(SpaceNode node)
        {
            if (node.IsDirectory)
                return SpaceFileKind.Folder;
            if (node.IsSmallFiles)
                return SpaceFileKind.Other;
            return Map.TryGetValue(node.Extension, out var kind) ? kind : SpaceFileKind.Other;
        }

        public static string Label(SpaceFileKind kind)
        {
            switch (kind)
            {
                case SpaceFileKind.Folder: return "文件夹";
                case SpaceFileKind.Media: return "视频音频";
                case SpaceFileKind.Image: return "图片";
                case SpaceFileKind.Archive: return "压缩包与镜像";
                case SpaceFileKind.System: return "系统与日志";
                case SpaceFileKind.Program: return "程序与安装包";
                case SpaceFileKind.Document: return "文档";
                default: return "其他";
            }
        }
    }
}
