global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.IO;
global using static VibeCoder.Views;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;

namespace VibeCoder;

internal static class Views
{
    internal static Brush Paint(string name)=>(Brush)Application.Current.FindResource(name);
    internal static DataTemplate MenuLabel=>(DataTemplate)Application.Current.FindResource("MenuLabel");
    internal static DataTemplate MenuButtonLabel=>(DataTemplate)Application.Current.FindResource("MenuButtonLabel");

    internal static TextBlock Text(string text,double size=14,string color="Ink",bool bold=false)
    {
        var b=new TextBlock {Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=TextWrapping.Wrap};
        b.SetResourceReference(TextBlock.ForegroundProperty,color);
        return b;
    }
    internal static Image Logo(string agent,int size=20)
    {
        var image=new Image
        {
            Source=new BitmapImage(new Uri("pack://application:,,,/Assets/"+agent.ToLowerInvariant()+".png")),
            Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center,
            UseLayoutRounding=true,SnapsToDevicePixels=true
        };
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return image;
    }
    internal static Button Btn(string label,Action action,string style="",string? tip=null)
    {
        var b=new Button{Content=label,ToolTip=tip};
        if(style!="")b.Style=(Style)Application.Current.FindResource(style);
        b.Click+=(_,_)=>action();
        return b;
    }
    internal static TextBox Box(string text="",bool multi=false)=>new()
    {
        Text=text,AcceptsReturn=multi,TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,
        VerticalContentAlignment=multi?VerticalAlignment.Top:VerticalAlignment.Center,
        VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
    };
    internal static void Bind(FrameworkElement el,DependencyProperty prop,object obj,string path,bool edit=false)=>
        el.SetBinding(prop,new Binding(path){Source=obj,Mode=edit?BindingMode.TwoWay:BindingMode.OneWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});
    internal static void Place(this DockPanel parent,UIElement child,System.Windows.Controls.Dock side=System.Windows.Controls.Dock.Top)
    {
        DockPanel.SetDock(child,side);parent.Children.Add(child);
    }
    internal static void Popup(Button target,IEnumerable<(string Label,Action Act)> items)
    {
        var menu=new ContextMenu{PlacementTarget=target,Placement=PlacementMode.Bottom,VerticalOffset=4,MaxHeight=520};
        foreach(var (label,act) in items)
        {
            if(label=="-"){menu.Items.Add(new Separator());continue;}
            var mi=new MenuItem{Header=label,HeaderTemplate=MenuLabel};
            mi.Click+=(_,_)=>act();
            menu.Items.Add(mi);
        }
        menu.IsOpen=true;
    }
    internal static void LinkMenu(Button b,Func<IEnumerable<(string,Action)>> source)=>b.Click+=(_,_)=>Popup(b,source());

    internal static Window Dialog(Window owner,string title,double width,int height)
    {
        return new Window {Owner=owner,Title=title,Width=width,Height=height,MinHeight=180,
            MinWidth=Math.Min(420,width),WindowStartupLocation=WindowStartupLocation.CenterOwner,
            ShowInTaskbar=false,MaxHeight=SystemParameters.WorkArea.Height*.94};
    }
    internal static string? Ask(Window owner,string title,string initial="")
    {
        var w=Dialog(owner,title,476,184);
        var p=new StackPanel{Margin=new Thickness(20)};
        var box=Box(initial);box.SelectAll();
        var ok=Btn("Сохранить",()=>w.DialogResult=true,"Solid");
        ok.Margin=new Thickness(0,14,0,0);ok.HorizontalAlignment=HorizontalAlignment.Right;ok.IsDefault=true;
        p.Children.Add(box);p.Children.Add(ok);w.Content=p;
        w.Loaded+=(_,_)=>box.Focus();
        return w.ShowDialog()==true?box.Text.Trim():null;
    }
    internal static void Field(Panel stack,string label,FrameworkElement child)
    {
        var title=Text(label,13,"Muted",true);title.Margin=new Thickness(1,14,0,6);
        stack.Children.Add(title);stack.Children.Add(child);
    }
    internal static Button MenuButton(string label,Func<IEnumerable<(string,Action)>> source,bool iconOnly=false)
    {
        var b=new Button{Content=label,ContentTemplate=iconOnly?null:MenuButtonLabel};
        LinkMenu(b,source);return b;
    }
    internal static Border PanelBox(UIElement child,string bg="Paper",double padding=14)=>new()
    {
        Background=Paint(bg),BorderBrush=Paint("Edge"),BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(10),Child=child,Padding=new Thickness(padding)
    };
}
