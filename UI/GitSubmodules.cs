namespace VibeCoder;

public partial class MainWindow
{
    void OpenModule(string path)
    {
        if(Path.Exists(Path.Combine(path,".git")))Switch(path);
        else Info("Подмодуль не инициализирован. Выберите «Обновить подмодуль».");
    }

    void ModuleMenu(TreeMenu menu,string? module,bool available)
    {
        if(module==null)
        {
            menu.Command("Добавить новый подмодуль…",async (root,cancel)=>{
                var dialog=GitDialog("Добавить подмодуль",316,out var body);
                var url=Box();var path=Box();
                Field(body,"Адрес репозитория",url);
                Field(body,"Папка внутри проекта",path);
                body.Children.Add(Text("Git добавит запись в .gitmodules и подготовит подмодуль к коммиту.",12,"Muted"));
                if(dialog.ShowDialog()!=true)return false;
                await GitOperations.AddModule(root,url.Text.Trim(),path.Text.Trim(),cancel);
                return true;
            });
        }
        else menu.Entry("Открыть подмодуль",()=>OpenModule(module));
        menu.Command(module==null?"Обновить все подмодули…":"Обновить подмодуль…",async (root,cancel)=>{
            var target=module==null?"все подмодули":$"«{Path.GetRelativePath(root,module)}»";
            if(!GitConfirm("Обновление подмодулей",$"Инициализировать и обновить {target} до записанных в индексе ревизий, включая вложенные подмодули?"))return false;
            await GitOperations.UpdateModules(root,module,cancel);return true;
        },available);
        if(module!=null)menu.Entry("Копировать путь",()=>Clipboard.SetText(module),shortcut:"Ctrl+C");
    }
}
