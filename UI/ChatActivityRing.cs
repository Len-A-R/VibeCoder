using System.ComponentModel;
using System.Windows.Media.Animation;

namespace VibeCoder;

public sealed class ChatActivityRing:Grid
{
    readonly RotateTransform rotation=new();
    readonly System.Windows.Shapes.Path arc=new(){Data=Geometry.Parse("M 11,1 A 10,10 0 0 1 21,11"),
        StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
        RenderTransformOrigin=new Point(.5,.5),Width=22,Height=22,Margin=new Thickness(-4)};
    readonly Border question=new(){Width=12,Height=12,CornerRadius=new CornerRadius(6),
        Margin=new Thickness(0,-5,-5,0),VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Right,
        Child=new TextBlock{Text="?",FontSize=10,FontWeight=FontWeights.Bold,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center}};
    PageState? page;
    internal bool Working=>arc.Visibility==Visibility.Visible;
    internal bool Waiting=>question.Visibility==Visibility.Visible;
    public ChatActivityRing()
    {
        IsHitTestVisible=false;
        arc.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Brand");
        question.SetResourceReference(BackgroundProperty,"Warning");
        arc.RenderTransform=rotation;Children.Add(arc);Children.Add(question);
        Loaded+=(_,_)=>Track(DataContext as PageState);
        DataContextChanged+=(_,_)=>{if(IsLoaded)Track(DataContext as PageState);};
        Unloaded+=(_,_)=>Track(null);
        IsVisibleChanged+=(_,_)=>Update();
        Update();
    }
    void Track(PageState? value)
    {
        if(page!=null)page.PropertyChanged-=Changed;
        page=value?.Kind==Kind.Chat?value:null;
        if(page!=null)page.PropertyChanged+=Changed;
        Update();
    }
    void Changed(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is "Busy" or "Waiting" or "Status" or "PendingSurveys" or "ActiveSurvey" or "Subtitle")Update();
    }
    void Update()
    {
        bool waiting=page!=null&&(page.Waiting||page.PendingSurvey!=null||page.ActiveSurvey!=null||page.Status=="Нужен ответ");
        bool running=IsVisible&&page?.Busy==true&&!waiting;
        question.Visibility=waiting?Visibility.Visible:Visibility.Collapsed;
        if(running==(arc.Visibility==Visibility.Visible))return;
        arc.Visibility=running?Visibility.Visible:Visibility.Collapsed;
        rotation.BeginAnimation(RotateTransform.AngleProperty,running&&SystemParameters.ClientAreaAnimation?
            new DoubleAnimation(0,360,TimeSpan.FromSeconds(1.05)){RepeatBehavior=RepeatBehavior.Forever}:null);
    }
    internal static Grid Wrap(FrameworkElement icon,PageState page,double size)
    {
        var grid=new Grid{Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center};
        grid.Children.Add(icon);grid.Children.Add(new ChatActivityRing{DataContext=page});return grid;
    }
}
