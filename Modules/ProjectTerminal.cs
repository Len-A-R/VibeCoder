using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;

namespace VibeCoder;

// ConPTY uses synchronous pipes. Keep draining output while ClosePseudoConsole runs.
internal sealed class ProjectTerminal : IDisposable
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup
    {
        public int Size;
        public IntPtr Reserved,Desktop,Title;
        public int X,Y,Width,Height,CharsX,CharsY,Attributes,Flags;
        public short Show,ReservedSize;
        public IntPtr Reserved2,Input,Output,Error,List;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo {public IntPtr Process,Thread;public int Id,ThreadId;}
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool CreatePipe(out SafeFileHandle read,out SafeFileHandle write,IntPtr security,int size);
    [DllImport("kernel32.dll")]
    static extern int CreatePseudoConsole(int size,SafeFileHandle read,SafeFileHandle write,int flags,out IntPtr console);
    [DllImport("kernel32.dll")]
    static extern int ResizePseudoConsole(IntPtr console,int size);
    [DllImport("kernel32.dll")]
    static extern void ClosePseudoConsole(IntPtr console);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,int flags,ref nuint size);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool UpdateProcThreadAttribute(IntPtr list,int flags,nuint key,IntPtr value,nuint size,IntPtr prev,IntPtr result);
    [DllImport("kernel32.dll")]
    static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string application,StringBuilder command,IntPtr processAttributes,IntPtr threadAttributes,
        bool inherit,int flags,IntPtr environment,string folder,ref Startup startup,out ProcessInfo process);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    readonly Channel<string> input=Channel.CreateUnbounded<string>(new(){SingleReader=true});
    readonly FileStream writer,reader;
    readonly Process shell;
    readonly object gate=new();
    IntPtr console;
    internal bool Running=>console!=IntPtr.Zero;
    internal int ProcessId=>shell.Id;
    internal event Action<string>? Output;
    internal event Action? Exited;
    static int Size(int cols,int rows)=>Math.Clamp(cols,2,500)|(Math.Clamp(rows,1,300)<<16);

    internal ProjectTerminal(string folder,int cols,int rows)
    {
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException(folder);
        if(!CreatePipe(out var inputRead,out var inputWrite,IntPtr.Zero,0))throw new Win32Exception();
        using(inputRead)
        {
            if(!CreatePipe(out var outputRead,out var outputWrite,IntPtr.Zero,0)){inputWrite.Dispose();throw new Win32Exception();}
            using(outputWrite)
            {
                try
                {
                    Marshal.ThrowExceptionForHR(CreatePseudoConsole(Size(cols,rows),inputRead,outputWrite,0,out console));
                    writer=new FileStream(inputWrite,FileAccess.Write,4096,false);
                    reader=new FileStream(outputRead,FileAccess.Read,8192,false);
                    shell=StartShell(folder,console);
                }
                catch
                {
                    inputWrite.Dispose();outputRead.Dispose();
                    if(console!=IntPtr.Zero)ClosePseudoConsole(console);
                    throw;
                }
            }
        }
    }

    static Process StartShell(string folder,IntPtr handle)
    {
        var exe=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        var command=new StringBuilder("\""+exe+"\" -NoLogo -NoProfile");
        nuint bytes=0;
        InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref bytes);
        var startup=new Startup{Size=Marshal.SizeOf<Startup>(),List=Marshal.AllocHGlobal((int)bytes)};
        bool initialized=false;
        try
        {
            initialized=InitializeProcThreadAttributeList(startup.List,1,0,ref bytes);
            if(!initialized||!UpdateProcThreadAttribute(startup.List,0,0x00020016,handle,(nuint)IntPtr.Size,IntPtr.Zero,IntPtr.Zero))
                throw new Win32Exception();
            if(!CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,false,0x00080000,IntPtr.Zero,folder,ref startup,out var process))
                throw new Win32Exception();
            try{return Process.GetProcessById(process.Id);}
            finally{CloseHandle(process.Thread);CloseHandle(process.Process);}
        }
        finally
        {
            if(initialized)DeleteProcThreadAttributeList(startup.List);
            Marshal.FreeHGlobal(startup.List);
        }
    }

    internal void Pump()
    {
        _=Task.Run(()=>{
            try
            {
                using var output=new StreamReader(reader,new UTF8Encoding(false),false,8192);
                var buffer=new char[8192];
                int n;
                while((n=output.Read(buffer,0,buffer.Length))>0)
                    Output?.Invoke(new string(buffer,0,n));
            }
            catch(IOException){}
        });
        _=Task.Run(async ()=>{
            try
            {
                await foreach(var text in input.Reader.ReadAllAsync())
                {
                    writer.Write(Encoding.UTF8.GetBytes(text));writer.Flush();
                }
            }
            catch(IOException){}
            finally{writer.Dispose();}
        });
        _=Task.Run(async ()=>{
            try{await shell.WaitForExitAsync();}
            finally{Dispose();shell.Dispose();Exited?.Invoke();}
        });
    }

    internal void Send(string value)=>input.Writer.TryWrite(value);
    internal void Resize(int cols,int rows)
    {
        lock(gate)if(console!=IntPtr.Zero)ResizePseudoConsole(console,Size(cols,rows));
    }

    public void Dispose()
    {
        IntPtr handle;
        lock(gate){handle=console;console=IntPtr.Zero;}
        if(handle==IntPtr.Zero)return;
        input.Writer.TryComplete();
        _=Task.Run(()=>ClosePseudoConsole(handle));
    }
}
