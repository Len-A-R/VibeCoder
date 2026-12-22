using System.Windows.Input;

namespace VibeCoder;

internal sealed class HexPreview:DockPanel
{
    readonly string file;
    readonly TextBox data=Box("",true),offset=Box("0");
    readonly TextBlock caption=Text("",12,"Muted");
    readonly Button back,forward;
    int request;
    internal HexPage? Page {get;private set;}
    internal HexPreview(string path)
    {
        file=path;
        var tools=new WrapPanel{Margin=new Thickness(10,4,10,6)};
        tools.Children.Add(Text("HEX",13,"Brand",true));
        back=Btn("‹",()=>_=LoadPage(Math.Max(0,(Page?.Start??0)-HexPage.BlockSize)),"","Предыдущие 4 КБ");
        forward=Btn("›",()=>_=LoadPage(Page?.End??0),"","Следующие 4 КБ");
        tools.Children.Add(back);tools.Children.Add(forward);
        offset.Width=126;offset.Padding=new Thickness(6,3,6,3);offset.ToolTip="Смещение в байтах или 0x…";
        void Go()
        {
            if(HexPage.ParseOffset(offset.Text,out long address))_=LoadPage(address);
            else caption.Text="Введите число или адрес 0x…";
        }
        offset.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Go();}};
        tools.Children.Add(offset);tools.Children.Add(Btn("Перейти",Go));
        caption.VerticalAlignment=VerticalAlignment.Center;tools.Children.Add(caption);
        this.Place(tools);
        data.FontFamily=new FontFamily("Cascadia Mono, Consolas");
        data.IsReadOnly=true;data.TextWrapping=TextWrapping.NoWrap;data.BorderThickness=new Thickness(0);
        data.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;data.Margin=new Thickness(8,0,8,8);
        Children.Add(data);
        Loaded+=(_,_)=>_=LoadPage(Page?.Start??0);
        Unloaded+=(_,_)=>request++;
    }
    internal async Task LoadPage(long address)
    {
        int id=++request;
        try
        {
            var result=await Task.Run(()=>HexPage.Read(file,address));
            if(id!=request)return;
            Page=result;
            caption.Text=result.Caption;offset.Text="0x"+result.Start.ToString("X");
            data.Text=result.Text;data.ScrollToHome();
            back.IsEnabled=result.Start!=0;forward.IsEnabled=result.End<result.Length;
        }
        catch(Exception ex){if(id==request)caption.Text=ex.Message.Short(140);}
    }
}
