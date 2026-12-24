using System.Runtime.InteropServices;

namespace PcAgent.App;

/// <summary>
/// DPAPI (CurrentUser) protected byte storage via crypt32.dll P/Invoke —
/// avoids the System.Security.Cryptography.ProtectedData NuGet package.
/// Used for: RSA private key, shared secret, relay device token.
/// Windows-only at runtime; compiles anywhere with EnableWindowsTargeting.
/// </summary>
public static class DpapiStore
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct,
        int dwFlags, ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct,
        int dwFlags, ref DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private const int CryptProtectUiForbidden = 0x1;

    public static byte[] Protect(byte[] plain)
    {
        var inBlob = ToBlob(plain);
        var outBlob = new DataBlob();
        try
        {
            if (!CryptProtectData(ref inBlob, "PcAgent", IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, ref outBlob))
                throw new InvalidOperationException(
                    "DPAPI protect failed, Win32 error " + Marshal.GetLastWin32Error());
            return FromBlob(outBlob);
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    public static byte[] Unprotect(byte[] protectedBytes)
    {
        var inBlob = ToBlob(protectedBytes);
        var outBlob = new DataBlob();
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, ref outBlob))
                throw new InvalidOperationException(
                    "DPAPI unprotect failed, Win32 error " + Marshal.GetLastWin32Error());
            return FromBlob(outBlob);
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static DataBlob ToBlob(byte[] data)
    {
        var ptr = Marshal.AllocHGlobal(Math.Max(1, data.Length));
        Marshal.Copy(data, 0, ptr, data.Length);
        return new DataBlob { cbData = data.Length, pbData = ptr };
    }

    private static byte[] FromBlob(DataBlob blob)
    {
        var data = new byte[blob.cbData];
        Marshal.Copy(blob.pbData, data, 0, blob.cbData);
        return data;
    }

    /// <summary>Save bytes DPAPI-protected to a file (atomic-ish replace).</summary>
    public static void SaveProtected(string path, byte[] plain)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, Protect(plain));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Load DPAPI-protected bytes; null if missing/unreadable (never throws).</summary>
    public static byte[]? LoadProtected(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return Unprotect(File.ReadAllBytes(path));
        }
        catch { return null; }
    }
}
