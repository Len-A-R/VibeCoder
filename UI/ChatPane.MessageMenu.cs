namespace VibeCoder;

internal sealed partial class ChatPane
{
    LinkMenuItems MessageMenu(Entry entry,Func<string> selection)
    {
        var menu=new LinkMenuItems(this);
        menu.Add("Копировать","\uE8C8",()=>Clipboard.SetText(selection()));
        var notes=menu.Add("В заметку","\uE70F",()=>{});
        menu.Add("Создать заметку","\uE710",()=>host.Note(selection(),d.Ticket,d.Title.Short(48)),notes);
        notes.SubmenuOpened+=(_,_)=>{
            while(notes.Items.Count>1)notes.Items.RemoveAt(1);
            foreach(var note in host.Pages.Where(x=>x.Kind==Kind.Note&&x.Folder==d.Folder).OrderByDescending(x=>x.Updated))
                menu.Add(note.Title.Short(55),"",()=>{
                    note.Body+="\n\n"+d.Agent+"  ·  "+d.Title+"\n"+selection();
                    host.Open(note);
                },notes);
        };
        var forward=menu.Add("Передать","\uE72A",()=>{});
        foreach(var name in MainWindow.Agents)
            menu.Add(name,"",()=>host.Chat(name,selection(),d.Ticket),forward).Icon=Logo(name,16);
        return menu;
    }
}
