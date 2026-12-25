using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Shapes= Avalonia.Controls.Shapes;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    Grid? readingLayout,readingHost;
    Button? widthToggle,tokenIndicator;
    Border? filePane;
    string usageHint="";
    int fileRequest;

    void SetTokenUsage(string usage)
    {
        if(tokenIndicator==null)return;
        var part=ChatText.TokenFraction(usage);
        usageHint=string.IsNullOrWhiteSpace(usage)?"Агент пока не сообщил расход токенов":
            part==null?usage:$"Контекст · {part:P1}\n{usage}";
        var ring=new Grid{Width=17,Height=17};
        ring.Children.Add(new Shapes.Ellipse{Stroke=Muted,Opacity=.38,StrokeThickness=2});
        if(part>=1)ring.Children.Add(new Shapes.Ellipse{Stroke=Warn,StrokeThickness=2});
        else if(part>0)ring.Children.Add(new Shapes.Arc{Stroke=part>=.9?Warn:Accent,StrokeThickness=2,
            StartAngle=-90,SweepAngle=360*part.Value});
        else if(usage!="")ring.Children.Add(new Shapes.Ellipse{Width=4,Height=4,Fill=Accent});
        tokenIndicator.Content=ring;ToolTip.SetTip(tokenIndicator,usageHint);
    }

    void ToggleReadingWidth()
    {
        host.wideChat=!host.wideChat;host.SaveAppearance();
        foreach(var page in host.pages.OfType<WorkspaceView>())page.ApplyReadingWidth();
    }
    void ApplyReadingWidth()
    {
        if(readingLayout==null)return;
        bool wide=host.wideChat;
        foreach(var content in new Control?[]{chatPanel,compose,approval})
            if(content!=null)content.MaxWidth=wide?double.PositiveInfinity:800;
        if(widthToggle==null)return;
        widthToggle.Content=new Shapes.Path{Width=17,Height=16,Stroke=Ink,StrokeThickness=1.5,Stretch=Stretch.Fill,
            Data=Geometry.Parse(wide?"M2 2V18 M18 2V18 M6 5H14 M6 10H14 M6 15H14":"M1 2V18 M19 2V18 M4 10H16 M7 7L4 10L7 13 M13 7L16 10L13 13")};
        ToolTip.SetTip(widthToggle,wide?"По центру · около 100 символов":"На всю ширину");
    }
    void MountReading(Grid layout)
    {
        fileRequest++;
        mapExpanded=false;readingLayout=layout;
        filePane=new Border{IsVisible=false,Background=Paper};
        readingHost=Columns("*,0",layout,filePane);
        readingHost.ColumnSpacing=0;detail.Child=readingHost;
        readingHost.SizeChanged+=(_,e)=>{if(e.WidthChanged)ArrangeReading();};
        ApplyReadingWidth();
    }
    void ArrangeReading()
    {
        if(readingHost==null||readingLayout==null||filePane==null)return;
        bool open=filePane.IsVisible;
        bool split=open&&!mapExpanded&&readingHost.Bounds.Width>=700;
        readingLayout.IsVisible=!open||split;
        readingLayout.Margin=new Thickness(0,0,split?10:0,0);
        readingHost.ColumnDefinitions[0].Width=split?new GridLength(55,GridUnitType.Star):open?new GridLength(0):GridLength.Star;
        readingHost.ColumnDefinitions[1].Width=split?new GridLength(45,GridUnitType.Star):open?GridLength.Star:new GridLength(0);
        filePane.BorderBrush=Divider;filePane.BorderThickness=new Thickness(split?1:0,0,0,0);
        filePane.Padding=new Thickness(split?12:0,0,0,0);
    }

    void CloseReference()
    {
        if(filePane==null)return;
        fileRequest++;mapExpanded=false;filePane.IsVisible=false;filePane.Child=null;ArrangeReading();
    }

    void ShowReference(SourceLink target)=>_=Run(async ()=>{
        if(state?.Browse!=true){Notice("Для просмотра нужен доступ к файлам проекта на компьютере.",true);return;}
        if(filePane==null)return;
        mapExpanded=false;
        int request=++fileRequest;
        var panel=new Border{Child=Text("Загрузка…",13,Muted)};
        var close=ToolButton(Glyph(15),"Вернуться к диалогу",CloseReference);
        var title=Single(Path.GetFileName(target.Path.TrimEnd('/'))+(target.First==0?"":" · "+target.Location),13,Ink,true);
        ToolTip.SetTip(title,target.Path);
        filePane.Child=Rows("Auto,*",Columns("*,Auto",title,close),panel);
        filePane.IsVisible=true;ArrangeReading();
        var reply=await Call(new("read-reference",Text:target.Path,Title:target.IsMap?"download":""));
        if(disposed||request!=fileRequest)return;
        if(reply==null){panel.Child=Text(host.notice.Text??"Файл недоступен.",14,Warn);return;}
        var ext=Path.GetExtension(target.Path).TrimStart('.').ToLowerInvariant();
        if(reply.Entries is {} items)
        {
            var list=Stack();
            if(items.Length==0)list.Children.Add(Text("Папка пуста",13,Muted));
            foreach(var item in items)
            {
                string name=Path.GetFileName(item.Path)+(item.Directory?"/":"");
                list.Children.Add(ToolButton(Single(name,13,Ink),item.Path,()=>ShowReference(new(item.Path+(item.Directory?"/":"")))));
            }
            panel.Child=Scroll(list);
        }
        else if(target.IsMap)
        {
            try
            {
                if(reply.Data==null)throw new IOException("Обновите VibeCoder на компьютере для просмотра карт.");
                using var input=new MemoryStream(reply.Data,false);
                var document=await AnswerMapPane.ReadDocument(input,target.Path);
                if(!disposed&&request==fileRequest)panel.Child=MapReferencePreview(document);
            }
            catch(Exception e){panel.Child=Text(e.Message,14,Warn);}
        }
        else if(reply.Data!=null)
        {
            using var input=new MemoryStream(reply.Data);
            panel.Child=new Image{Source=new Avalonia.Media.Imaging.Bitmap(input),Stretch=Stretch.Uniform};
        }
        else if(target.Selection(reply.Live) is {} selectedRange)
        {
            var start=selectedRange.Start;
            var end=start+selectedRange.Length;
            var selection=Box(Code(reply.Live[start..end],Ink),Tint,6);
            var lines=Stack(Code(reply.Live[..start].TrimEnd('\r','\n'),Ink),selection,Code(reply.Live[end..].TrimStart('\r','\n'),Ink));
            lines.Spacing=2;panel.Child=Scroll(lines);
            Dispatcher.UIThread.Post(()=>selection.BringIntoView(),DispatcherPriority.Background);
        }
        else panel.Child=Scroll(ext=="md"?Formatted(reply.Live):Snippet(reply.Live,ext));
    });
}
