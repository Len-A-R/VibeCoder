using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing=System.Drawing;

namespace VibeCoder;

internal static partial class SelfTest
{
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern nint ReadWindowIcon(nint window,uint message,nint kind,nint dpi);

    static async Task RibbonChecks(MainWindow w)
    {
        void Verify(Drawing.Icon icon,bool light,string name)
        {
            using var image=icon.ToBitmap();
            image.Save(Path.Combine(Out,"ribbon-"+name+".png"),Drawing.Imaging.ImageFormat.Png);
            int visible=0,wrong=0;
            for(int y=0;y<image.Height;y++)
            for(int x=0;x<image.Width;x++)
            {
                var pixel=image.GetPixel(x,y);
                if(pixel.A<96)continue;
                visible++;
                if(light?Math.Max(pixel.R,Math.Max(pixel.G,pixel.B))>10:Math.Min(pixel.R,Math.Min(pixel.G,pixel.B))<245)wrong++;
            }
            Check(visible>image.Width*image.Height*.07&&visible<image.Width*image.Height*.4&&wrong==0&&
                image.GetPixel(0,0).A==0&&image.GetPixel(image.Width/2,image.Height/4).A<20,
                $"monochrome ribbon on transparent background {name} ({image.Width} px)");
        }
        foreach(int size in new[]{16,20,24,32,40,48,64,96,128,256})
        {
            using var file=Drawing.Icon.ExtractIcon(Environment.ProcessPath!,0,size)??throw new IOException("Missing EXE icon");
            Verify(file,false,"exe-"+size);
        }
        bool initial=w.LightShell;
        foreach(bool light in new[]{initial,!initial})
        {
            w.UpdateRibbonIcon(light);
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            foreach(int kind in new[]{0,1})
            {
                var handle=ReadWindowIcon(new WindowInteropHelper(w).Handle,0x007F,kind,0);
                if(handle==0)throw new IOException("Window did not supply an icon");
                using var icon=Drawing.Icon.FromHandle(handle);
                Verify(icon,light,$"window-{(light?"black":"white")}-{kind}");
            }
            w.Pref.Dark=!light;w.ApplyTheme();
            await Capture(w,light?"ribbon-light":"ribbon-dark");
        }
        w.UpdateRibbonIcon(initial);
    }
}
