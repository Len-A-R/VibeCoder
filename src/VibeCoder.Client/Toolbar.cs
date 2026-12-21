using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    Control ChatLogo(string agent,string id,int size)
    {
        var logo=Logo(agent.ToLowerInvariant(),size);
        var chat=state?.Chats.FirstOrDefault(c=>c.Id==id);
        if(chat==null)return logo;
        bool waiting=chat.Prompt!=null||chat.Status=="Нужен ответ";
        if(!chat.Busy&&!waiting)return logo;
        var grid=new Grid{Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center};
        grid.Children.Add(logo);
        if(waiting)
        {
            grid.Children.Add(new Border{Background=Warn,Width=13,Height=13,CornerRadius=new CornerRadius(7),
                VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,-4,-4,0),
                Child=new TextBlock{Text="?",FontSize=10,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center}});
            return grid;
        }
        var spin=new RotateTransform();
        var arc=new Avalonia.Controls.Shapes.Path{Data=Geometry.Parse("M11 1 A10 10 0 0 1 21 11"),Width=22,Height=22,
            Margin=new Thickness(-4),Stroke=Accent,StrokeThickness=2,StrokeLineCap=PenLineCap.Round,
            RenderTransform=spin,RenderTransformOrigin=RelativePoint.Center};
        var ticker=new Avalonia.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
        ticker.Tick+=(_,_)=>spin.Angle=Environment.TickCount64%1050*360d/1050;
        arc.AttachedToVisualTree+=(_,_)=>ticker.Start();
        arc.DetachedFromVisualTree+=(_,_)=>ticker.Stop();
        grid.Children.Add(arc);return grid;
    }
    void DrawToolbar()
    {
        if(host!=this||disposed)return;
        var tools=Row();tools.Spacing=2;
        var title=Row(Logo("vibe",phone?25:28),Single("VibeCoder",17,Ink,true));title.Spacing=9;
        var brand=ToolButton(phone?Glyph(drawerOpen?10:9,Ink,19):shellSize<2?Logo("vibe",28):title,phone?"Меню проекта":"Главная",phone?TogglePanel:Home);
        var projects=Row();projects.Spacing=4;
        Button? active=null;
        if(!phone)
        {
            void Chip(string name,IWorkspace workspace)
            {
                bool current=workspace==service;
                var text=Single(name,13,current?Accent:Muted,current);text.MaxWidth=162;
                var button=ToolButton(text,name,()=>{if(service!=workspace)_=Run(()=>Use(workspace));},current);
                button.Padding=new Thickness(12,7);button.BorderThickness=new Thickness(0,0,0,2);
                button.BorderBrush=current?Accent:Brushes.Transparent;
                projects.Children.Add(button);
                if(current)active=button;
            }
            if(service is RemoteWorkspace remote&&remote.Projects is {} choices)
                foreach(var choice in choices)Chip(choice.Name,remote.Select(choice.Id));
            else foreach(var (folder,workspace) in folders)Chip(Path.GetFileName(folder),workspace);
        }
        var picker=ToolButton(Glyph(14,Muted,13),"Открытые проекты",ChooseProject);
        var file=ToolButton(Glyph(11),device?"Подключить компьютер":"Открыть папку",device?()=>OpenSettings("server"):OpenFolder);
        Control tabs;
        if(phone)
        {
            var name=Single(state?.Project??"VibeCoder",14,Ink,true);
            var projectLabel=Columns("Auto,*,Auto",Logo("vibe",22),name,Glyph(14,Muted,11));projectLabel.ColumnSpacing=5;
            var projectButton=ToolButton(projectLabel,"Проекты",ChooseProject);
            projectButton.Padding=new Thickness(3,5);
            projectButton.HorizontalAlignment=projectButton.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            tabs=projectButton;
        }
        else
        {
            var plus=Row(file,picker);plus.Spacing=0;
            tabs=Columns("*,Auto",Strip(projects),plus);
            if(active!=null)active.Loaded+=(_,_)=>active.BringIntoView();
        }
        foreach(string name in Protocol.Agents)
        {
            var logo=Logo(name.ToLowerInvariant(),21);
            var start=ToolButton(logo,
                "Новый диалог "+name,()=>StartAgent(name));
            start.IsEnabled=state?.Observer!=true;tools.Children.Add(start);
        }
        var note=ToolButton(Glyph(1,Ink),
            "Новая заметка · Ctrl+N",()=>{if(service==null)OpenSidebar(4);else NewTab(false,1,true);});
        note.IsEnabled=state?.Observer!=true;tools.Children.Add(note);
        if(!phone)
        {
            if(service!=null&&service==local)tools.Children.Add(ToolButton(Glyph(19,Ink),"Файловый менеджер",OpenManager));
            tools.Children.Add(ToolButton(Glyph(17),"Оформление",AppearanceMenu));
        }
        if(phone&&!portrait)tools.Children.Add(ToolButton(Glyph(13,Ink),"Настройки",SettingsMenu));
        if(phone&&Bounds.Width<380)
            foreach(Button button in tools.Children)button.Padding=new Thickness(5,6);
        var row=Columns("Auto,*,Auto",brand,tabs,tools);row.ColumnSpacing=phone?2:10;
        header.Child=row;
    }
    void SettingsMenu()
    {
        var items=Stack();
        void ItemButton(int glyph,string title,Action action)
        {
            var b=ToolButton(Row(Glyph(glyph,Accent),Text(title)),title,()=>{CloseChooser();action();});
            b.HorizontalAlignment=b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            items.Children.Add(b);
        }
        if(phone)ItemButton(HomePage,"Начало",Home);
        if(HasPresentationControl)ItemButton(24,"Пульт презентации",OpenPresentationRemote);
        ItemButton(17,"Оформление",AppearanceMenu);
        ItemButton(13,"MindMap",()=>Choose("Навигация и презентация",
            AnswerMapPane.SettingsFields(MapNavigationOptions.Current,MapNavigationOptions.Current.Save)));
        ItemButton(13,"Агенты и Jira",()=>OpenSettings("settings"));
        ItemButton(4,"Подключить компьютер",()=>OpenSettings("server"));
        ItemButton(18,"Подключения",()=>OpenSidebar(4));
        if(!device)
        {
            ItemButton(2,"Локальный Git",()=>OpenSettings("git-setup"));
            if(local!=null||sharing!=null)ItemButton(4,"Диспетчер устройств",()=>OpenSettings("share"));
        }
        if(service!=null&&PortableApp.Notifications!=null)
            ItemButton(7,subscription==null?"Включить уведомления":"Отключить уведомления",()=>_=Run(ToggleAlerts));
        Choose("Настройки",items);
    }
    void DrawDocumentBar()
    {
        var strip=Row();strip.Spacing=0;
        Button? active=null;
        foreach(var page in pages)
        {
            var view=page as WorkspaceView;
            bool shown=page==primary||wide&&page==secondary;
            string title=view?.Caption()??(page is Manager?"Файлы":"Терминал");
            var label=Single(title,13,shown?Accent:Muted,shown);
            label.MaxWidth=phone?125:190;
            var icon=view?.tab==0?ChatLogo(view.agent,view.selected,17):Glyph(page is Manager||view?.tab==Files?19:view?.tab==Maps?MapGlyph:view?.tab??16,shown?Accent:Muted,16);
            var button=ToolButton(Row(icon,label),title,()=>Activate(page));
            button.Padding=new Thickness(10,6,page==this?11:3,6);
            var row=Row(button);row.Spacing=0;
            if(page!=this)
            {
                var close=ToolButton(Glyph(15,Muted,11),"Закрыть вкладку",()=>CloseTab(page));
                close.Padding=new Thickness(8,6);row.Children.Add(close);
            }
            var item=Box(row,shown?Paper:Brushes.Transparent,0);
            item.CornerRadius=new CornerRadius(7,7,0,0);
            item.BorderThickness=new Thickness(1,1,1,0);item.BorderBrush=shown?Divider:Brushes.Transparent;
            item.Margin=new Thickness(1,3,1,0);
            strip.Children.Add(item);
            if(page==primary)active=button;
        }
        var actions=Row(addTab=ToolButton(Glyph(11,Ink),"Новая вкладка · Ctrl+T",ChooseTab));actions.Spacing=1;
        addTab.IsEnabled=service!=null;
        if(wide&&service!=null)
            actions.Children.Add(ToolButton(Glyph(12,secondary==null?Muted:Accent),"Разделить или объединить панели",()=>{
                if(secondary!=null){secondary=null;Mount();}
                else if(pages.LastOrDefault(x=>x!=primary) is {} next)Activate(next,true);
                else NewTab(true);
            },secondary!=null));
        if(!phone&&TerminalAvailable)actions.Children.Add(ToolButton(Glyph(16),"Терминал",()=>OpenTerminal(wide)));
        var menu=ToolButton(Glyph(14,Muted,13),"Все вкладки",()=>{
            var items=Stack();
            foreach(var p in pages)
            {
                string text=p is WorkspaceView w?w.Caption():p is Manager?"Файлы":"Терминал";
                var jump=ToolButton(Single(text),text,()=>{CloseChooser();Activate(p);},p==primary);
                jump.HorizontalAlignment=HorizontalAlignment.Stretch;
                items.Children.Add(jump);
            }
            Choose("Открытые вкладки",items);
        });
        actions.Children.Add(menu);
        var grid=new Grid();
        grid.Children.Add(new Border{Height=1,VerticalAlignment=VerticalAlignment.Bottom,Background=Divider});
        grid.Children.Add(Columns("*,Auto",Strip(strip),actions));
        tabBar.Padding=new Thickness(3,0,3,0);tabBar.Child=grid;
        if(active!=null)active.Loaded+=(_,_)=>active.BringIntoView();
    }
}
