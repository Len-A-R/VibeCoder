using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VibeCoder;

internal static class RecycleFiles
{
    internal static bool Supported(FileRow row)
    {
        if(!row.CanChange||row.Location.Network)return false;
        if(!OperatingSystem.IsWindows())return OperatingSystem.IsMacOS()?File.Exists("/usr/bin/trash"):File.Exists("/usr/bin/gio");
        return new DriveInfo(Path.GetPathRoot(row.Location.Path)!).DriveType==DriveType.Fixed;
    }
    internal const string Unavailable="Для этого расположения корзина недоступна. Для безвозвратного удаления используйте Shift+Del.";

    internal static async Task Send(FileRow[] items,CancellationToken cancel,Action<FileRow> done)
    {
        if(items.Any(r=>!Supported(r)))throw new IOException(Unavailable);
        if(OperatingSystem.IsWindows())
        {
            var completed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread=new Thread(()=>{
                try
                {
                    foreach(var row in items)
                    {
                        cancel.ThrowIfCancellationRequested();
                        RecycleWindows(row.Location.Path);done(row);
                    }
                    completed.SetResult();
                }
                catch(OperationCanceledException){completed.SetCanceled(cancel);}
                catch(Exception ex){completed.SetException(ex);}
            }){IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            await completed.Task;
            return;
        }
        foreach(var row in items)
        {
            cancel.ThrowIfCancellationRequested();
            var mac=OperatingSystem.IsMacOS();
            var info=new ProcessStartInfo(mac?"/usr/bin/trash":"/usr/bin/gio"){UseShellExecute=false,CreateNoWindow=true};
            if(!mac)info.ArgumentList.Add("trash");
            info.ArgumentList.Add(row.Location.Path);
            using var tool=Process.Start(info)??throw new IOException(Unavailable);
            await tool.WaitForExitAsync();
            if(tool.ExitCode!=0)throw new IOException("Не удалось переместить в корзину: "+row.Name);
            done(row);
        }
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string path,IntPtr context,in Guid iid,out IntPtr item);

    // IFileOperation vtable order, including unused slots.
    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise();void Unadvise();void SetOperationFlags(uint flags);
        void SetProgressMessage();void SetProgressDialog();void SetProperties();void SetOwnerWindow();
        void ApplyPropertiesToItem();void ApplyPropertiesToItems();void RenameItem();void RenameItems();
        void MoveItem();void MoveItems();void CopyItem();void CopyItems();
        void DeleteItem(IntPtr item,IntPtr sink);
        void DeleteItems();void NewItem();
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
    }

    static void RecycleWindows(string path)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
        const uint recycle=0x80000,undo=0x40,silent=4,noConfirmation=0x10,warnOnPermanent=0x4000,noErrorUI=0x400;
        var operation=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new("3AD05575-8857-4850-9277-11B85BDB8E09"),true)!)!;
        IntPtr item=IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(path,IntPtr.Zero,new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),out item);
            operation.SetOperationFlags(recycle|undo|silent|noConfirmation|warnOnPermanent|noErrorUI);
            operation.DeleteItem(item,IntPtr.Zero);
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            if(aborted||Path.Exists(path))throw new IOException("Не удалось переместить в корзину: "+path);
        }
        finally
        {
            if(item!=IntPtr.Zero)Marshal.Release(item);
            Marshal.FinalReleaseComObject(operation);
        }
    }
}
