using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    readonly PageState graphPage=new(){Id="git-graph",Title="Граф коммитов",Kind=Kind.GitGraph};
    string? gitFolder;
    CancellationTokenSource? gitLoad;
    GitStatus? gitStatus;
    GitRefs? gitRefs;
    string gitMessage="";
    readonly Dictionary<(string Folder,string Key),bool> gitExpanded=[];
    readonly Dictionary<object,TreeViewItem> gitNodes=[];
    (GitStatus? Status,GitRefs? Refs,string Search,bool Dark,string Message)? gitRendered;

    GitGraph? Graph=>open.GetValueOrDefault(graphPage.Id)?.Content as GitGraph;
    GitGraph GraphView()
    {
        var view=new GitGraph(this,lifetime.Token);
        view.RefreshTree+=()=>{if(Pref.Category=="git"&&!Pref.RailHidden)RefreshGitList(false);};
        view.TargetChanged+=QueueNav;
        return view;
    }
    internal void OpenGraph(GitTarget? target=null)
    {
        Open(graphPage);
        Graph?.ShowHistory(target);
    }

    void StopGitList()
    {
        if(gitFolder==null)return;
        gitLoad?.Cancel();gitLoad?.Dispose();gitLoad=null;
        gitFolder=null;gitStatus=null;gitRefs=null;
        gitRendered=null;gitNodes.Clear();GitTree.Items.Clear();
    }

    void RefreshGitList(bool graph=true)
    {
        StopGitList();
        if(graph)Graph?.Reload();
        UpdateNav();
    }

    async Task LoadGitList(string folder)
    {
        StopGitList();
        gitFolder=folder;
        gitMessage="Поиск репозиториев…";
        gitLoad=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token=gitLoad.Token;
        try
        {
            var scope=await ResolveGitFolder(token);
            if(token.IsCancellationRequested||folder!=Pref.Folder)return;
            var status=await Task.Run(()=>ReadGitStatus(scope,token),token);
            if(token.IsCancellationRequested)return;
            gitStatus=status;
            var refs=await Task.Run(()=>ReadGitRefs(scope,token),token);
            if(token.IsCancellationRequested)return;
            gitRefs=refs;gitMessage="";
            if(!refs.Truncated&&Graph?.Target is {} target&&
                !refs.Branches.Concat(refs.Remotes).Concat(refs.Tags).Concat(refs.Stashes).Any(t=>t.Revision==target.Revision))
                Graph.ShowHistory(null);
        }
        catch(OperationCanceledException){return;}
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            gitMessage=ex is System.ComponentModel.Win32Exception {NativeErrorCode:2}
                ?"Git не найден. Установите Git и добавьте его в PATH.":ex.Message.Trim().Short();
        }
        if(!token.IsCancellationRequested)QueueNav();
    }

    static string GitGroupTitle(GitGroup group)=>group switch
    {
        GitGroup.Conflict=>"Конфликты",GitGroup.Staged=>"В индексе",
        GitGroup.Working=>"Рабочая папка",_=>"Новые файлы"
    };

    bool gitOffered;
    void ShowGitList(string term)
    {
        if(WindowsComponents.Light&&!testing&&!gitOffered)
        {
            gitOffered=true;
            if(WindowsComponents.VersionOf(ComponentKind.Git)==null)
                Dispatcher.InvokeAsync(()=>{
                    if(!stopping&&Pref.Category=="git"&&ComponentSetup.Ensure(this,ComponentKind.Git))RefreshGitList();
                });
        }
        if(gitFolder!=Pref.Folder)_=LoadGitList(Pref.Folder);
        GitToolbar.IsEnabled=gitStatus!=null&&!GitRunning;
        var state=(gitStatus,gitRefs,term,Pref.Dark,gitMessage);
        if(gitRendered!=state)
        {
            gitRendered=state;
            gitNodes.Clear();GitTree.Items.Clear();
            if(gitStatus!=null)BuildGitTree(gitStatus,gitRefs,term);
            if(gitMessage!="")GitHint(gitMessage);
        }
        object? selected=Dock.ActiveContent switch
        {
            GitGraph g=>(object?)g.Target??"history",
            GitPanel p=>(object?)p.Selection??"changes",_=>null
        };
        if(selected!=null&&gitNodes.TryGetValue(selected,out var item))item.IsSelected=true;
        else if(GitTree.SelectedItem is TreeViewItem old)old.IsSelected=false;
    }

    void GitHint(string text)
    {
        var hint=Text(text,13,"Muted");hint.Margin=new Thickness(4,8,4,8);
        hint.MaxWidth=Math.Max(132,GitTree.ActualWidth-45);
        GitTree.Items.Add(hint);
        if(CurrentRepository==null&&catalogTask?.IsCompletedSuccessfully==true&&gitStatus==null&&text!="Поиск репозиториев…")
        {
            var init=Btn("Создать репозиторий…",()=>CreateRepository(false),"Tile");
            init.Margin=new Thickness(0,0,0,5);
            GitTree.Items.Add(init);
            GitTree.Items.Add(Btn("Клонировать…",()=>CreateRepository(true),"Tile"));
        }
    }

    TreeViewItem GitNode(ItemCollection items,string name,string icon,object key,Action? action=null,
        int? count=null,string? tip=null,bool current=false,string? mark=null,string color="Muted")
    {
        var node=new TreeViewItem{Style=(Style)FindResource("FileNode"),Tag=key,ToolTip=tip??name};
        var row=new DockPanel{Background=Brushes.Transparent,MinHeight=22,Cursor=Cursors.Hand};
        if(icon!="")row.Place(new Image{Source=TabIcon(icon),Width=15,Height=15,Margin=new Thickness(0,0,7,0)},System.Windows.Controls.Dock.Left);
        if(count!=null||mark!=null||current)
        {
            var caption=mark??count?.ToString()??"";
            if(current)caption=caption==""?"✓":caption+"  ✓";
            var badge=Text(caption,12,current?"Brand":color,true);
            badge.Margin=new Thickness(6,0,7,0);
            row.Place(badge,System.Windows.Controls.Dock.Right);
        }
        var label=Text(name,13,current?"Brand":"Ink",current||count!=null||key is "history");
        label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
        row.Children.Add(label);node.Header=row;
        AutomationProperties.SetName(node,name);
        void Activate()
        {
            if(action!=null)action();
            else node.IsExpanded=!node.IsExpanded;
        }
        row.MouseLeftButtonDown+=(_,e)=>{
            e.Handled=true;node.Focus();node.IsSelected=true;
            if(e.ClickCount==1)Activate();
        };
        node.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&node.IsSelected){e.Handled=true;Activate();}};
        if(action!=null)gitNodes[key]=node;
        items.Add(node);
        return node;
    }

    // Large repositories can have thousands of refs. Materialize a folder only when it opens.
    void GitChildren(TreeViewItem node,string key,bool expanded,bool filtering,Action<ItemCollection> fill)
    {
        var id=(GitScope,key);
        node.Items.Add("…");
        bool loaded=false;
        node.Expanded+=(_,e)=>{
            if(e.OriginalSource!=node)return;
            if(!filtering)gitExpanded[id]=true;
            if(loaded)return;
            loaded=true;node.Items.Clear();fill(node.Items);
        };
        node.Collapsed+=(_,e)=>{if(e.OriginalSource==node&&!filtering)gitExpanded[id]=false;};
        if(filtering||gitExpanded.GetValueOrDefault(id,expanded))node.IsExpanded=true;
    }

    void BuildGitTree(GitStatus status,GitRefs? refs,string term)
    {
        bool filter=term!="";
        bool Match(string? text)=>text?.Contains(term,StringComparison.OrdinalIgnoreCase)==true;
        var roots=GitTree.Items;
        var changes=status.Changes.Where(f=>Match(f.Path)||Match(f.From)).ToList();
        if(!filter||changes.Count>0)
        {
            var change=GitNode(roots,"Изменения","document","changes",()=>OpenGit(null),changes.Count,
                changes.Count==0?"Нет изменений.":"Все изменения Git");
            GitMenu(change,m=>{
                ProgressMenu(m);
                m.Entry("Локальные изменения",()=>OpenGit(null));
                m.Entry("Отложить изменения…",()=>RunGitAction("Stash"),status.Head!="");
                m.Entry("Обновить",()=>CategoryCommand(CategoryAction,new()));
            });
            if(changes.Count>0)GitChildren(change,"changes",false,filter,children=>{
                foreach(var group in changes.GroupBy(f=>f.Group).OrderBy(g=>g.Key))
                {
                    var prefix="changes/"+group.Key;
                    var section=GitNode(children,GitGroupTitle(group.Key),"",prefix,count:group.Count());
                    GitMenu(section,m=>FolderMenu(m,section,prefix));
                    GitChildren(section,prefix,true,filter,files=>Paths(files,prefix,group.Select(f=>(f.Path,(object)f)),true));
                }
            });
        }
        if(!filter)
        {
            var history=GitNode(roots,"Все коммиты","branch","history",()=>OpenGraph());
            GitMenu(history,m=>{
                m.Entry("Открыть граф коммитов",()=>OpenGraph());
                if(CurrentRepository is {} repo&&RepositoryLabel!="")m.Entry("Открыть как отдельный проект",()=>Switch(repo.Root));
                m.Entry("Обновить",()=>RefreshGitList());
                m.Line();BranchGroupMenu(m);
            });
        }
        if(status.Truncated||refs?.Truncated==true)GitHint("Git вернул неполный список.");
        if(refs==null)return;

        void Paths(ItemCollection items,string key,IEnumerable<(string Path,object Item)> entries,bool expand)
        {
            var groups=entries.GroupBy(x=>x.Path.Split('/',2)[0],StringComparer.Ordinal);
            if(key!="tags"&&!key.StartsWith("tags/"))
                groups=groups.OrderByDescending(g=>g.Any(v=>v.Path.Contains('/'))).ThenBy(g=>g.Key,StringComparer.OrdinalIgnoreCase);
            foreach(var group in groups)
            {
                var nested=group.Where(v=>v.Path.Contains('/')).ToList();
                if(nested.Count>0)
                {
                    var prefix=key+"/"+group.Key;
                    var folder=GitNode(items,group.Key,"folder",prefix);
                    GitMenu(folder,m=>FolderMenu(m,folder,prefix));
                    var active=nested.Any(v=>v.Item is GitTarget t&&t.Revision=="refs/heads/"+status.Branch);
                    GitChildren(folder,prefix,expand||active,filter,child=>Paths(child,prefix,
                        nested.Select(v=>(v.Path[(group.Key.Length+1)..],v.Item)),expand));
                }
                foreach(var (_,value) in group.Where(v=>!v.Path.Contains('/')))
                {
                    if(value is GitChange file)GitFileNode(items,group.Key,file);
                    if(value is GitTarget target)
                    {
                        bool local=target.Revision.StartsWith("refs/heads/");
                        bool tag=target.Revision.StartsWith("refs/tags/");
                        var tracking=local?refs?.Tracking.GetValueOrDefault(target.Name):null;
                        var node=GitNode(items,group.Key,tag?"tag":"branch",target,()=>{
                            if(tag)UseTag(target.Name);
                            OpenGraph(target);
                        },
                            tip:tracking?.Hint??target.Name,current:local&&target.Name==status.Branch,
                            mark:tracking?.Badge,color:"Brand");
                        if(tag)GitMenu(node,m=>TagMenu(m,target));
                        else if(refs!=null)GitMenu(node,m=>BranchMenu(m,target,refs,status));
                    }
                }
            }
        }

        var locals=refs.Branches.Where(b=>Match(b.Name)).ToList();
        bool unborn=!refs.Branches.Any(b=>b.Name==status.Branch)&&Match(status.Branch);
        if(!filter||locals.Count>0||unborn)
        {
            var section=GitNode(roots,"Ветки","branch","heads",count:locals.Count+(unborn?1:0));
            GitMenu(section,BranchGroupMenu);
            GitChildren(section,"heads",true,filter,items=>{
                if(unborn)
                {
                    var head=GitNode(items,status.Branch,"branch","head",()=>OpenGraph(),current:true);
                    GitMenu(head,m=>{
                        ProgressMenu(m);
                        m.Entry("Локальные изменения",()=>OpenGit(null));
                        m.Entry("Копировать имя",()=>Clipboard.SetText(status.Branch),shortcut:"Ctrl+C");
                    });
                }
                Paths(items,"heads",locals.Select(t=>(t.Name,(object)t)),false);
            });
        }

        var remote=refs.Remotes.Where(r=>Match(r.Name)).ToList();
        var servers=refs.Servers.Concat(remote.Select(r=>r.Name.Split('/')[0])).Distinct()
            .Where(s=>Match(s)||remote.Any(r=>r.Name.StartsWith(s+"/",StringComparison.Ordinal))).ToList();
        if(!filter||servers.Count>0)
        {
            var section=GitNode(roots,"Удалённые","remote","remote",count:servers.Count);
            GitMenu(section,menu=>RemoteMenu(menu,null));
            if(servers.Count>0)GitChildren(section,"remote",true,filter,items=>{
                foreach(var server in servers)
                {
                    var group=remote.Where(r=>r.Name.StartsWith(server+"/",StringComparison.Ordinal)).ToList();
                    var key="remote/"+server;
                    var node=GitNode(items,server,"remote",key,count:group.Count);
                    GitMenu(node,menu=>RemoteMenu(menu,server));
                    if(group.Count>0)GitChildren(node,key,false,filter,nodes=>Paths(nodes,key,
                        group.Select(r=>(r.Name[(server.Length+1)..],(object)r)),false));
                }
            });
        }
        var tags=SortedTags(refs.Tags.Where(t=>Match(t.Name))).ToList();
        if(!filter||tags.Count>0)
        {
            var section=GitNode(roots,"Теги","tag","tags",count:tags.Count);
            GitMenu(section,m=>TagMenu(m,null));
            if(tags.Count>0)GitChildren(section,"tags",false,filter,nodes=>Paths(nodes,"tags",tags.Select(t=>(t.Name,(object)t)),false));
        }
        var stash=refs.Stashes.Where(s=>Match(s.Name)).ToList();
        if(!filter||stash.Count>0)
        {
            var section=GitNode(roots,"Отложенные","stash","stash",count:stash.Count,tip:"Отложенные изменения · git stash");
            GitMenu(section,m=>{
                m.Entry("Отложить изменения…",()=>RunGitAction("Stash"),status.Head!="");
                m.Entry("Обновить",()=>RefreshGitList());
            });
            if(stash.Count>0)GitChildren(section,"stash",false,filter,nodes=>{
                foreach(var item in stash)
                {
                    var node=GitNode(nodes,item.Name,"stash",item,()=>OpenGraph(item));
                    GitMenu(node,m=>{
                        m.Entry("Показать в графе",()=>OpenGraph(item));
                        m.Entry("Применить и оставить в списке",()=>RunGitAction("Apply",item));
                        m.Entry("Копировать хеш",()=>Clipboard.SetText(item.Revision),shortcut:"Ctrl+C");
                    });
                }
            });
        }
        var modules=refs.Modules.Where(m=>Match(Path.GetFileName(m))).ToList();
        if(!filter||modules.Count>0)
        {
            var section=GitNode(roots,"Подмодули","directory","modules",count:modules.Count);
            GitMenu(section,m=>ModuleMenu(m,null,modules.Count>0));
            if(modules.Count>0)GitChildren(section,"modules",false,filter,nodes=>{
                foreach(var module in modules)
                {
                    var node=GitNode(nodes,Path.GetFileName(module),"folder",module,()=>OpenModule(module),tip:module);
                    GitMenu(node,m=>ModuleMenu(m,module,true));
                }
            });
        }
        if(roots.Count==0)GitHint("Совпадений нет.");
    }

    void GitFileNode(ItemCollection items,string name,GitChange file)
    {
        var path=file.From==null?file.Path:file.From+" → "+file.Path;
        string color=file.Code switch{'A' or '?'=>"Green",'D' or 'U'=>"Error",'R' or 'C'=>"Brand",_=>"Warning"};
        var node=GitNode(items,name,"document",file,()=>{
            if(file.Group==GitGroup.Untracked)OpenUntracked(file.Path);
            else OpenGit(file);
        },tip:GitGroupTitle(file.Group)+" · "+path,mark:file.Code.ToString(),color:color);
        GitMenu(node,m=>{
            m.Entry("Сравнить изменения",()=>OpenGit(file));
            if(CurrentRepository is {} repo)ExternalToolsMenu(m,repo.Root,file);
            m.Entry("Открыть файл",()=>OpenUntracked(file.Path),file.Code!='D');
            m.Entry("Копировать путь",()=>Clipboard.SetText(file.Path),shortcut:"Ctrl+C");
        });
    }
}
