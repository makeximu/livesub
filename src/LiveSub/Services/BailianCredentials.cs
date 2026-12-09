using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LiveSub.Services;

// 通用凭据仅对当前 Windows 用户持久化，配置文件只保存地域和空间。
internal static class BailianCredentials
{
    private const string Target = "LiveSub/Bailian";
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string TargetName;
        public IntPtr Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes, TargetAlias, UserName;
    }

    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential credential, uint flags);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr result);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);
    [DllImport("advapi32")]
    private static extern void CredFree(IntPtr credential);

    public static string? Read()
    {
        if (!CredReadW(Target, 1, 0, out var ptr))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == 1168) return null;
            throw new Win32Exception(error);
        }
        try
        {
            var value = Marshal.PtrToStructure<Credential>(ptr);
            return Marshal.PtrToStringUni(value.Blob, (int)value.BlobSize / 2);
        }
        finally { CredFree(ptr); }
    }

    public static void Save(string key)
    {
        if (key.Any(char.IsWhiteSpace) || key.Any(char.IsControl)) throw new ArgumentException("API Key 含有空格或控制字符");
        var ptr = Marshal.StringToCoTaskMemUni(key);
        try
        {
            var value = new Credential { Type = 1, TargetName = Target, Persist = 2, Blob = ptr, BlobSize = (uint)key.Length * 2 };
            if (!CredWriteW(ref value, 0)) throw new Win32Exception();
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(ptr); }
    }

    public static void Clear()
    {
        if (!CredDeleteW(Target, 1, 0) && Marshal.GetLastWin32Error() != 1168) throw new Win32Exception();
    }
}
