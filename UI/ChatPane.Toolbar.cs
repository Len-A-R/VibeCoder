using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    void InstallOptions(StackPanel controls)
    {
        var settings=new StackPanel{Orientation=Orientation.Horizontal};
        settings.Children.Add(model);settings.Children.Add(effort);settings.Children.Add(access);
        var container=PanelBox(settings,"Paper",7);
        container.Child=null;
        controls.Children.Add(settings);
        var popup=new Popup{Placement=PlacementMode.Top,StaysOpen=false,AllowsTransparency=true,VerticalOffset=-4};
        var trigger=Btn("⋯",()=>popup.IsOpen=!popup.IsOpen,"Tile","Модель, рассуждение и доступ");
        AutomationProperties.SetName(trigger,"Параметры запроса");
        trigger.Visibility=Visibility.Collapsed;trigger.Padding=new Thickness(5,2,5,2);
        popup.Child=container;popup.PlacementTarget=trigger;
        settings.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape&&popup.IsOpen){popup.IsOpen=false;e.Handled=true;trigger.Focus();}};
        Unloaded+=(_,_)=>popup.IsOpen=false;
        controls.Children.Add(trigger);
        controls.SizeChanged+=(_,_)=>{
            double available=controls.ActualWidth;
            bool small=available<(d.MainChat==null?550:325);
            bool overflow=trigger.Visibility==Visibility.Visible;
            if(small!=overflow)
            {
                popup.IsOpen=false;
                if(small)
                {
                    controls.Children.Remove(settings);
                    settings.Orientation=Orientation.Vertical;
                    container.Child=settings;
                }
                else
                {
                    container.Child=null;
                    settings.Orientation=Orientation.Horizontal;
                    controls.Children.Insert(controls.Children.IndexOf(trigger),settings);
                }
                trigger.Visibility=small?Visibility.Visible:Visibility.Collapsed;
            }
            if(small)
            {
                trigger.Content=available>280&&d.MainChat==null?"Параметры  ▴":"⋯";
                trigger.Width=available>280&&d.MainChat==null?108:30;
            }
        };
    }
}
