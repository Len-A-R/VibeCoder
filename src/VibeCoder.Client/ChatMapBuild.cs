using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    readonly Dictionary<(IWorkspace Service,string Chat),MapAttachment> chatMaps=[];
    readonly Dictionary<(IWorkspace Service,string Chat),string> mapReports=[];
    Control MapRow((IWorkspace Service,string Chat) key)
    {
        var row=new Border();
        void Attach(MapAttachment? target)
        {
            host.CloseChooser();
            if(target==null)chatMaps.Remove(key);else chatMaps[key]=target;
            Draw();
        }
        void Pick()
        {
            if(service!=key.Service||host.service!=service||state?.Observer!=false)return;
            var choices=Stack();
            void Option(string caption,MapAttachment item)
            {
                var button=Click(caption,()=>Attach(item));
                button.HorizontalAlignment=button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                choices.Children.Add(button);
            }
            Option("＋  Создать новую карту",new(null));
            var available=host.state?.Boards??[];
            if(host.MapLinks.Active is {} panel&&available.Any(b=>b.Id==panel.Info?.Id))
            {
                if(MapAttachment.Active(panel,false) is {} map)Option("Активная карта · "+map.Caption.Short(30),map);
                if(MapAttachment.Active(panel,true) is {} branch)Option("Ветвь · "+branch.Branch,branch);
            }
            foreach(var info in available)Option("◇  "+info.Title.Short(48),new(info));
            host.Choose("Подключить карту",choices);
        }
        void Draw()
        {
            var target=chatMaps.GetValueOrDefault(key);
            var pick=Click("◇  "+(target?.Caption.Short(32)??"Подключить карту"),Pick);
            pick.Foreground=Accent;pick.Background=target==null?Paper:Tint;pick.MinHeight=26;
            pick.Padding=new Thickness(7,3);pick.HorizontalAlignment=HorizontalAlignment.Left;
            var remove=Click("×",()=>Attach(null));remove.IsVisible=target!=null;
            row.Child=Columns("*,Auto",pick,remove);
        }
        Draw();return row;
    }
    async Task BuildFromChat((IWorkspace Service,string Chat) key,MapAttachment target,string prompt,MapEngine engine,string level)
    {
        if(host.service!=key.Service||service!=key.Service||state?.Observer!=false||disposed)return;
        var history=selected==""?null:await Call(new("chat",Id:selected));
        if(service!=key.Service||host.service!=service||disposed)return;
        if(target.Info==null)
        {
            var info=await MapAttachment.Create(key.Service,prompt);
            if(host.service!=key.Service||host.state==null||disposed)return;
            host.state=host.state with{Boards=[info,..(host.state.Boards??[]).Where(b=>b.Id!=info.Id)]};
            target=new(info);chatMaps[key]=target;
        }
        var editor=await target.Open(async id=>{
            if(host.service!=key.Service||disposed)throw new IOException("Выбран другой проект.");
            var view=host.pages.OfType<WorkspaceView>().FirstOrDefault(w=>w.service==service&&w.tab==Maps&&w.selected==id);
            if(view==null)view=host.NewTab(true,Maps,true,document:id);else host.Activate(view,true);
            for(int i=0;i<60&&view.detail.Child is not BoardPanel;i++)await Task.Delay(50);
            return view.detail.Child as BoardPanel;
        });
        if(host.service!=key.Service||disposed)return;
        string context=string.Join("\n",(history?.Messages??[]).Where(e=>e.Role=="Вы"||e.Role==engine.Agent).TakeLast(12)
            .Select(e=>e.Role+": "+e.Text.Short(1500)));
        var result=await editor.BuildFromChat(new(engine,prompt,level,Scope:target.Scope,Context:context),researchMode);
        if(target.Scope>0)chatMaps.Remove(key);
        mapReports[key]="◇  "+target.Caption+"\n"+prompt.Short(240)+"\n"+result.Short(600);
        if(!disposed&&service==key.Service)
        {
            drafts.Remove(key.Chat);
            if((selected==""?"new":selected)==key.Chat)Chat();
        }
    }
}
