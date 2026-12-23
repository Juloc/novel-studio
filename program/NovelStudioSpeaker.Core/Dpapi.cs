using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NovelStudio.Speaker;

/// <summary>DPAPI of Windows: only this user can read what it locks. Windows does the cryptography.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class Dpapi : IProtector
{
    private const int NoWindow = 1;       // CRYPTPROTECT_UI_FORBIDDEN

    public byte[] Protect(byte[] plain) => Run(plain, true);
    public byte[] Unprotect(byte[] locked) => Run(locked, false);

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Length;
        public nint Data;
    }

    private static byte[] Run(byte[] input, bool protect)
    {
        var handle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var output = default(Blob);
        try
        {
            var blob = new Blob { Length = input.Length, Data = handle.AddrOfPinnedObject() };
            var ok = protect ? CryptProtectData(ref blob, null, 0, 0, 0, NoWindow, ref output) : CryptUnprotectData(ref blob, 0, 0, 0, 0, NoWindow, ref output);
            if (!ok) throw new CryptographicException(new Win32Exception().Message);
            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            handle.Free();
            if (output.Data != 0) LocalFree(output.Data);
        }
    }

    [DllImport("crypt32", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, string? description, nint entropy, nint reserved, nint prompt, int flags, ref Blob output);

    [DllImport("crypt32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, nint description, nint entropy, nint reserved, nint prompt, int flags, ref Blob output);

    [DllImport("kernel32")]
    private static extern nint LocalFree(nint memory);
}
