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
            bar.Children.Add(undoButton=IconButton("M8 3L2 9L8 15 M3 9H14Q21 9 21 16V20","Отменить действие · Ctrl+Z",()=>History(false)));
            bar.Children.Add(redoButton=IconButton("M16 3L22 9L16 15 M21 9H10Q3 9 3 16V20","Повторить действие · Ctrl+Y",()=>History(true)));
        }
        SelectionToolbar();
        BuildToolbar();top.Children.Add(paths);
        KeyDown+=(_,e)=>{
            if(e.Handled)return;
            if(e.Key==Key.Escape&&Dismiss()){e.Handled=true;return;}
#if WINDOWS
            if(e.OriginalSource is TextBox||Keyboard.FocusedElement is TextBox)return;
#endif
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
                case Key.F11:ToggleFullEditor();break;
                case Key.F5:Present(from:shift?Scene.Selected:-1);break;
                case Key.D when ctrl:EditMark(null);break;
                case Key.D0 when ctrl:Scene.FitMap();break;
                case Key.D1 when ctrl:Scene.SetZoom(1);break;
                case Key.D2 when ctrl&&Scene.HasTopic:Scene.FitSelection();break;
                case Key.Home when !ctrl:Scene.FindNode(0);break;
                case Key.S when ctrl&&shift:_=SaveAs();break;
                case Key.S when ctrl&&!shift&&Scene.Writable&&fileSave!=null:fileSave();break;
                case Key.F10 when shift:ObjectMenu();break;
                case Key.F when ctrl&&shift&&Scene.HasTopic:Scene.FocusBranch(Scene.Selected);break;
                case Key.Escape when Scene.EscapeView():break;
                case Key.F when ctrl:Find();break;
                case Key.Z when ctrl:History(shift);break;
                case Key.Y when ctrl:History(true);break;
                case Key.Insert when Scene.Writable:Inline(Scene.Selected,true);break;
                case Key.F2 when Scene.Writable&&Scene.SelectedRegion is {} region:RenameGroup(region);break;
                case Key.F2 when Scene.Writable:Inline(Scene.Selected,false);break;
                case Key.B when ctrl&&shift&&Scene.Writable:CreateGroup();break;
                case Key.Delete or Key.Back when Scene.Writable:RemoveSelection();break;
                case Key.Tab when !ctrl&&Scene.Writable&&e.Source==CanvasView:Inline(Scene.Selected,true);break;
                case Key.Enter when !ctrl&&Scene.Writable&&e.Source==CanvasView:Inline(Scene.Selected,true,true);break;
                default:return;
            }
            e.Handled=true;
        };
    }

    bool Blocked=>reviewing||editorBusy||overlay!=null||inlineName!=null||Scene.Saving;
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
        Scene.Matches.Clear();Scene.FindNode(null);
    }
    internal bool Dismiss()
    {
        if(editorBusy)return true;
        if(inlineName!=null){EndInline();return true;}
        if(overlay!=null){CloseOverlay();return true;}
        if(findBar==null&&inspector!=null){HideView();return true;}
        if(findBar==null)
        {
            if(Scene.EscapeView())return true;
            if(FullEditor){ToggleFullEditor();return true;}
            return false;
        }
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
        Scene.Matches.Clear();Scene.Matches.UnionWith(found);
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

    StackPanel Sheet(string heading,double maxWidth=480,Element? footer=null)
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
        var scroll=new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var card=new Border{Child=scroll,Background=color("Paper"),BorderBrush=color("Edge"),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(13),MaxWidth=maxWidth,
            Margin=new Thickness(10),VerticalAlignment=VerticalAlignment.Center};
        if(footer!=null)
        {
            var rows=new Grid();rows.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            rows.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            card.Child=null;rows.Children.Add(scroll);SetRow(footer,1);rows.Children.Add(footer);card.Child=rows;
        }
        overlay=new Border{Background=new SolidColorBrush(Color.FromArgb(78,20,29,44)),Child=card};
        SetRowSpan(overlay,2);SetColumnSpan(overlay,2);Children.Add(overlay);
        top.IsEnabled=false;CanvasView.IsEnabled=false;contextItems.IsEnabled=false;
        close.Focus();return fields;
    }

    internal void CloseOverlay()
    {
        if(overlay==null||editorBusy)return;
        activeQuestion?.Cancel();
        Children.Remove(overlay);overlay=null;RelationCenter=-1;
        top.IsEnabled=true;CanvasView.IsEnabled=true;contextItems.IsEnabled=true;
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

    internal void NodeEditor(bool create)
    {
        if(create)Inline(Scene.Selected,true);else Properties();
    }
    void NodeFields(StackPanel form)
    {
        var node=Scene.Current;
        var style=Scene.State.Styles.GetValueOrDefault(node.Id)??new();
        int revision=Scene.State.Revision;
        form.Children.Add(Label("Узел","Ink",true));
        var title=Input("Название узла",node.EditTitle,Math.Max(node.EditTitle.Length,8000));
        title.AcceptsReturn=true;title.TextWrapping=TextWrapping.Wrap;title.MaxHeight=160;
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
        form.Children.Add(Label("Группа","Ink",true));form.Children.Add(region);
        var regions=new WrapPanel();
        foreach(var name in Scene.State.Styles.Values.Select(s=>s.Region).Where(s=>s!="").Distinct().Take(8))
            regions.Children.Add(Tool(name.Short(24),name,()=>region.Text=name));
        form.Children.Add(regions);
        form.Children.Add(Label("Одинаковое название объединяет узлы в группу."));
        var feedback=Label("","Error");form.Children.Add(feedback);
        void Save()
        {
            if(Scene.State.Revision!=revision){feedback.Text="Карта уже изменилась. Откройте узел заново.";return;}
            string text=title.Text?.Trim()??"";
            if(text==""&&Scene.Map.Custom(node.Id)){feedback.Text="Введите название узла.";return;}
            if(!Scene.Map.Custom(node.Id)&&text==Scene.Map.Original.Nodes[node.Id].EditTitle)text="";
            var next=style with{Title=text,Comment=comment.Text?.Trim()??"",Color=tone,Icon=icon,Region=region.Text?.Trim()??""};
            _=CommitEdit(new("style",node.Id,Style:next),feedback);
        }
        var buttons=new WrapPanel();
        buttons.Children.Add(Tool("Сохранить","Сохранить узел",Save,true));
        buttons.Children.Add(Tool("Сбросить","Сбросить поля",()=>{CloseOverlay();Properties();}));
        if(Scene.Map.Custom(node.Id))buttons.Children.Add(Tool("Удалить…","Удалить ветку",()=>ConfirmDelete(node.Id)));
        form.Children.Add(buttons);
        title.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Save();}};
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

    void ExportMenu()
    {
        if(Blocked)return;
        var form=Sheet("Экспорт карты");
        form.Children.Add(Label(sheetEditor?.Info?.Book==null?"В файл попадут все ветки, включая свёрнутые, связи и комментарии.":"Экспортируется текущий лист. Чтобы сохранить все листы и переходы, выберите «Сохранить как…» и формат .vmap."));
        form.Children.Add(Label("XMind и FreeMind сохраняют дерево, заметки и связи. Для полного оформления и вложений используйте «Сохранить как…»."));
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
            var book=extension=="vmap"&&sheetEditor!=null?await sheetEditor.CaptureBook():null;
            byte[] data=await Task.Run(()=>extension=="vmap"?DocumentBytes(book):AnswerMapScene.Export(map,state,extension));
            feedback.Text="";
#if WINDOWS
            var picker=new Microsoft.Win32.SaveFileDialog{FileName=stem+"."+extension,DefaultExt="."+extension,
                AddExtension=true,Filter=extension.ToUpperInvariant()+"|*."+extension,Title=extension=="vmap"?"Сохранить как…":"Экспорт карты"};
            if(picker.ShowDialog(Window.GetWindow(this))!=true)return;
            var temp=picker.FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                await File.WriteAllBytesAsync(temp,data);
                File.Move(temp,picker.FileName,true);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
#else
            var store=TopLevel.GetTopLevel(this)?.StorageProvider;
            if(store?.CanSave!=true)throw new IOException("Сохранение файлов на устройстве недоступно.");
            var target=await store.SaveFilePickerAsync(new(){Title=extension=="vmap"?"Сохранить как…":"Экспорт карты",
                SuggestedFileName=stem+"."+extension,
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
