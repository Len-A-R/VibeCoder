using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace VibeCoder;

internal partial class ManagerPanel
{
    // Ask the shell for the registered extension icon only. Never open the actual
    // file or request a thumbnail while populating a local or network directory.
    static readonly Dictionary<string,BitmapSource> icons=new(StringComparer.OrdinalIgnoreCase);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct ShellInfo
    {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string Type;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path,uint attributes,out ShellInfo info,uint size,uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    void BriefIcon(object sender,RoutedEventArgs e)
    {
        if(sender is not ContentControl {DataContext:FileRow row} cell)return;
        if(row.Up)
        {
            cell.Content=Text("↑",14,"Muted",true);
            return;
        }
        var extension=row.Extension.Length>20?"":row.Extension;
        string key=row.Directory?"/":extension;
        if(!icons.TryGetValue(key,out var picture))
        {
            const uint icon=0x100,small=1,attributes=0x10;
            SHGetFileInfo(row.Directory?"folder":"file."+extension,row.Directory?16u:128u,
                out var info,(uint)Marshal.SizeOf<ShellInfo>(),icon|small|attributes);
            if(info.Icon==IntPtr.Zero){cell.Content=AnswerMapPane.FileIcon(row.Name,row.Directory);return;}
            try
            {
                picture=Imaging.CreateBitmapSourceFromHIcon(info.Icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                picture.Freeze();
                if(icons.Count<512)icons[key]=picture;
            }
            finally{DestroyIcon(info.Icon);}
        }
        cell.Content=new Image{Source=picture,Width=16,Height=16};
    }
}
