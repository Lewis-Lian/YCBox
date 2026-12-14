using System;
using System.IO;

namespace YCBox.Core.Tests
{
    /// <summary>测试用临时目录，测试结束自动删除。</summary>
    internal sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "YCBoxTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string CreateFile(string relativePath, int size = 100, DateTime? lastWriteUtc = null)
        {
            var full = System.IO.Path.Combine(Path, relativePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
            File.WriteAllBytes(full, new byte[size]);
            if (lastWriteUtc.HasValue)
                File.SetLastWriteTimeUtc(full, lastWriteUtc.Value);
            return full;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
