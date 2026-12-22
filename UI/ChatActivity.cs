using System.Windows.Automation;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace VibeCoder;

internal sealed class ChatActivity : StackPanel
{
    readonly TextBlock label=Text("",13,"Muted",true);
    readonly StackPanel dots=new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock prompt=Text("?",14,"Brand",true);
    bool waiting;
    internal bool Animating {get;private set;}

    internal ChatActivity()
    {
        Orientation=Orientation.Horizontal;
        Margin=new Thickness(2,5,0,10);
        IsHitTestVisible=false;
        for(int i=0;i<3;i++)dots.Children.Add(new Ellipse{Width=6,Height=6,Fill=Paint("Brand"),
            Opacity=.65,Margin=new Thickness(2,0,2,0),RenderTransform=new TranslateTransform()});
        prompt.Width=30;prompt.TextAlignment=TextAlignment.Center;
        label.Margin=new Thickness(7,0,0,0);
        Children.Add(dots);Children.Add(prompt);Children.Add(label);
        AutomationProperties.SetLiveSetting(this,AutomationLiveSetting.Polite);
        IsVisibleChanged+=(_,_)=>Animate();
        Loaded+=(_,_)=>Animate();
        Unloaded+=(_,_)=>Animate(false);
    }
    internal void Update(PageState page)
    {
        waiting=page.Waiting;
        Visibility=page.Busy&&page.ActiveSurvey==null?Visibility.Visible:Visibility.Collapsed;
        dots.Visibility=waiting?Visibility.Collapsed:Visibility.Visible;
        prompt.Visibility=waiting?Visibility.Visible:Visibility.Collapsed;
        label.Text=waiting?"Нужен ваш ответ":page.BackgroundWork!=""?page.BackgroundWork:page.Agent+" работает";
        AutomationProperties.SetName(this,label.Text);
        Animate();
    }
    void Animate(bool enabled=true)
    {
        bool run=enabled&&IsLoaded&&IsVisible&&!waiting&&SystemParameters.ClientAreaAnimation;
        if(run==Animating)return;
        Animating=run;
        for(int i=0;i<dots.Children.Count;i++)
        {
            var dot=(Ellipse)dots.Children[i];
            DoubleAnimationUsingKeyFrames? Wave(double low,double high)
            {
                if(!run)return null;
                var animation=new DoubleAnimationUsingKeyFrames{RepeatBehavior=RepeatBehavior.Forever,
                    Duration=TimeSpan.FromMilliseconds(1250),BeginTime=TimeSpan.FromMilliseconds(145*i)};
                animation.KeyFrames.Add(new LinearDoubleKeyFrame(low,TimeSpan.Zero));
                animation.KeyFrames.Add(new EasingDoubleKeyFrame(high,TimeSpan.FromMilliseconds(255),new SineEase{EasingMode=EasingMode.EaseInOut}));
                animation.KeyFrames.Add(new EasingDoubleKeyFrame(low,TimeSpan.FromMilliseconds(570),new SineEase{EasingMode=EasingMode.EaseInOut}));
                return animation;
            }
            dot.BeginAnimation(OpacityProperty,Wave(.35,1));
            dot.RenderTransform.BeginAnimation(TranslateTransform.YProperty,Wave(1,-3));
        }
    }
}
