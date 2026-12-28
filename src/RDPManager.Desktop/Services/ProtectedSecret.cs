using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RDPManager.Desktop.Services;

/// <summary>
/// A password encrypted in memory with a key only this process has, while its session is open. Never written to disk.
/// </summary>
internal sealed class ProtectedSecret : IDisposable
{
    private const int BlockSize = 16; // CRYPTPROTECTMEMORY_BLOCK_SIZE
    private const uint SameProcess = 0;

    private readonly byte[] _data;
    private readonly int _length;
    private bool _disposed;

    public ProtectedSecret(string secret)
    {
        _length = Encoding.Unicode.GetByteCount(secret);
        _data = new byte[(_length / BlockSize + 1) * BlockSize];
        Encoding.Unicode.GetBytes(secret, _data);
        if (!CryptProtectMemory(_data, (uint)_data.Length, SameProcess))
        {
            var error = Marshal.GetLastPInvokeError();
            CryptographicOperations.ZeroMemory(_data);
            throw new Win32Exception(error);
        }
    }

    public string Reveal()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var copy = (byte[])_data.Clone();
        try
        {
            return CryptUnprotectMemory(copy, (uint)copy.Length, SameProcess)
                ? Encoding.Unicode.GetString(copy, 0, _length)
                : throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(copy);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(_data);
    }

    public override string ToString() => "***";

    [DllImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectMemory([In, Out] byte[] data, uint size, uint flags);

    [DllImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectMemory([In, Out] byte[] data, uint size, uint flags);
}
