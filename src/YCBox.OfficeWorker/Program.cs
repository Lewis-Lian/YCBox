using System;

namespace YCBox.OfficeWorker
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args) => YCBox.Core.Pdf.OfficeWorker.RunJob(args);
    }
}
