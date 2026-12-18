using System.IO;
#if WINDOWS
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FontWeights=Avalonia.Media.FontWeight;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    Action? stopAudio;
    void InstallPlayback()
    {
#if WINDOWS
        Unloaded+=(_,_)=>StopAudio();
#else
        DetachedFromVisualTree+=(_,_)=>StopAudio();
#endif
    }

    void StopAudio()
    {
        var stop=stopAudio;stopAudio=null;Scene.Playing=null;
        stop?.Invoke();CanvasView.InvalidateVisual();
    }

    void ActivatePart(int node,string kind,int index)
    {
        if(Blocked)return;
        var data=Data(node);
        switch(kind)
        {
            case "note":ShowNote(node);return;
            case "url" when data.PendingUrl&&Scene.Writable:DetailSheet("Ссылка");return;
            case "url":_=OpenUrl(data.Url);return;
            case "image":
                var art=MapCard.Objects(data)[index];
                if(data.Media?.FirstOrDefault(f=>f.Id==art.Value) is {} picture)_=OpenMedia(picture,true);
                return;
        }
        if(data.Media==null||(uint)index>=data.Media.Length)return;
        var asset=data.Media[index];
        if(kind!="audio"){_=OpenMedia(asset,false);return;}
        PlayAudio(asset);
    }

    void PlayAudio(MapAsset asset)
    {
        bool wasPlaying=Scene.Playing==asset.Id;StopAudio();
        if(wasPlaying)return;
        try
        {
            string path=MapMedia.FilePath(asset);
            if(!File.Exists(path))throw new IOException("Запись хранится на устройстве, с которого её добавили.");
#if WINDOWS
            var player=new MediaPlayer();
            player.MediaEnded+=(_,_)=>{if(Scene.Playing==asset.Id)StopAudio();};
            player.MediaFailed+=(_,_)=>{
                if(Scene.Playing==asset.Id){StopAudio();contextItems.Children.Add(Label("Не удалось воспроизвести запись.","Error"));}
            };
            stopAudio=player.Close;
            player.Open(new Uri(path));player.Play();
#else
            if(Client.PortableApp.MapAudio is not {} start){_=OpenMedia(asset,true);return;}
            stopAudio=start(path,()=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>{if(Scene.Playing==asset.Id)StopAudio();}));
#endif
            Scene.Playing=asset.Id;CanvasView.InvalidateVisual();
        }
        catch(Exception ex){StopAudio();contextItems.Children.Add(Label(ex.Message.Short(140),"Error"));}
    }

    internal void ShowNote(int node)
    {
        if(Blocked||Scene.Selected!=node)return;
        var style=Scene.State.Styles.GetValueOrDefault(node)??new();
        int revision=Scene.State.Revision;
        var editor=Input("Текст заметки",style.Comment,4000);
        editor.AcceptsReturn=true;editor.TextWrapping=TextWrapping.Wrap;editor.Height=148;
        editor.VerticalContentAlignment=VerticalAlignment.Top;editor.IsReadOnly=!Scene.Writable;
        var tools=new WrapPanel();
        var content=new Border{Child=editor};
        var layout=new StackPanel();
        layout.Children.Add(tools);layout.Children.Add(content);
        var error=Label("","Error");layout.Children.Add(error);
        bool read=style.Comment.Length!=0;
        var card=new Border{Background=color("Paper"),Padding=new Thickness(9),BorderBrush=color("Edge"),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(11),Child=layout};
        var layer=new Canvas{Background=Brushes.Transparent,ClipToBounds=true};
        layer.Children.Add(card);overlay=new Border{Child=layer};SetRow(overlay,1);Children.Add(overlay);
        void Place()
        {
            var anchor=Scene.Screen(new(Scene.Box(node).MidX,Scene.Box(node).Bottom));
            double width=Math.Clamp(Scene.ViewWidth-16,160,396);
            card.Width=width;
            double height=Math.Min(240,Scene.ViewHeight-12);
            editor.Height=Math.Max(54,height-92);
            double y=anchor.Y+9;
            if(y+height>Scene.ViewHeight)y=Scene.Screen(new(0,Scene.Box(node).Top)).Y-height-9;
            Canvas.SetTop(card,Math.Max(5,Math.Min(Scene.ViewHeight-height-5,y)));
            Canvas.SetLeft(card,Math.Clamp(anchor.X-width/2,6,Math.Max(6,Scene.ViewWidth-width-6)));
        }
        layer.SizeChanged+=(_,_)=>{if(overlay?.Child==layer&&Scene.State.Revision==revision)Place();};
        void Format(string left,string right)
        {
            string selected=editor.SelectedText??"";
            if(left=="_underline_")
                editor.SelectedText=string.Concat((selected==""?"текст":selected).EnumerateRunes().Select(c=>c+"\u0332"));
            else if(right=="")editor.SelectedText=string.Join("\n",selected.ReplaceLineEndings("\n").Split('\n').Select((s,i)=>
                (left=="1. "?(i+1)+". ":left)+s));
            else editor.SelectedText=left+(selected==""?"текст":selected)+right;
            editor.Focus();
        }
        void Save()
        {
            if(!Scene.Writable||editor.Text==style.Comment){CloseOverlay();return;}
            if(revision!=Scene.State.Revision){error.Text="Карта уже изменилась. Скопируйте текст и откройте заметку заново.";return;}
            _=CommitEdit(new("style",node,Style:style with{Comment=editor.Text?.Trim()??""}),error);
        }
        void Render()
        {
            tools.Children.Clear();
            if(read||!Scene.Writable)
            {
                var text=editor.Text??"";
                content.Child=new ScrollViewer{MaxHeight=editor.Height,Content=excerpt(new(0,-1,0,0,0,0,text,text))};
                if(Scene.Writable)tools.Children.Add(Tool("Изменить","Изменить заметку",()=>{read=false;Render();editor.Focus();},true));
            }
            else
            {
                content.Child=editor;
                var bold=Tool("B","Полужирный",()=>Format("**","**"));bold.FontWeight=FontWeights.Bold;tools.Children.Add(bold);
                var italic=Tool("I","Курсив",()=>Format("*","*"));
#if WINDOWS
                italic.FontStyle=FontStyles.Italic;
#else
                italic.FontStyle=FontStyle.Italic;
#endif
                tools.Children.Add(italic);
                tools.Children.Add(Tool("U̲","Подчёркнутый",()=>Format("_underline_","")));
                tools.Children.Add(Tool("• ≡","Список",()=>Format("- ","")));
                tools.Children.Add(Tool("1 ≡","Нумерация",()=>Format("1. ","")));
                tools.Children.Add(Tool("↗","Вставить ссылку",()=>Format("[","](https://)")));
                tools.Children.Add(Tool("✓","Сохранить заметку",Save,true));
            }
            tools.Children.Add(Tool("×","Закрыть заметку",CloseOverlay));
            Place();
        }
        editor.KeyDown+=(_,e)=>{
#if WINDOWS
            bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
#else
            bool ctrl=e.KeyModifiers.HasFlag(KeyModifiers.Control);
#endif
            if(e.Key==Key.Enter&&ctrl){e.Handled=true;Save();}
        };
#if WINDOWS
        layer.MouseLeftButtonDown+=(_,e)=>{if(e.OriginalSource==layer)Save();};
#else
        layer.PointerPressed+=(_,e)=>{if(e.Source==layer)Save();};
#endif
        Render();
        if(!read)editor.Focus();
    }
}
