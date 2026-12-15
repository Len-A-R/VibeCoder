using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VibeCoder;

internal sealed class AccessPicker : Button
{
    internal sealed record Choice(AgentAccess Access,string Short,string Title,string Detail,string Glyph);

    readonly PageState chat;
    readonly Choice[] choices;
    Popup? menu;
    (AgentAccess Mode,bool Direct)? displayed;
    readonly Func<Choice,bool> confirm;

    internal AccessPicker(PageState chat,Func<Choice,bool>? confirm=null)
    {
        this.chat=chat;
        this.confirm=confirm??ConfirmFull;
        choices=Choices(chat.Agent);
        Style=(Style)Application.Current.FindResource(typeof(Button));
        Margin=new Thickness(3,2,4,2);Padding=new Thickness(8,5,8,5);
        VerticalAlignment=VerticalAlignment.Center;
        MinHeight=30;
        ToolTipService.SetShowOnDisabled(this,true);
        Click+=(_,_)=>OpenMenu();
        Unloaded+=(_,_)=>CloseMenu();
        Update(false);
    }

    internal static Choice[] Choices(string agent)
    {
        bool codex=agent=="Codex",kimi=agent=="Kimi";
        return [
            new(AgentAccess.ReadOnly,codex?"Чтение":"План",codex?"Только чтение":"Планирование",
                codex?"Чтение и анализ без записи в проект и без расширения прав.":
                      "Агент изучает задачу и составляет план без внесения правок.","\uE72E"),
            new(AgentAccess.Ask,"С запросом","Запрашивать разрешение",
                codex?"Правки в рабочей папке разрешены. Дополнительный доступ к файлам и сети подтверждаете вы.":
                kimi?"Обычный режим Kimi. Запросы разрешений поступают вам.":
                     "Ручной режим Claude Code. Действия, требующие разрешения, подтверждаете вы.","\uE90A"),
            new(AgentAccess.AutoReview,kimi?"YOLO":"Автопроверка","Подтверждать за меня",
                codex?"Codex оценивает риск запроса и может его разрешить или отклонить. Правки ограничены проектом.":
                kimi?"Режим YOLO одобряет обычные операции. Для чувствительных действий Kimi может спросить вас.":
                     "Режим Auto оценивает действия автоматически. Доступность зависит от модели и правил Claude Code.","\uE8D7"),
            new(AgentAccess.Full,kimi?"Автономно":"Полный доступ",kimi?"Автономный режим · Auto":"Полный доступ",
                codex?"Без песочницы Codex и обычных запросов разрешения. Доступ к сети и файлам с правами вашей учётной записи.":
                kimi?"Kimi может выполнять чувствительные действия без подтверждения. Явные запреты сохраняются.":
                     "Claude Code пропускает обычные проверки разрешений. Ограничения организации продолжают действовать.","\uEA18")
        ];
    }

    internal void Update(bool loading)
    {
        var option=choices.FirstOrDefault(x=>x.Access==chat.Access)??choices[0];
        IsEnabled=!chat.Direct&&!chat.Busy&&!loading;
        if(!IsEnabled)CloseMenu();
        if(displayed==(chat.Access,chat.Direct))return;
        displayed=(chat.Access,chat.Direct);
        var color=chat.Direct?"Muted":option.Access==AgentAccess.Full?"Warning":"Ink";
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        line.Children.Add(Icon(chat.Direct?"\uE72E":option.Glyph,color,14));
        var title=chat.Direct?"Только чат":option.Short;
        var label=Text(title,12.5,color,true);label.Margin=new Thickness(6,0,0,0);
        line.Children.Add(label);
        if(!chat.Direct)
        {
            var arrow=Icon("\uE70D",color,10);arrow.Margin=new Thickness(7,0,0,0);line.Children.Add(arrow);
        }
        Content=line;
        var warning=!chat.Direct&&option.Access==AgentAccess.Full;
        Background=Paint("Rail");
        BorderBrush=warning?Paint("Warning"):Brushes.Transparent;
        ToolTip=chat.Direct?"Прямой API не выполняет локальные команды.":option.Title+"\n"+option.Detail;
        AutomationProperties.SetName(this,"Уровень доступа · "+(chat.Direct?title:option.Title));
    }

    static TextBlock Icon(string glyph,string color,double size)
    {
        var icon=Text(glyph,size,color);icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        icon.TextWrapping=TextWrapping.NoWrap;return icon;
    }

    bool ConfirmFull(Choice option)
    {
        var explanation=option.Detail+"\n\n"+chat.Agent+"  ·  "+chat.Title+"\n"+chat.Folder+
            "\n\nЭтот выбор сохранится только для данного диалога. Включить режим?";
        return MessageBox.Show(Window.GetWindow(this),explanation,option.Title,MessageBoxButton.YesNo,
            MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    }

    internal void Select(AgentAccess access)
    {
        CloseMenu();
        if(!IsEnabled||chat.Busy||chat.Direct||chat.Access==access)return;
        var option=choices.Single(x=>x.Access==access);
        if(access==AgentAccess.Full&&!confirm(option))return;
        if(chat.Busy||chat.Direct)return;
        chat.Access=access;
        Update(false);
    }

    void CloseMenu()
    {
        if(menu!=null)menu.IsOpen=false;
        menu=null;
    }

    void OpenMenu()
    {
        if(!IsEnabled||chat.Busy||chat.Direct)return;
        if(menu?.IsOpen==true){CloseMenu();return;}
        var popup=CreateMenu();
        menu=popup;
        popup.Opened+=(_,_)=>{
            if(popup.Child is Border {Child:StackPanel panel})
                panel.Children.OfType<Button>().FirstOrDefault(b=>b.Tag is AgentAccess mode&&mode==chat.Access)?.Focus();
        };
        popup.IsOpen=true;
    }

    internal Popup CreateMenu()
    {
        var root=new StackPanel{Width=Math.Min(412,SystemParameters.WorkArea.Width-44)};
        var caption=Text("Уровень доступа  ·  "+chat.Agent,13,"Muted",true);
        caption.Margin=new Thickness(12,5,12,6);root.Children.Add(caption);
        foreach(var option in choices)
        {
            var active=chat.Access==option.Access;
            var color=option.Access==AgentAccess.Full?"Warning":active?"Brand":"Ink";
            var row=new DockPanel();
            var icon=Icon(option.Glyph,color,17);
            icon.Margin=new Thickness(0,0,11,0);row.Place(icon,System.Windows.Controls.Dock.Left);
            var check=Icon(active?"\uE73E":"",color,14);
            check.Width=17;check.Margin=new Thickness(8,0,0,0);row.Place(check,System.Windows.Controls.Dock.Right);
            var text=new StackPanel();
            text.Children.Add(Text(option.Title,13.5,color,true));
            var description=Text(option.Detail,12.5,option.Access==AgentAccess.Full?"Warning":"Muted");
            description.LineHeight=17;description.Margin=new Thickness(0,3,0,0);
            text.Children.Add(description);row.Children.Add(text);
            var item=Btn("",()=>Select(option.Access));
            item.Content=row;item.Tag=option.Access;
            item.HorizontalContentAlignment=HorizontalAlignment.Stretch;item.Padding=new Thickness(11,8,11,8);
            if(active)item.Background=Paint("Quiet");
            AutomationProperties.SetName(item,option.Title+(active?" · выбран":""));
            AutomationProperties.SetHelpText(item,option.Detail);
            root.Children.Add(item);
        }
        var popup=new Popup{PlacementTarget=this,Placement=PlacementMode.Top,VerticalOffset=-4,StaysOpen=false,
            AllowsTransparency=true,Child=PanelBox(root,"Paper",6)};
        root.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){popup.IsOpen=false;Focus();e.Handled=true;}
            if(e.Key is Key.Down or Key.Up)
            {
                var buttons=root.Children.OfType<Button>().ToList();
                var current=buttons.FindIndex(b=>b.IsKeyboardFocusWithin);
                buttons[(current+(e.Key==Key.Down?1:-1)+buttons.Count)%buttons.Count].Focus();
                e.Handled=true;
            }
        };
        return popup;
    }
}
