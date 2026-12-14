using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace YCBox.Core.Engine
{
    public static class ProcessChecker
    {
        /// <summary>返回正在运行的进程名（去掉 .exe），用于清理前提示用户关闭软件。</summary>
        public static IReadOnlyList<string> FindRunning(IEnumerable<string> processNames)
        {
            var running = new List<string>();
            var names = (processNames ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => Path.GetFileNameWithoutExtension(n.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var name in names)
            {
                Process[] processes;
                try
                {
                    processes = Process.GetProcessesByName(name);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }

                if (processes.Length > 0)
                    running.Add(name);
                foreach (var p in processes)
                    p.Dispose();
            }

            return running;
        }
    }
}
