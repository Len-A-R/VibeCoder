using System.Text.Json;

namespace VibeCoder;

public partial class MainWindow
{
    // Keep using the existing AvalonDock layout keys so old workspaces reopen in place.
    sealed record ProjectView(string Active,string Category,double Rail,bool Hidden,string Filter,int Agent,
        GitTarget? GraphTarget,Dictionary<string,bool> GitFolders,GitPanel.DraftState? GitDraft,string? Repository=null);

    internal static bool SameFolder(string a,string b)=>FolderComparer.Equals(a,b)||FolderComparer.Equals(LocalHistory.Normalize(a),LocalHistory.Normalize(b));
    string ProjectViewKey=>"project-view/"+Pref.Folder.ToUpperInvariant();

    void SaveProject()
    {
        if(Pref.Folder=="")return;
        if(!Pref.RailHidden&&Sidebar.ActualWidth>=205)Pref.Rail=Sidebar.ActualWidth;
        Pref.Active=CurrentPage?.Id??"";
        var expanded=gitExpanded.Where(pair=>SameFolder(pair.Key.Folder,GitScope))
            .ToDictionary(pair=>pair.Key.Key,pair=>pair.Value);
        var view=new ProjectView(Pref.Active,Pref.Category,Pref.Rail,Pref.RailHidden,Search.Text,ChatAgent.SelectedIndex,
            Graph?.Target,expanded,LocalChanges?.CaptureDraft(),GitScope);
        SaveLayout("~");
        Db.Set(ProjectViewKey,JsonSerializer.Serialize(view));
    }

    void LoadProject(bool startup=false)
    {
        StopExplorer();StopGitList();
        ResetRepositories();
        CreateDock();
        allHistory=false;chatSection=ChatSection.Dialogs;
        SetProjectVisibility();
        if(!HasProject)
        {
            autoFetch.Stop();
            Pref.Active="";RenderProjects();UpdateNav();return;
        }
        var view=Db.Get(ProjectViewKey) is {} json?JsonSerializer.Deserialize<ProjectView>(json):null;
        var active=view?.Active??(startup?Pref.Active:"");
        var section=view?.Category??(startup?Pref.Category:"chats");
        Pref.Category=categories.ContainsKey(section)?section:"chats";
        Pref.Rail=view?.Rail??(startup?Pref.Rail:264);
        Pref.RailHidden=view?.Hidden??(startup&&Pref.RailHidden);
        Search.Text=section=="results"?"":view?.Filter??"";
        ChatAgent.SelectedIndex=Math.Clamp(view?.Agent??0,0,ChatAgent.Items.Count-1);
        ListScroll.ScrollToHome();
        gitExpanded.Clear();
        bool sameRepo=SameFolder(view?.Repository??Pref.Folder,GitScope);
        if(!sameRepo&&Pref.Category=="git")Search.Clear();
        if(sameRepo&&view!=null)foreach(var pair in view.GitFolders)gitExpanded[(GitScope,pair.Key)]=pair.Value;
        SetSidebar();UpdateProject();
        if(!Restore("~"))Arrange([guide],false);
        if(sameRepo&&view?.GraphTarget!=null)Graph?.ShowHistory(view.GraphTarget);
        if(sameRepo&&view?.GitDraft!=null)LocalChanges?.RestoreDraftState(view.GitDraft);
        // AvalonDock activates each pane while building the restored visual tree.
        // Select the saved document after that pass, before a caller can open another tab.
        if(open.ContainsKey(active)&&Lookup(active) is {} page)
        {
            Dock.UpdateLayout();
            OpenRestored(page);
        }
        Pref.Active=CurrentPage?.Id??"";
        UpdateNav();
    }

    void OpenRestored(PageState page)
    {
        Open(page);
        int request=openRequest;
        var manager=Dock;
        Dispatcher.InvokeAsync(()=>{
            if(!stopping&&manager==Dock&&request==openRequest&&CurrentPage!=page&&open.ContainsKey(page.Id))Open(page);
        },System.Windows.Threading.DispatcherPriority.ContextIdle);
    }
}
