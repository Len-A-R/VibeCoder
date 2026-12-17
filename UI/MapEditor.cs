#if WINDOWS
using System.Windows.Automation;
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Element=Avalonia.Controls.Control;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    readonly StackPanel top=new();
    Button? undoButton,redoButton;
    Border? overlay;
    TextBox? search;
    TextBlock? searchCount;
    Grid? findBar;
    bool editorBusy;
    int match=-1;
    void InstallEditor()
    {
        if(Scene.Writable)
        {
            bar.Children.Add(undoButton=Tool("↶","Отменить действие · Ctrl+Z",()=>History(false)));
            bar.Children.Add(redoButton=Tool("↷","Повторить действие · Ctrl+Y",()=>History(true)));
        }
        bar.Children.Add(Tool("Поиск","Найти на карте · Ctrl+F",Find));
        bar.Children.Add(Tool("Вид","Раскладка и мини-карта",ShowView));
        bar.Children.Add(Tool("Экспорт","Экспортировать карту",ExportMenu));
        top.Children.Add(bar);Children.Add(top);
        KeyDown+=(_,e)=>{
            if(e.Handled)return;
            if(e.Key==Key.Escape&&Dismiss()){e.Handled=true;return;}
            if(e.Source is TextBox||Blocked)return;
#if WINDOWS
            var ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var shift=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
#else
            var ctrl=(e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Meta))!=0;
            var shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);
#endif
            switch(e.Key)
            {
                case Key.F when ctrl:Find();break;
                case Key.Z when ctrl:History(shift);break;
                case Key.Y when ctrl:History(true);break;
                case Key.Insert when Scene.Writable:NodeEditor(true);break;
                case Key.F2 when Scene.Writable:NodeEditor(false);break;
                case Key.Delete when Scene.Writable&&Scene.Map.Custom(Scene.Selected):ConfirmDelete(Scene.Selected);break;
                default:return;
            }
            e.Handled=true;
        };
    }

    bool Blocked=>naming||reviewing||editorBusy||overlay!=null||Scene.Saving;
    void History(bool redo)
    {
        if(Blocked||!Scene.Writable)return;
        if(Scene.Linking)Scene.ToggleLink();
        _=redo?Scene.Redo():Scene.Undo();
    }
    void ToggleSearchOff()
    {
        if(findBar!=null)top.Children.Remove(findBar);
        findBar=null;search=null;searchCount=null;match=-1;
        Scene.FindNode(null);
    }
    internal bool Dismiss()
    {
        if(editorBusy)return true;
        if(overlay!=null){CloseOverlay();return true;}
        if(findBar==null)return false;
        ToggleSearchOff();CanvasView.Focus();return true;
    }

    void Find()
    {
        if(Blocked)return;
        if(findBar!=null){Dismiss();return;}
        if(Scene.Linking)Scene.ToggleLink();
        var row=findBar=new Grid{Margin=new Thickness(7,0,7,5)};
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var input=search=Input("Поиск по узлам, комментариям и связям","",160);
#if !WINDOWS
        input.Watermark="Найти на карте";
#endif
        row.Children.Add(input);
        var actions=new StackPanel{Orientation=Orientation.Horizontal};
        actions.Children.Add(searchCount=Label("0"));
        actions.Children.Add(Tool("‹","Предыдущее совпадение",()=>NextMatch(-1)));
        actions.Children.Add(Tool("›","Следующее совпадение",()=>NextMatch(1)));
        actions.Children.Add(Tool("×","Закрыть поиск",()=>Dismiss()));
        SetColumn(actions,1);row.Children.Add(actions);
        input.TextChanged+=(_,_)=>{match=-1;NextMatch(1);};
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;NextMatch(1);}};
        top.Children.Add(row);input.Focus();
    }
    void NextMatch(int step)
    {
        if(searchCount==null||Blocked)return;
        var found=Scene.Search(search?.Text??"");
        if(found.Length==0){searchCount.Text="0";Scene.FindNode(null);return;}
        match=match<0&&step<0?found.Length-1:(match+step+found.Length)%found.Length;
        searchCount.Text=$"{match+1} / {found.Length}";
        Scene.FindNode(found[match]);
    }
    TextBox Input(string caption,string value,int max)
    {
        var input=new TextBox{Text=value,MaxLength=max,Margin=new Thickness(3,2,3,6),MinHeight=31};
        AutomationProperties.SetName(input,caption);
#if WINDOWS
        input.ToolTip=caption;
#else
        ToolTip.SetTip(input,caption);
#endif
        return input;
    }

    StackPanel Sheet(string heading)
    {
        if(Scene.Linking)Scene.ToggleLink();
        CloseOverlay();
        var fields=new StackPanel{Margin=new Thickness(14)};
        var caption=new Grid();
        caption.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        caption.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var title=Label(heading,"Ink",true);title.FontSize=16;title.VerticalAlignment=VerticalAlignment.Center;
        caption.Children.Add(title);
        var close=Tool("×","Закрыть",CloseOverlay);SetColumn(close,1);caption.Children.Add(close);
        fields.Children.Add(caption);
        var card=new Border{Child=new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},Background=color("Paper"),BorderBrush=color("Edge"),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(13),MaxWidth=480,
            Margin=new Thickness(10),VerticalAlignment=VerticalAlignment.Center};
        overlay=new Border{Background=new SolidColorBrush(Color.FromArgb(78,20,29,44)),Child=card};
        SetRowSpan(overlay,3);Children.Add(overlay);
        top.IsEnabled=false;CanvasView.IsEnabled=false;footer.IsEnabled=false;
        close.Focus();return fields;
    }

    void CloseOverlay()
    {
        if(overlay==null||editorBusy)return;
        Children.Remove(overlay);overlay=null;
        top.IsEnabled=true;CanvasView.IsEnabled=true;footer.IsEnabled=true;
        CanvasView.Focus();
    }

    async Task CommitEdit(MapEdit edit,TextBlock feedback)
    {
        if(editorBusy||Scene.Saving)return;
        editorBusy=true;
        try{await Scene.Edit(edit);}
        finally{editorBusy=false;}
        if(Scene.Error=="")CloseOverlay();else feedback.Text=Scene.Error;
    }

    void NodeEditor(bool create)
    {
        if(Blocked||!Scene.Writable)return;
        var node=Scene.Current;
        var style=create?new MapStyle():Scene.State.Styles.GetValueOrDefault(node.Id)??new();
        int revision=Scene.State.Revision;
        var form=Sheet(create?"Новый узел":"Изменить узел");
        if(create)form.Children.Add(Label("Ветка · "+node.Title.Short(68)));
        var title=Input("Название узла",create?"":node.Title,160);
        form.Children.Add(Label("Название","Ink",true));form.Children.Add(title);
        var comment=Input("Комментарий",style.Comment,4000);
        comment.TextWrapping=TextWrapping.Wrap;comment.AcceptsReturn=true;comment.Height=76;
#if WINDOWS
        comment.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
#endif
        form.Children.Add(Label("Комментарий","Ink",true));form.Children.Add(comment);
        int tone=style.Color,icon=style.Icon;
        var colors=new WrapPanel();
        void Swatches()
        {
            colors.Children.Clear();
            for(int i=0;i<AnswerMapScene.Colors.Length;i++)
            {
                int index=i;
                var swatch=Tool(i==0?"Авто":i==tone?"✓":"●",AnswerMapScene.Colors[i],()=>{tone=index;Swatches();},tone==i);
                if(i>0)
                {
                    var c=AnswerMapScene.customLight[i-1];
                    var brush=new SolidColorBrush(Color.FromRgb(c.Red,c.Green,c.Blue));
                    if(tone==i){swatch.Background=brush;swatch.Foreground=Brushes.White;}
                    else swatch.Foreground=brush;
                    swatch.FontSize=17;
                }
                colors.Children.Add(swatch);
            }
        }
        Swatches();form.Children.Add(Label("Цвет","Ink",true));form.Children.Add(colors);
        var symbols=new WrapPanel();
        void Icons()
        {
            symbols.Children.Clear();
            for(int i=0;i<AnswerMapScene.Symbols.Length;i++)
            {
                int index=i;
                symbols.Children.Add(Tool(new[]{"Нет","✓","!","?","☆","⚑"}[i],AnswerMapScene.Symbols[i],()=>{icon=index;Icons();},icon==i));
            }
        }
        Icons();form.Children.Add(Label("Значок","Ink",true));form.Children.Add(symbols);
        var region=Input("Область",style.Region,48);
        form.Children.Add(Label("Область","Ink",true));form.Children.Add(region);
        var regions=new WrapPanel();
        foreach(var name in Scene.State.Styles.Values.Select(s=>s.Region).Where(s=>s!="").Distinct().Take(8))
            regions.Children.Add(Tool(name.Short(24),name,()=>region.Text=name));
        form.Children.Add(regions);
        form.Children.Add(Label("Одинаковое название объединяет узлы в одну область."));
        var feedback=Label("","Error");form.Children.Add(feedback);
        void Save()
        {
            if(Scene.State.Revision!=revision){feedback.Text="Карта уже изменилась. Откройте узел заново.";return;}
            string text=title.Text?.Trim()??"";
            if(text==""&&(create||Scene.Map.Custom(node.Id))){feedback.Text="Введите название узла.";return;}
            if(!create&&!Scene.Map.Custom(node.Id)&&text==Scene.Map.Original.Nodes[node.Id].Title)text="";
            var next=new MapStyle(text,comment.Text?.Trim()??"",tone,icon,region.Text?.Trim()??"");
            _=CommitEdit(new(create?"create":"style",node.Id,Style:next),feedback);
        }
        var buttons=new WrapPanel();
        buttons.Children.Add(Tool(create?"Добавить узел":"Сохранить","Сохранить узел",Save,true));
        buttons.Children.Add(Tool("Отмена","Закрыть без изменений",CloseOverlay));
        if(!create&&Scene.Map.Custom(node.Id))buttons.Children.Add(Tool("Удалить…","Удалить ветку",()=>ConfirmDelete(node.Id)));
        form.Children.Add(buttons);
        title.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Save();}};
        title.Focus();title.SelectAll();
    }

    void ConfirmDelete(int id)
    {
        if(editorBusy||!Scene.Map.Custom(id))return;
        var form=Sheet("Удалить ветку?");
        int revision=Scene.State.Revision;
        form.Children.Add(Label("Будут удалены узел «"+Scene.Map.Nodes[id].Title+"», все его дочерние узлы и их связи."));
        var error=Label("","Error");form.Children.Add(error);
        var buttons=new WrapPanel();
        buttons.Children.Add(Tool("Удалить ветку","Подтвердить удаление ветки",()=>{
            if(revision==Scene.State.Revision)_=CommitEdit(new("delete",id),error);
            else error.Text="Карта изменилась. Выберите узел заново.";
        },true));
        buttons.Children.Add(Tool("Отмена","Оставить ветку",CloseOverlay));form.Children.Add(buttons);
    }

    void ShowView()
    {
        if(Blocked)return;
        var form=Sheet("Вид карты");
        if(Scene.Writable)
        {
            form.Children.Add(Label("Автоматическая раскладка","Ink",true));
            var buttons=new WrapPanel();var error=Label("","Error");
            foreach(var (mode,title) in new[]{("auto","Авто"),("tree","Слева направо"),("vertical","Сверху вниз"),("outline","Список")})
                buttons.Children.Add(Tool(title,title,()=>_=CommitEdit(new("arrange",Label:mode),error),Scene.State.Arrangement==mode));
            form.Children.Add(buttons);
            form.Children.Add(Label("При выборе раскладки ручные смещения сбросятся. Действие можно отменить."));
            form.Children.Add(error);
        }
        var row=new WrapPanel();
        row.Children.Add(Tool(Scene.Overview?"Скрыть мини-карту":"Показать мини-карту","Мини-карта",()=>{
            Scene.ToggleOverview();CloseOverlay();
        },true));
        form.Children.Add(row);
        form.Children.Add(Label("Нажмите или потяните на мини-карте, чтобы перейти к другой ветке."));
    }

    void ExportMenu()
    {
        if(Blocked)return;
        var form=Sheet("Экспорт карты");
        form.Children.Add(Label("В файл попадут все ветки, включая свёрнутые, связи и комментарии."));
        var row=new WrapPanel();
        var result=Label("","Brand");
        foreach(var format in AnswerMapScene.Formats)
            row.Children.Add(Tool(format.Name,"Сохранить "+format.Name,()=>_=SaveMap(format.Extension,format.Type,result),true));
        form.Children.Add(row);form.Children.Add(result);
    }

    async Task SaveMap(string extension,string type,TextBlock feedback)
    {
        if(editorBusy)return;
        editorBusy=true;
        var map=Scene.Map;var state=Scene.State;
        string stem=string.Concat(map.Nodes[0].Title.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)&&!char.IsControl(c)))
            .Short(70).Trim(' ','.');
        if(stem.Length==0)stem="MindMap";
        try
        {
            feedback.Text="Подготовка файла…";
            byte[] data=await Task.Run(()=>AnswerMapScene.Export(map,state,extension));
            feedback.Text="";
#if WINDOWS
            var picker=new Microsoft.Win32.SaveFileDialog{FileName=stem+"."+extension,DefaultExt="."+extension,
                AddExtension=true,Filter=extension.ToUpperInvariant()+"|*."+extension,Title="Экспорт карты"};
            if(picker.ShowDialog(Window.GetWindow(this))!=true)return;
            await File.WriteAllBytesAsync(picker.FileName,data);
#else
            var store=TopLevel.GetTopLevel(this)?.StorageProvider;
            if(store?.CanSave!=true)throw new IOException("Сохранение файлов на устройстве недоступно.");
            var target=await store.SaveFilePickerAsync(new(){Title="Экспорт карты",
                SuggestedFileName=OperatingSystem.IsAndroid()?stem:stem+"."+extension,
                DefaultExtension=extension,FileTypeChoices=[new FilePickerFileType(extension.ToUpperInvariant())
                    {Patterns=["*."+extension],MimeTypes=[type]}]});
            if(target==null)return;
            using(target)
            await using(var stream=await target.OpenWriteAsync())
            {
                if(stream.CanSeek)stream.SetLength(0);
                await stream.WriteAsync(data);
            }
#endif
            feedback.Text="Карта сохранена.";
        }
        catch(Exception ex){feedback.Text="Не удалось сохранить карту. "+ex.Message.Short(160);}
        finally{editorBusy=false;}
    }
}
