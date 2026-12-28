using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace RDPManager.Storage;

/// <summary>
/// Encrypts data files for the current Windows user with DPAPI (CryptProtectData), the same protection Windows uses for
/// the user's own secrets. Only this Windows account can read them; on another account or PC they can't be decrypted,
/// so moving a library goes through Export and Import.
/// </summary>
public static class UserDataProtection
{
    /// <summary>Marks an encrypted file; a plain JSON file starts with '{' (or a byte-order mark).</summary>
    private static ReadOnlySpan<byte> Header => "RDPM-DPAPI1\n"u8;

    // Ties the blobs to this app: another program running as the same user can't decrypt them by accident.
    private static readonly byte[] Entropy = "RDPManager data file"u8.ToArray();

    public static bool IsProtected(ReadOnlySpan<byte> data) => data.StartsWith(Header);

    public static byte[] Protect(ReadOnlySpan<byte> plain)
    {
        var blob = Crypt(plain, protect: true);
        var result = new byte[Header.Length + blob.Length];
        Header.CopyTo(result);
        blob.CopyTo(result.AsSpan(Header.Length));
        return result;
    }

    /// <exception cref="CryptographicException">Not encrypted by this Windows user, or damaged.</exception>
    public static byte[] Unprotect(ReadOnlySpan<byte> data)
    {
        if (!IsProtected(data))
        {
            throw new CryptographicException("The file is not encrypted.");
        }

        return Crypt(data[Header.Length..], protect: false);
    }

    private static byte[] Crypt(ReadOnlySpan<byte> input, bool protect)
    {
        var inputPointer = Marshal.AllocHGlobal(Math.Max(input.Length, 1));
        var entropyPointer = Marshal.AllocHGlobal(Entropy.Length);
        var copy = input.ToArray();
        try
        {
            Marshal.Copy(copy, 0, inputPointer, copy.Length);
            Marshal.Copy(Entropy, 0, entropyPointer, Entropy.Length);
            var inBlob = new NativeMethods.DataBlob { Size = (uint)copy.Length, Data = inputPointer };
            var entropyBlob = new NativeMethods.DataBlob { Size = (uint)Entropy.Length, Data = entropyPointer };
            var ok = protect
                ? NativeMethods.CryptProtectData(ref inBlob, null, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, NativeMethods.UiForbidden, out var outBlob)
                : NativeMethods.CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, NativeMethods.UiForbidden, out outBlob);
            if (!ok)
            {
                throw new CryptographicException(Marshal.GetLastPInvokeError());
            }

            var output = new byte[outBlob.Size];
            Marshal.Copy(outBlob.Data, output, 0, output.Length);
            Marshal.Copy(new byte[output.Length], 0, outBlob.Data, output.Length); // don't leave the plain text in freed memory
            NativeMethods.LocalFree(outBlob.Data);
            return output;
        }
        finally
        {
            Array.Clear(copy);
            Marshal.Copy(copy, 0, inputPointer, copy.Length);
            Marshal.FreeHGlobal(inputPointer);
            Marshal.FreeHGlobal(entropyPointer);
        }
    }

    private static class NativeMethods
    {
        public const uint UiForbidden = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        public struct DataBlob
        {
            public uint Size;
            public IntPtr Data;
        }

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CryptProtectData(
            ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob dataOut);

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CryptUnprotectData(
            ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob dataOut);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr LocalFree(IntPtr memory);
    }
}
