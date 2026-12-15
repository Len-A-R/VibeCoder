using System.Text.Json;

namespace VibeCoder;

public partial class MainWindow
{
    string TagOrderKey=>"git-tags/order/"+Pref.Folder.ToUpperInvariant();
    string RecentTagsKey=>"git-tags/recent/"+Pref.Folder.ToUpperInvariant();
    string TagOrder=>Db.Get(TagOrderKey)??"asc";
    List<string> RecentTags()=>JsonSerializer.Deserialize<List<string>>(Db.Get(RecentTagsKey)??"[]")??[];

    IEnumerable<GitTarget> SortedTags(IEnumerable<GitTarget> tags)
    {
        switch(TagOrder)
        {
            case "desc":return tags.OrderByDescending(t=>t.Name,StringComparer.OrdinalIgnoreCase);
            case "recent":
                var ranks=RecentTags().Select((name,i)=>(name,i)).ToDictionary(x=>x.name,x=>x.i);
                return tags.OrderBy(t=>ranks.GetValueOrDefault(t.Name,int.MaxValue));
            default:return tags.OrderBy(t=>t.Name,StringComparer.OrdinalIgnoreCase);
        }
    }

    void UseTag(string name)
    {
        var recent=RecentTags();
        recent.Remove(name);recent.Insert(0,name);
        Db.Set(RecentTagsKey,JsonSerializer.Serialize(recent.Take(100)));
        if(TagOrder=="recent"){gitRendered=null;QueueNav();}
    }

    void TagCommand(TreeMenu menu,GitTarget? source,string prefix="")
    {
        menu.Command("Новый тег…",async (root,cancel)=>{
            var folder=Pref.Folder;
            var dialog=GitDialog("Создать тег",325,out var body);
            body.Children.Add(Text("Источник  ·  "+(source?.Name??"HEAD"),14,"Ink",true));
            var name=Box(prefix);var message=Box();
            Field(body,"Имя тега",name);
            Field(body,"Сообщение для аннотированного тега (необязательно)",message);
            dialog.Loaded+=(_,_)=>{name.Focus();name.CaretIndex=name.Text.Length;};
            if(dialog.ShowDialog()!=true)return false;
            var tag=name.Text.Trim();
            await GitOperations.CreateTag(root,tag,message.Text.Trim(),source?.Revision??"HEAD",cancel);
            if(!stopping&&folder==Pref.Folder)UseTag(tag);
            return true;
        },source!=null||gitStatus?.Head!="","Ctrl+Shift+T");
    }

    void TagMenu(TreeMenu menu,GitTarget? tag)
    {
        TagCommand(menu,tag);
        if(tag!=null)
        {
            menu.Command("Удалить локальный тег…",async (root,cancel)=>{
                if(!GitConfirm("Удаление тега",$"Удалить тег «{tag.Name}» только из локального репозитория?"))return false;
                await GitRead(root,cancel,"tag","-d","--",tag.Name);
                return true;
            });
            menu.Entry("Копировать имя тега",()=>Clipboard.SetText(tag.Name),shortcut:"Ctrl+C");
        }
        menu.Line();
        var order=TagOrder;
        void Sort(string key,string label)=>menu.Entry(label,()=>{
            Db.Set(TagOrderKey,key);gitRendered=null;QueueNav();
        },check:order==key);
        Sort("asc","По алфавиту (А → Я)");
        Sort("desc","По алфавиту (Я → А)");
        Sort("recent","Недавно использованные");
    }
}
