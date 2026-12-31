using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace PowerPad
{
    internal static class InstallerSignature
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct TrustFile
        {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)] public string Path;
            public IntPtr File, KnownSubject;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint Size;
            public IntPtr PolicyCallbackData, SipClientData;
            public uint UIChoice, RevocationChecks, UnionChoice;
            public IntPtr FileInfo;
            public uint StateAction;
            public IntPtr StateData, UrlReference;
            public uint ProvFlags, UIContext;
            public IntPtr SignatureSettings;
        }
        [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true)]
        private static extern int WinVerifyTrust(IntPtr window, [In] ref Guid action, [In, Out] ref TrustData data);
        public static void VerifyAuthenticode(string path)
        {
            var file = new TrustFile { Size = (uint)Marshal.SizeOf(typeof(TrustFile)), Path = path };
            IntPtr pointer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(TrustFile)));
            Marshal.StructureToPtr(file, pointer, false);
            var data = new TrustData
            {
                Size = (uint)Marshal.SizeOf(typeof(TrustData)), UIChoice = 2, RevocationChecks = 1,
                UnionChoice = 1, FileInfo = pointer, StateAction = 1, ProvFlags = 0x80
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            try
            {
                // Windows Authenticode validates file hash, trusted chain and revocation policy.
                int result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                if (result != 0) throw new InvalidOperationException("Windows could not validate the HidHide installer signature (0x" + result.ToString("X8") + "). Nothing was executed.");
                using (var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                {
                    var publisher = certificate.GetNameInfo(X509NameType.SimpleName, false);
                    if (!DriverSetupPolicy.ExpectedPublisher(publisher))
                        throw new InvalidOperationException("The installer publisher was not Nefarius Software Solutions. Nothing was executed.");
                }
            }
            finally
            {
                data.StateAction = 2;
                WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                Marshal.DestroyStructure(pointer, typeof(TrustFile));
                Marshal.FreeHGlobal(pointer);
            }
        }

    }
}
