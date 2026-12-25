using System.Text.Json;

namespace VibeCoder;

public partial class MainWindow
{
    // One UI dispatcher, store, document model and set of running agents for the entire process.
    sealed class ProjectSession
    {
        internal readonly Store Db=new(App.DataDir);
        internal readonly GitDiffSettings DiffSettings;
        internal readonly List<PageState> Pages;
        internal readonly ChatCatalog Catalog;
        internal readonly List<MainWindow> Windows=[];
        internal DeviceLink? Devices;
        internal Runtime.DevicePairing? Pairing;
        internal string PairingError="";
        internal long DeviceRevision;
        internal readonly Dictionary<string,FrameworkElement> SideViews=[];
        internal ProjectDrag? Drag;
        internal readonly HashSet<PageState> Dirty=[];
        internal readonly CancellationTokenSource AgentsLifetime=new();
        internal MainWindow Main=>Windows[0];
        internal MainWindow? OwnerOf(string folder)=>Windows.FirstOrDefault(w=>w.ownedProjects.Contains(LocalHistory.Normalize(folder)));
        internal MainWindow For(PageState page)=>OwnerOf(page.Folder)??Main;

        internal ProjectSession()
        {
            GitConfig.Current=GitConfig.Load(Db);
            DiffSettings=new GitDiffSettings(Db);
            Catalog=ChatCatalog.Load(Db);
            Pages=Db.Load();
            foreach(var page in Pages)Observe(page);
        }
        internal void Observe(PageState page)
        {
            foreach(var side in page.SideChats){side.MainChat=page;Observe(side);}
            page.PropertyChanged+=(_,args)=>{
                DeviceRevision++;
                if(args.PropertyName is "Busy" or "Waiting")
                {
                    foreach(var window in Windows)window.QueueNav();
                    RefreshSide(page);
                    return;
                }
                if(args.PropertyName is not ("Live" or "Activity" or "Subtitle" or "Caption"))Changed(page);
            };
            page.History.CollectionChanged+=(_,_)=>{
                if(page.Imported)page.Updated=DateTime.Now;
                RefreshSide(page);
                Changed(page);
            };
        }

        internal void Changed(PageState page)
        {
            if(page.Kind==Kind.Chat&&!Pages.Contains(page.MainChat??page))return;
            DeviceRevision++;
            if(Windows.Count==0)return;
            if(!page.Imported)page.Updated=DateTime.Now;
            page.Refresh();
            if(page.Kind is Kind.Chat or Kind.Note or Kind.Issue or Kind.Library or Kind.Result or Kind.ProjectFile or Kind.FileManager)
                Dirty.Add(page.MainChat??page);
            foreach(var window in Windows)
            {
                if(window.open.TryGetValue(page.Id,out var doc))window.RefreshHeader(doc,page);
                window.QueueNav();
            }
            Main.timer.Start();
        }
        void RefreshSide(PageState page)
        {
            if(page.MainChat is {} parent)
                foreach(var window in Windows)
                    if(window.open.GetValueOrDefault(parent.Id)?.Content is ChatPane pane)pane.Workspace?.RefreshHeaders();
        }
        internal void Flush()
        {
            if(Windows.Count==0)return;
            if(Dirty.Count>0)Db.SaveBatch(Dirty);
            Dirty.Clear();
            Db.Set("settings",JsonSerializer.Serialize(Main.Pref));
        }
    }

    readonly ProjectSession session;
    internal IEnumerable<PageState> Conversations=>StoredConversations.Where(c=>!Catalog.Trash.Contains((c.MainChat??c).Id));
    IEnumerable<PageState> StoredConversations
    {
        get
        {
            foreach(var page in Pages)
            {
                if(page.Kind!=Kind.Chat)continue;
                yield return page;
                foreach(var side in page.SideChats)yield return side;
            }
        }
    }

    internal PageState CreateSideChat(PageState parent,SideTab tab)
    {
        if(tab.Chat is {} existing)return existing;
        var side=new PageState{Kind=Kind.Chat,ParentChat=parent.Id,MainChat=parent,Folder=parent.Folder,
            Agent=parent.Agent,Direct=parent.Direct,Model=parent.Model,Effort=parent.Effort,Ticket=parent.Ticket,
            Title="Боковой чат · "+parent.Title.Short(48),Access=AgentAccess.ReadOnly};
        tab.Kind=SideKind.Chat;tab.Chat=side;
        Observe(side);
        Changed(side);
        return side;
    }
    internal FrameworkElement LiveSide(SideTab tab,Func<FrameworkElement> create)
    {
        if(!session.SideViews.TryGetValue(tab.Id,out var view))session.SideViews[tab.Id]=view=create();
        if(view.Parent is Panel old)old.Children.Remove(view);
        return view;
    }
    internal bool TerminalRunning(SideTab tab)=>session.SideViews.GetValueOrDefault(tab.Id) is TerminalPane {Running:true};
    internal void EndSide(SideTab tab)
    {
        if(session.SideViews.Remove(tab.Id,out var view)&&view is IDisposable disposable)disposable.Dispose();
    }
    internal GitDiffSettings DiffSettings=>session.DiffSettings;
    readonly HashSet<string> ownedProjects=new(FolderComparer);
    HashSet<PageState> dirty=>session.Dirty;
    void Observe(PageState page)=>session.Observe(page);
    internal void Changed(PageState page)=>session.Changed(page);
    internal void Flush()=>session.Flush();

    void InitializeTray()
    {
        if(!testing&&session.Main==this&&TrayIcon==null)
        {
            TrayIcon=new Tray(this);
            CloseWindowButton.ToolTip="Скрыть в трей · Shift + щелчок — выйти";
            TrayIcon.RememberState();
        }
    }
}
