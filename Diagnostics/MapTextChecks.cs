using System.Windows.Media.Imaging;

namespace VibeCoder;

internal static partial class SelfTest
{
    static void MapTextChecks()
    {
        const string answer="""
            **Проверка** граничных значений для `Sum >= 1000`.

            | Сумма, ₽ | Было | Стало | По требованиям |
            |---:|---|---|---|
            | 999,99 | платная | платная | платная |
            | **1000** | **платная** | **бесплатная** | **бесплатная** |
            | 1000,01 | бесплатная | бесплатная | бесплатная |

            Все результаты совпали с требованиями.
            """;
        var map=AnswerMap.Project("Проверка",[],[]);
        var state=map.Apply(map.Initial(),new("style",0,Style:new(answer)));
        var scene=new AnswerMapScene(map,state,false,_=>throw new NotSupportedException());
        var host=new Canvas{Width=840,Height=510,UseLayoutRounding=false};
        // A split pane can start between physical pixels, even at 100% DPI.
        var view=new AnswerMapCanvas(scene,()=>false){Width=836.25,Height=506.5};
        host.Children.Add(view);
        foreach(var scale in new[]{1.0,1.25,1.5,2.0})
        {
            var dpi=new DpiScale(scale,scale);
            VisualTreeHelper.SetRootDpi(host,dpi);
            view.RenderTransform=new TranslateTransform(.38/scale,.41/scale);
            var size=new Size(host.Width,host.Height);
            host.Measure(size);host.Arrange(new Rect(size));host.UpdateLayout();
            scene.ClearSelection();
            foreach(int percent in new[]{85,100,115,150})
            {
                bool painted=false;scene.Painted=id=>painted|=id==0;
                scene.Travel(new(0,0,percent/100f),animate:false);
                host.UpdateLayout();
                var frame=new RenderTargetBitmap((int)Math.Ceiling(host.Width*dpi.DpiScaleX),
                    (int)Math.Ceiling(host.Height*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
                frame.Render(host);
                var source=(BitmapSource)VisualTreeHelper.GetDrawing(view)!.Children.OfType<ImageDrawing>().Single().ImageSource;
                var rect=new Int32Rect(2,2,source.PixelWidth-4,source.PixelHeight-4);
                var original=new int[rect.Width*rect.Height];var result=new int[original.Length];
                source.CopyPixels(rect,original,rect.Width*4,0);frame.CopyPixels(rect,result,rect.Width*4,0);
                int changed=original.Zip(result).Count(pair=>pair.First!=pair.Second);
                if(scale==1)
                {
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(frame));
                    using var output=File.Create(Path.Combine(Out,$"map-text-{percent}.png"));encoder.Save(output);
                }
                Check(scene.Scale==percent/100f&&Math.Abs(source.PixelWidth-view.ActualWidth*scale)<=.5&&
                    painted&&original.Any(pixel=>(pixel&255)<100)&&changed==0,
                    $"map at {dpi.PixelsPerInchX} DPI and {percent}% zoom, changed pixels {changed}");
            }
        }
    }
}
