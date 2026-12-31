using System;

namespace YCBox.OfficeWorker
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args) => args.Length > 0 && args[0] == YCBox.Core.Pdf.PdfWorker.Verb
            ? YCBox.Core.Pdf.PdfWorker.RunJob(args)
            : YCBox.Core.Pdf.OfficeWorker.RunJob(args);
    }
}
