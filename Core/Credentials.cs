using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace VibeCoder;

// Per-user Windows generic credentials. Bind Jira credentials to the server and account.
public static class Credentials
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Credential
    {
        public uint Flags, Type;
        public string Target, Comment;
        public long Written;
        public uint Size;
        public IntPtr Blob;
        public uint Persist, Count;
        public IntPtr Attributes;
        public string Alias, User;
    }
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError=true)]
    static extern bool CredRead(string target, uint type, uint flags, out IntPtr ptr);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError=true)]
    static extern bool CredWrite(ref Credential credential, uint flags);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError=true)]
    static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32")] static extern void CredFree(IntPtr ptr);
    public static string JiraKey(Preferences p)=>"Jira/"+p.Jira.TrimEnd('/')+"/"+p.JiraAuth+"/"+p.User;
    public static string Read(string key)
    {
        if(!CredRead("VibeCoder/"+key,1,0,out var ptr))return "";
        try
        {
            var c=Marshal.PtrToStructure<Credential>(ptr);
            return Marshal.PtrToStringUni(c.Blob,(int)c.Size/2) ?? "";
        }
        finally { CredFree(ptr); }
    }
    public static void Set(string key, string value)
    {
        var target="VibeCoder/"+key;
        if(value.Length==0)
        {
            if(!CredDelete(target,1,0) && Marshal.GetLastWin32Error()!=1168)throw new Win32Exception();
            return;
        }
        var c=new Credential { Type=1,Target=target,Persist=2,User="VibeCoder",
            Size=(uint)Encoding.Unicode.GetByteCount(value),Blob=Marshal.StringToCoTaskMemUni(value)};
        try { if(!CredWrite(ref c,0))throw new Win32Exception(); }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(c.Blob); }
    }
}
