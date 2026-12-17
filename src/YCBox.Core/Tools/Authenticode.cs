using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace YCBox.Core.Tools
{
    /// <summary>
    /// 检查 exe 的数字签名：先用 WinVerifyTrust 确认签名有效、证书链可信、文件没被改过，
    /// 再看签名者的名字是不是这个工具的开发者。
    /// </summary>
    public static class Authenticode
    {
        /// <summary>签名有效且签名者是 expectedSigner 时返回 null，否则返回原因。</summary>
        public static string Check(string path, string expectedSigner)
        {
            var trust = Verify(path);
            if (trust != 0)
                return trust == TrustENoSignature || trust == TrustESubjectFormUnknown
                    ? "没有数字签名"
                    : "数字签名无效（" + new Win32Exception(trust).Message.Trim() + "，代码 0x" + trust.ToString("X8") + "）";

            string signer;
            try
            {
                using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                    signer = cert.GetNameInfo(X509NameType.SimpleName, false);
            }
            catch (Exception ex)
            {
                return "读不到签名者（" + ex.Message + "）";
            }
            return SignerMatches(signer, expectedSigner) ? null : "签名者是“" + signer + "”，不是 " + expectedSigner;
        }

        internal static bool SignerMatches(string signer, string expected) =>
            !string.IsNullOrWhiteSpace(signer) && !string.IsNullOrWhiteSpace(expected) &&
            string.Equals(signer.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);

        private const int TrustENoSignature = unchecked((int)0x800B0100);
        private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);

        private static int Verify(string path)
        {
            var file = new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf(typeof(WinTrustFileInfo)),
                pcwszFilePath = path,
            };
            var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WinTrustFileInfo)));
            try
            {
                Marshal.StructureToPtr(file, filePtr, false);
                var data = new WinTrustData
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WinTrustData)),
                    dwUIChoice = 2,              // WTD_UI_NONE
                    fdwRevocationChecks = 0,     // WTD_REVOKE_NONE：离线也能验证
                    dwUnionChoice = 1,           // WTD_CHOICE_FILE
                    pFile = filePtr,
                    dwStateAction = 1,           // WTD_STATEACTION_VERIFY
                    dwProvFlags = 0x00001000,    // WTD_CACHE_ONLY_URL_RETRIEVAL：不为吊销列表联网
                };
                var action = GenericVerifyV2;
                var result = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
                data.dwStateAction = 2;          // WTD_STATEACTION_CLOSE
                WinVerifyTrust(IntPtr.Zero, ref action, ref data);
                return result;
            }
            finally
            {
                Marshal.DestroyStructure(filePtr, typeof(WinTrustFileInfo));
                Marshal.FreeHGlobal(filePtr);
            }
        }

        private static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustFileInfo
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustData
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WinTrustData pWVTData);
    }
}
