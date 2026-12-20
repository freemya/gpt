using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace GptLocal.Desktop;

internal static class CredentialStore
{
    private const uint Generic = 1;
    private const uint PersistLocalMachine = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName = "";
        public string Comment = "";
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public nint CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public nint Attributes;
        public string TargetAlias = "";
        public string UserName = "";
    }

    [DllImport("Advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(NativeCredential credential, uint flags);
    [DllImport("Advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out nint credential);
    [DllImport("Advapi32.dll", SetLastError = true)]
    private static extern void CredFree(nint buffer);

    public static void Write(string target, string secret)
    {
        var bytes = System.Text.Encoding.Unicode.GetBytes(secret);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var item = new NativeCredential
            {
                Type = Generic, TargetName = target, UserName = Environment.UserName,
                CredentialBlob = blob, CredentialBlobSize = (uint)bytes.Length,
                Persist = PersistLocalMachine
            };
            if (!CredWrite(item, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Marshal.FreeHGlobal(blob);
        }
    }

    public static string? Read(string target)
    {
        if (!CredRead(target, Generic, 0, out var pointer))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == 1168) return null;
            throw new Win32Exception(error);
        }
        try
        {
            var item = Marshal.PtrToStructure<NativeCredential>(pointer);
            if (item.CredentialBlob == 0 || item.CredentialBlobSize == 0) return null;
            var bytes = new byte[checked((int)item.CredentialBlobSize)];
            Marshal.Copy(item.CredentialBlob, bytes, 0, bytes.Length);
            return System.Text.Encoding.Unicode.GetString(bytes).TrimEnd('\0');
        }
        finally { CredFree(pointer); }
    }
}
