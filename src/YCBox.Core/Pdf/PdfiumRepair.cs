using System;
using System.IO;
using System.Runtime.InteropServices;

namespace YCBox.Core.Pdf
{
    /// <summary>
    /// 用 PDFium 把 PDF 重新存一份：PDFium 打开时会修复不规范的目录表（xref），另存时去掉权限密码（禁止编辑、禁止复制那种）。
    /// 文字、图片、矢量都原样保留。需要打开密码的文件仍然打不开。
    /// </summary>
    internal static class PdfiumRepair
    {
        private static readonly object Lock = new object();

        /// <summary>返回重新存好的 PDF 内容。</summary>
        public static byte[] Rewrite(string path)
        {
            // 先用 PdfiumViewer 打开一次：载入 pdfium.dll、初始化库，打开失败时给出密码 / 损坏的说明
            using (PdfTools.OpenRender(path))
            {
            }

            var data = File.ReadAllBytes(path);
            lock (Lock)
            {
                var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
                var doc = IntPtr.Zero;
                try
                {
                    doc = NativeMethods.FPDF_LoadMemDocument(pinned.AddrOfPinnedObject(), data.Length, null);
                    if (doc == IntPtr.Zero)
                        throw new PdfToolException(Path.GetFileName(path) + " 无法读取，文件可能已损坏。");

                    using (var output = new MemoryStream())
                    {
                        NativeMethods.WriteBlock write = (self, block, size) =>
                        {
                            var buffer = new byte[size];
                            Marshal.Copy(block, buffer, 0, (int)size);
                            output.Write(buffer, 0, buffer.Length);
                            return 1;
                        };
                        var writer = new NativeMethods.FPDF_FILEWRITE { version = 1, WriteBlock = Marshal.GetFunctionPointerForDelegate(write) };
                        // FPDF_REMOVE_SECURITY = 3：完整重写并去掉加密
                        var ok = NativeMethods.FPDF_SaveAsCopy(doc, ref writer, 3);
                        GC.KeepAlive(write);
                        if (!ok || output.Length == 0)
                            throw new PdfToolException(Path.GetFileName(path) + " 无法读取，文件可能已损坏。");
                        return output.ToArray();
                    }
                }
                finally
                {
                    if (doc != IntPtr.Zero)
                        NativeMethods.FPDF_CloseDocument(doc);
                    pinned.Free();
                }
            }
        }

        private static class NativeMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            public delegate int WriteBlock(IntPtr self, IntPtr data, uint size);

            [StructLayout(LayoutKind.Sequential)]
            public struct FPDF_FILEWRITE
            {
                public int version;
                public IntPtr WriteBlock;
            }

            [DllImport("pdfium.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
            public static extern IntPtr FPDF_LoadMemDocument(IntPtr data, int size, string password);

            [DllImport("pdfium.dll", CallingConvention = CallingConvention.StdCall)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool FPDF_SaveAsCopy(IntPtr document, ref FPDF_FILEWRITE fileWrite, uint flags);

            [DllImport("pdfium.dll", CallingConvention = CallingConvention.StdCall)]
            public static extern void FPDF_CloseDocument(IntPtr document);
        }
    }
}
