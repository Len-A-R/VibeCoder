using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    const int HomePage=5,Stars=6,Running=7,SearchPage=8,Files=9,Maps=10,MapGlyph=24;
    static readonly string[] Labels=["Диалоги","Заметки","Git","Jira","Подключения","Начало","Избранное","Агенты","Поиск","Проводник","Карты"];
    static readonly string[] Icons=[
        "M5 4H19Q21 4 21 6V16Q21 18 19 18H10L5 21V18Q3 18 3 16V6Q3 4 5 4 M7 9H17 M7 13H14",
        "M6 3H18Q20 3 20 5V15L14 21H6Q4 21 4 19V5Q4 3 6 3ZM14 21V15H20M8 8H16M8 12H13",
        "M6 3V15M9 18A3 3 0 1 1 3 18A3 3 0 1 1 9 18ZM21 6A3 3 0 1 1 15 6A3 3 0 1 1 21 6ZM18 9Q18 17 9 18",
        "M10 4H6Q3 4 3 7V18Q3 21 6 21H17Q20 21 20 18V12M7 11L11 15L21 4",
        "M3 3H21V15H12M3 3V15H7M12 19H21V9H12ZM2 19H7",
        "M3 11L12 3L21 11M5 10V21H10V15H14V21H19V10",
        "M12 2L15 9L22 10L17 15L18 22L12 18L6 22L7 15L2 10L9 9Z",
        "M2 12H7L10 4L14 20L17 12H22",
        "M17 10A7 7 0 1 1 3 10A7 7 0 1 1 17 10M15 15L21 21",
        "M4 6H20M4 12H20M4 18H20",
        "M14 4L6 12L14 20",
        "M4 12H20M12 4V20",
        "M3 5H21V19H3ZM12 5V19",
        "M3 6H8M12 6H21M3 12H15M19 12H21M3 18H6M10 18H21M8 4H12V8H8ZM15 10H19V14H15ZM6 16H10V20H6Z",
        "M5 8L12 15L19 8",
        "M6 6L18 18M6 18L18 6",
        "M4 5L11 12L4 19M13 19H21",
        "M18 10A7 7 0 1 0 11 19H15Q17 19 16 17Q14 14 17 14H19Q22 14 21 10Q19 3 12 3M7 10H8M10 7H11M15 7H16",
        "M5 4H19Q21 4 21 6V18Q21 20 19 20H5Q3 20 3 18V6Q3 4 5 4M9 4V20",
        "M4 7H9L11 4H20V19H4ZM4 10H20",
        "M5 12L10 17L20 6",
        "M4 8H15V21H4ZM8 3H20V16H18",
        "M12 20V4M5 11L12 4L19 11",
        "M4 4H20V20H4Z",
        "M8 3H16V9H8Z M12 9V13 M5 16V13H19V16 M2 16H8V21H2Z M16 16H22V21H16Z"
    ];
    static Control Glyph(int i,IBrush? ink=null,int size=17)
    {
        var icon=Symbol(i,ink??Muted);icon.Width=icon.Height=size;return icon;
    }
    static Button ToolButton(object child,string hint,Action run,bool active=false)
    {
        var b=Click(child,run);
        b.Background=active?Tint:Brushes.Transparent;b.MinHeight=33;b.Padding=new Thickness(8,6);
        b.Foreground=active?Accent:Ink;ToolTip.SetTip(b,hint);
        Avalonia.Automation.AutomationProperties.SetName(b,hint);
        return b;
    }
    static ScrollViewer Strip(Control content)
    {
        var scroll=new ScrollViewer{Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        scroll.PointerWheelChanged+=(_,e)=>{if(e.Delta.Y!=0)scroll.Offset=new Vector(scroll.Offset.X-e.Delta.Y*90,0);};
        return scroll;
    }
    readonly Border sideSlot=new(),documents=new(),bottomBar=new(),phoneBar=new();
    readonly GridSplitter handle=new(){Background=Brushes.Transparent,ResizeDirection=GridResizeDirection.Columns,
        HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
    bool phone,portrait,collapsed,drawerOpen;
    int section;
    double sidebarWidth=266;
    int shellSize;
    void InitShell()
    {
        phone=compact;
        nav.Background=BackgroundColor;sideSlot.Background=Panel;
        Frame(nav);Frame(sideSlot);
        header.Background=BackgroundColor;header.Padding=new Thickness(9,6);
        var documentStack=Rows("Auto,*",tabBar,workArea);documentStack.RowSpacing=0;
        documents.Child=documentStack;documents.Background=Paper;documents.ClipToBounds=true;
        Frame(documents);tabBar.Background=BackgroundColor;
        tabBar.CornerRadius=new CornerRadius(8,8,0,0);
        layout.Margin=new Thickness(6,0,6,0);
        phoneBar.Background=BackgroundColor;phoneBar.BorderBrush=Divider;
        phoneBar.BorderThickness=new Thickness(0,1,0,0);phoneBar.Padding=new Thickness(5,3);
        var root=Rows("Auto,*,Auto,Auto",header,layout,bottomBar,phoneBar);root.RowSpacing=0;
        Grid.SetRowSpan(chooser,4);root.Children.Add(chooser);Content=root;
        if(device)AttachedToVisualTree+=(_,_)=>{
            if(TopLevel.GetTopLevel(this) is not {} top||top.InputPane is not {} keyboard)return;
            void Inset(double height)
            {
                double offset=height>0?height+4:0;
                if(keyboardOpen&&offset==0)keyboardClosed=Environment.TickCount64;
                keyboardOpen=offset>0;
                var bars=PortableApp.SystemBars?.Invoke()??default;
                root.Margin=new Thickness(bars.Left,bars.Top,bars.Right,bars.Bottom+Math.Min(offset,Math.Max(0,Bounds.Height-110)));
                bool shortView=keyboardOpen&&Bounds.Height-offset<330;
                phoneBar.IsVisible=phone&&!keyboardOpen;
                bottomBar.IsVisible=!keyboardOpen;
                header.IsVisible=tabBar.IsVisible=!shortView;
            }
            void Sync()
            {
                if(PortableApp.KeyboardHeight is {} read)Inset(read());
                else Inset(keyboard.State==InputPaneState.Open?keyboard.OccludedRect.Height:0);
            }
            keyboard.StateChanged+=(_,_)=>{
                Sync();
                DispatcherTimer.RunOnce(Sync,TimeSpan.FromMilliseconds(325));
            };
            SizeChanged+=(_,_)=>Dispatcher.UIThread.Post(Sync);
            if(PortableApp.KeyboardHeight!=null)timer.Tick+=(_,_)=>Sync();
        };
        if(compact&&!OperatingSystem.IsAndroid())AttachedToVisualTree+=(_,_)=>{
            if(TopLevel.GetTopLevel(this) is {} top)top.BackRequested+=(_,args)=>args.Handled=PortableApp.MapBack?.Invoke()??GoBack();
        };
        handle.DragCompleted+=(_,_)=>{sidebarWidth=Math.Clamp(sideSlot.Bounds.Width,218,440);SaveAppearance();};
        SizeChanged+=(_,e)=>{
            var width=e.NewSize.Width;
            var level=compact||width<740?0:width<970?1:width<1160?2:3;
            var split=!compact&&width>=1070;
            var vertical=level==0&&(PortableApp.Portrait?.Invoke()??(e.NewSize.Height>=width));
            var resize=level!=shellSize||phone!=(level==0)||wide!=split||portrait!=vertical;
            if(portrait!=vertical&&chooser.IsVisible&&chooser.Tag as string=="categories")CloseChooser();
            portrait=vertical;
            phone=level==0;wide=split;shellSize=level;
            if(resize)Mount();
            DrawToolbar();
        };
        KeyDown+=(_,e)=>{
            if(!OperatingSystem.IsAndroid()&&e.Key==Key.Escape&&(chooser.IsVisible||drawerOpen))
            {CloseChooser();drawerOpen=false;DrawShell();e.Handled=true;return;}
            if(e.KeyModifiers==(KeyModifiers.Control|KeyModifiers.Shift)&&e.Key is Key.E or Key.G)
            {ChooseSection(e.Key==Key.E?Files:2);e.Handled=true;return;}
            if(e.KeyModifiers==KeyModifiers.Control)
            {
                if(e.Key==Key.B)TogglePanel();
                else if(e.Key==Key.T)ChooseTab();
                else if(e.Key==Key.W&&primary!=null)CloseTab(primary);
                else if(e.Key==Key.K)OpenSidebar(SearchPage);
                else if(e.Key==Key.M)OpenSidebar(Running);
                else if(e.Key==Key.N&&state is {Observer:false})NewTab(false,1,true);
                else if(e.Key is Key.D1 or Key.D2 or Key.D3)StartAgent(Protocol.Agents[e.Key-Key.D1]);
                else return;
                e.Handled=true;
            }
        };
        DrawToolbar();
    }
    bool keyboardOpen;
    long keyboardClosed;
    public bool GoBack()
    {
        if(keyboardOpen||keyboardClosed>0&&Environment.TickCount64-keyboardClosed<400)return true;
        if(chooser.IsVisible)CloseChooser();
        else if(drawerOpen&&section==0&&state?.Library!=null&&(ChatViewState.Focus!=""||ChatViewState.Section!=ChatSection.Dialogs))
            FocusFolder("");
        else if(drawerOpen)TogglePanel();
        else if(primary is WorkspaceView view&&view.gallery.IsVisible)view.CloseGallery();
        else if(primary is WorkspaceView {tab:Maps,detail.Child:BoardPanel {Pane:{} editor}}&&editor.Dismiss())return true;
        else if(primary is WorkspaceView {tab:0,filePane.IsVisible:true} chat)
        {
            if(chat.filePane.Child is not AnswerMapPane map||!map.Dismiss())chat.CloseReference();
        }
        else if(primary is WorkspaceView document&&document.repositoryView!=null)document.BackToOverview();
        else if(primary!=this)Activate(this);
        else if(tab!=HomePage)Home();
        else return false;
        return true;
    }
    void TogglePanel()
    {
        if(phone){drawerOpen=!drawerOpen;if(drawerOpen)DrawList();}
        else {collapsed=!collapsed;SaveAppearance();}
        DrawShell();
    }
    void OpenSidebar(int target)
    {
        if(host!=this){host.OpenSidebar(target);return;}
        section=target;
        if(phone)drawerOpen=true;else collapsed=false;
        DrawList();DrawShell();
    }
    void ChooseSection(int target)
    {
        if(target==HomePage){Home();return;}
        if(section==target&&(phone?drawerOpen:!collapsed)){TogglePanel();return;}
        if(target is 2 or 3)
        {
            if(pages.OfType<WorkspaceView>().FirstOrDefault(w=>w.tab==target) is {} view)Activate(view);
            else NewTab(false,target);
        }
        OpenSidebar(target);
    }
    void DrawShell()
    {
        if(host!=this||disposed)return;
        var rail=new StackPanel{Spacing=3};
        int[] categories=[0,Files,2,1,3,Maps,Stars,Running,SearchPage];
        Button Link(int index)
        {
            bool active=section==index&&(phone?drawerOpen||primary is WorkspaceView {tab:not HomePage}:!collapsed);
            bool waiting=index==Running&&state?.Chats.Any(x=>x.Prompt!=null)==true;
            var b=ToolButton(Glyph(index==Files?19:index==Maps?MapGlyph:index,waiting?Warn:active?Accent:Muted,19),Labels[index],()=>ChooseSection(index),active);
            if(phone)
            {
                b.HorizontalAlignment=HorizontalAlignment.Stretch;b.Height=44;
                b.Margin=new Thickness(1,0);b.Padding=new Thickness(0);
            }
            else b.Width=b.Height=40;
            b.IsEnabled=state!=null||index is 4 or HomePage;
            return b;
        }
        if(phone)DrawToolbar();
        phoneBar.IsVisible=phone&&!keyboardOpen;
        if(phone)
        {
            var buttons=new UniformGrid{Rows=1,Columns=portrait?6:categories.Length};
            foreach(int i in portrait?categories[..5]:categories)buttons.Children.Add(Link(i));
            if(portrait)
            {
                bool moreActive=drawerOpen&&section is Maps or Stars or Running or SearchPage;
                var dots=Row();dots.Spacing=3;
                for(int i=0;i<3;i++)dots.Children.Add(new Border{Width=4,Height=4,CornerRadius=new CornerRadius(2),Background=moreActive?Accent:Muted});
                var more=ToolButton(dots,"Ещё",MoreCategories,moreActive);more.Tag="more";
                more.HorizontalAlignment=HorizontalAlignment.Stretch;more.Height=44;
                buttons.Children.Add(more);
            }
            phoneBar.Child=buttons;
        }
        else
        {
            foreach(int i in categories)if(i!=Running)rail.Children.Add(Link(i));
            var fold=ToolButton(Glyph(!collapsed?10:9),"Боковая панель · Ctrl+B",TogglePanel);fold.Width=40;
            var settingsButton=ToolButton(Glyph(13,Muted,19),"Настройки",SettingsMenu);
            settingsButton.Width=settingsButton.Height=40;
            var ends=Stack(Link(4),Link(HomePage),Link(Running),settingsButton);ends.Spacing=2;
            nav.Child=Rows("Auto,*,Auto",fold,Scroll(rail),ends);
            nav.Padding=new Thickness(4);nav.Width=50;nav.HorizontalAlignment=HorizontalAlignment.Left;
        }
        sideSlot.Child=null;
        var active=primary as WorkspaceView;
        if(active?.tab!=section&&wide&&secondary is WorkspaceView other&&other.tab==section)active=other;
        if(section is 2 or 3&&active?.tab==section)sideSlot.Child=active.list;
        else sideSlot.Child=list;
        layout.Children.Clear();
        bool visible=phone?drawerOpen:!collapsed;
        nav.IsVisible=!phone;sideSlot.IsVisible=visible;
        sideSlot.MaxWidth=phone?double.PositiveInfinity:440;
        layout.ColumnDefinitions=new ColumnDefinitions(phone?"*":visible?"50,6,266,6,*":"50,6,*");
        if(!phone&&visible)
        {
            var side=layout.ColumnDefinitions[2];
            side.MinWidth=218;side.MaxWidth=Math.Min(440,Math.Max(218,Bounds.Width-(wide&&secondary!=null?785:505)));
            side.Width=new GridLength(Math.Min(side.MaxWidth,sidebarWidth));
        }
        void Place(Control control,int column,int span=1)
        {Grid.SetColumn(control,column);Grid.SetColumnSpan(control,span);layout.Children.Add(control);}
        documents.IsVisible=!phone||!drawerOpen;
        Place(documents,phone?0:visible?4:2);
        if(!phone)Place(nav,0);
        Place(sideSlot,phone?0:2);
        if(visible&&!phone)Place(handle,3);
        if(bottomBar.Child!=null){UpdateConnectionLabel();return;}
        connectionLabel=Single("",11.5,Muted,true);UpdateConnectionLabel();
        var connect=ToolButton(connectionLabel,"Подключения",()=>OpenSidebar(4));connect.Padding=new Thickness(5,1);connect.MinHeight=22;
        bottomBar.Child=Columns("Auto,*",connect,notice);bottomBar.Padding=new Thickness(8,1);
    }
    void MoreCategories()
    {
        var items=new StackPanel{Spacing=3};
        foreach(int i in new[]{Maps,Stars,Running,SearchPage})
        {
            var button=ToolButton(Row(Glyph(i==Maps?MapGlyph:i,Accent,19),Text(Labels[i],15,Ink,true)),Labels[i],()=>{
                CloseChooser();OpenSidebar(i);
            },drawerOpen&&section==i);
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment=HorizontalAlignment.Left;
            button.MinHeight=48;button.Tag=i;
            items.Children.Add(button);
        }
        if(HasPresentationControl)
        {
            var remote=ToolButton(Row(Glyph(MapGlyph,Accent),Text("Пульт презентации",15,Ink,true)),"Пульт презентации",OpenPresentationRemote);
            remote.HorizontalAlignment=remote.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            remote.MinHeight=48;items.Children.Add(remote);
        }
        var settingsButton=ToolButton(Row(Glyph(13,Accent,19),Text("Настройки",15,Ink,true)),"Настройки",()=>{
            CloseChooser();SettingsMenu();
        });
        settingsButton.HorizontalAlignment=HorizontalAlignment.Stretch;
        settingsButton.HorizontalContentAlignment=HorizontalAlignment.Left;
        settingsButton.MinHeight=48;
        items.Children.Add(settingsButton);
        Choose("Ещё",items,true);
    }
    void Home()
    {
        CloseChooser();Activate(this);Navigate(HomePage);drawerOpen=false;DrawShell();
    }
    void OpenSettings(string id)
    {
        if(host!=this){host.OpenSettings(id);return;}
        CloseChooser();Activate(this);Navigate(4);Show(id);
    }
    void StartAgent(string provider)
    {
        if(service==null){OpenSidebar(4);return;}
        if(state?.Observer==true){Notice("У этого устройства доступ только для просмотра.",true);return;}
        NewTab(false,0,true,provider);
    }
    void OpenDocument(int kind,string id)
    {
        if(host!=this){host.OpenDocument(kind,id);return;}
        if(pages.OfType<WorkspaceView>().FirstOrDefault(w=>w.tab==kind&&w.selected==id&&w.showDetail) is {} opened)
        {Activate(opened);return;}
        NewTab(false,kind,true,document:id);
    }
    void OpenFolder()=>_=Run(async ()=>{
        var top=TopLevel.GetTopLevel(this);
        if(top==null)return;
        var chosen=await top.StorageProvider.OpenFolderPickerAsync(new(){Title="Папка проекта"});
        if(chosen.FirstOrDefault()?.TryGetLocalPath() is {} dir)await Local(dir);
    });
}
