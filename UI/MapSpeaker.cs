#if WINDOWS
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Element=Avalonia.Controls.Control;
using Avalonia.Media;
using FontWeights=Avalonia.Media.FontWeight;
#endif

namespace VibeCoder;

internal sealed partial class MapPitch
{
    Action? refreshDesk;
    readonly List<IDisposable> deskImages=[];
    long began,pausedAt,pausedDuration,stepBegan;
    internal bool AudienceOnly=>refreshDesk!=null;
    internal long ElapsedMs=>Math.Max(0,(pausedAt==0?Environment.TickCount64:pausedAt)-began-pausedDuration);
    internal string SpeakerNotes=>Steps[Index].Cue?.Notes??"";
    internal bool Paused=>paused;
    internal void RefreshConsole()=>refreshDesk?.Invoke();
    void FreeDeskImages()
    {
        foreach(var image in deskImages)image.Dispose();
        deskImages.Clear();
    }
    internal void EndSpeakerPanel()
    {
        refreshDesk=null;FreeDeskImages();
        Visible(progress,options.Progress);
        Wake();
    }
    static string ClockTime(long seconds)=>TimeSpan.FromSeconds(seconds).ToString(seconds>=3600?@"hh\:mm\:ss":@"mm\:ss");

    // This visual is never parented to the projection. Notes stay on the local console.
    internal Grid SpeakerPanel(Action swap)
    {
        var root=new Grid{Background=paper,Focusable=true};
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        TextBlock Text(string text,double size=14,bool strong=false)=>new(){Text=text,FontSize=size,Foreground=ink,
            FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(6),TextWrapping=TextWrapping.Wrap};
        var title=Text("Режим докладчика",21,true);
        var time=Text("",17,true);
        var header=new Grid{Margin=new Thickness(15,9,15,12)};
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        header.Children.Add(title);header.Children.Add(time);SetColumn(time,1);root.Children.Add(header);
        var body=new Grid{Margin=new Thickness(15,0,15,0)};
        SetRow(body,1);root.Children.Add(body);
        body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
        body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var previewGrid=new Grid{Margin=new Thickness(0,0,12,0)};
        previewGrid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(3,GridUnitType.Star)});
        previewGrid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(2,GridUnitType.Star)});
        body.Children.Add(previewGrid);
        var current=new Border{Background=new VisualBrush(this){Stretch=Stretch.Uniform},ClipToBounds=true,CornerRadius=new CornerRadius(10)};
        var caption=Text("",18,true);
        Grid Box(TextBlock label,Element content)
        {
            var box=new Grid();
            box.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            box.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            box.Children.Add(label);box.Children.Add(content);SetRow(content,1);
            return box;
        }
        previewGrid.Children.Add(Box(caption,current));
        var notes=Text("",18);
        notes.VerticalAlignment=VerticalAlignment.Top;
        var noteArea=Box(Text("Заметки докладчика",14,true),new ScrollViewer{Content=notes,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        previewGrid.Children.Add(noteArea);SetRow(noteArea,1);
        var right=new Grid();
        right.RowDefinitions.Add(new RowDefinition{Height=new GridLength(2,GridUnitType.Star)});
        right.RowDefinitions.Add(new RowDefinition{Height=new GridLength(3,GridUnitType.Star)});
        body.Children.Add(right);SetColumn(right,1);
        var nextTitle=Text("",15,true);
        var next=new Border();
        right.Children.Add(Box(nextTitle,next));
        var list=new ListBox{ItemsSource=Steps.Select((step,i)=>$"{i+1:00}   {step.Caption(display).Short(54)}").ToArray(),
            BorderThickness=new Thickness(0),Background=paper,Foreground=ink,FontSize=14};
        var listArea=Box(Text("Шаги",14,true),list);SetRow(listArea,1);right.Children.Add(listArea);
        list.SelectionChanged+=(_,_)=>{if(list.SelectedIndex>=0&&list.SelectedIndex!=Index)Go(list.SelectedIndex);};
        var controls=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(12)};
        SetRow(controls,2);root.Children.Add(controls);
        var stop=ButtonFor("Пауза",TogglePause);
        var blackout=ButtonFor("Чёрный экран",Black);
        var pointer=ButtonFor("Указатель",()=>ChoosePen(PitchTool.Laser));
        controls.Children.Add(ButtonFor("◀  Назад",()=>Move(-1)));
        controls.Children.Add(stop);
        controls.Children.Add(ButtonFor("Далее  ▶",()=>Move(1)));
        controls.Children.Add(pointer);controls.Children.Add(blackout);
        controls.Children.Add(ButtonFor("Поменять экраны",swap));
        controls.Children.Add(ButtonFor("Завершить",Exit));
        root.SizeChanged+=(_,_)=>{
#if WINDOWS
            bool tall=root.ActualWidth<root.ActualHeight;
#else
            bool tall=root.Bounds.Width<root.Bounds.Height;
#endif
            previewGrid.RowDefinitions[0].Height=new GridLength(tall?1:3,GridUnitType.Star);
            right.RowDefinitions[0].Height=new GridLength(tall?1:2,GridUnitType.Star);
        };
        long planned=Steps.Sum(s=>(long)(s.Cue is {Seconds:>0} c?c.Seconds:Math.Clamp(options.Seconds,1,3600)));
        long last=-1;int previous=-1;
        refreshDesk=()=>{
            long seconds=ElapsedMs/1000;
            stop.Content=paused?"Продолжить":"Пауза";
            blackout.Content=blank?"Вернуть показ":"Чёрный экран";
            pointer.Background=Ink.Tool==PitchTool.Laser?edge:Brushes.Transparent;
            if(last!=seconds||previous!=Index)
            {
                last=seconds;
                time.Text=$"Шаг  {ClockTime((ElapsedMs-stepBegan)/1000)}     Всего  {ClockTime(seconds)}"+
                    (options.AutoPlay?"  /  "+ClockTime(planned):"");
            }
            if(previous==Index)return;
            previous=Index;
            caption.Text=$"{Index+1} / {Steps.Count}    {Steps[Index].Caption(display)}";
            notes.Text=string.IsNullOrWhiteSpace(SpeakerNotes)?"Для этого шага нет заметок.":SpeakerNotes;
            next.Child=null;FreeDeskImages();
            nextTitle.Text=Index+1<Steps.Count?"Далее  ·  "+Steps[Index+1].Caption(display):"Последний шаг";
            if(Index+1<Steps.Count)next.Child=Thumbnail(Index+1,deskImages);
            list.SelectedIndex=Index;
#if WINDOWS
            list.ScrollIntoView(list.SelectedItem);
#else
            list.ScrollIntoView(Index);
#endif
        };
        Visible(tools,false);Visible(progress,false);RefreshConsole();
        return root;
    }
}
