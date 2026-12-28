using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RDPManager.Rdp;

/// <summary>
/// The form in which the engine takes a gateway token (GatewayEncryptedAuthCookie): UTF-16 text, encrypted with
/// CryptProtectData, as Base64. Microsoft documents only "encrypted"; tests/RDPManager.GatewayCheck proves it.
/// </summary>
internal static class GatewayCookie
{
    private const uint NoUserInterface = 0x1; // CRYPTPROTECT_UI_FORBIDDEN

    public static string Protect(string token)
    {
        var plain = Encoding.Unicode.GetBytes(token);
        var pinned = GCHandle.Alloc(plain, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = plain.Length, Data = pinned.AddrOfPinnedObject() };
            if (!CryptProtectData(ref input, null, 0, 0, 0, NoUserInterface, out var output))
            {
                throw new InvalidOperationException("Gateway token not protected", new Win32Exception(Marshal.GetLastPInvokeError()));
            }

            try
            {
                var secret = new byte[output.Size];
                Marshal.Copy(output.Data, secret, 0, secret.Length);
                return Convert.ToBase64String(secret);
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            pinned.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public nint Data;
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, string? description, nint entropy, nint reserved, nint prompt, uint flags, out Blob output);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint LocalFree(nint memory);
}
