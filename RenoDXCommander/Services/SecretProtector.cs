using System.Runtime.InteropServices;
using System.Text;

namespace RenoDXCommander.Services;

/// <summary>
/// Encrypts and decrypts local user secrets (such as the Nexus Mods personal API key) using
/// Windows DPAPI (<c>CryptProtectData</c> / <c>CryptUnprotectData</c>, CurrentUser scope).
/// Values are prefixed with <c>dpapi:</c> so legacy plain-text entries read cleanly and
/// upgrade to encrypted form on the next save.
/// </summary>
public static class SecretProtector
{
    public const string Prefix = "dpapi:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RHI.Secret.v1");
    private const uint CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    /// <summary>
    /// Encrypts <paramref name="plaintext"/> for the current Windows user and returns
    /// <c>dpapi:&lt;base64&gt;</c>. Returns <c>""</c> for empty input.
    /// </summary>
    public static string Protect(string? plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return "";
        if (plaintext.StartsWith(Prefix, StringComparison.Ordinal)) return plaintext;

        var raw = Encoding.UTF8.GetBytes(plaintext);
        var inHandle = GCHandle.Alloc(raw, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        var outBlob = default(DataBlob);
        try
        {
            var inBlob = new DataBlob { cbData = raw.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DataBlob { cbData = Entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            if (!CryptProtectData(ref inBlob, null, ref entBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                CrashReporter.Log($"[SecretProtector.Protect] CryptProtectData failed (Win32 {Marshal.GetLastWin32Error()})");
                return plaintext;
            }
            var encrypted = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, encrypted, 0, outBlob.cbData);
            return Prefix + Convert.ToBase64String(encrypted);
        }
        finally
        {
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            if (inHandle.IsAllocated) inHandle.Free();
            if (entHandle.IsAllocated) entHandle.Free();
        }
    }

    /// <summary>
    /// Decrypts a <c>dpapi:&lt;base64&gt;</c> value for the current Windows user.
    /// Legacy plain-text values without the prefix are returned as-is so existing installs
    /// migrate seamlessly on the next save. Returns <c>""</c> if decryption fails (e.g. file
    /// copied from another PC/user).
    /// </summary>
    public static string Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;

        byte[] encrypted;
        try { encrypted = Convert.FromBase64String(stored[Prefix.Length..]); }
        catch (FormatException)
        {
            CrashReporter.Log("[SecretProtector.Unprotect] Corrupted dpapi payload");
            return "";
        }

        var inHandle = GCHandle.Alloc(encrypted, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        var outBlob = default(DataBlob);
        try
        {
            var inBlob = new DataBlob { cbData = encrypted.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DataBlob { cbData = Entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                CrashReporter.Log($"[SecretProtector.Unprotect] CryptUnprotectData failed (Win32 {Marshal.GetLastWin32Error()}) — secret cannot be decrypted on this account");
                return "";
            }
            var plain = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, plain, 0, outBlob.cbData);
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            if (inHandle.IsAllocated) inHandle.Free();
            if (entHandle.IsAllocated) entHandle.Free();
        }
    }
}
