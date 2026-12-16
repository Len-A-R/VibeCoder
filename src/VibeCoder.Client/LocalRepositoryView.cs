using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    void RepositorySetup(StackPanel fields)
    {
        var mode=Select(["Создать репозиторий","Клонировать репозиторий","Git и автор коммитов"]);
        var form=Stack();
        fields.Children.Add(DetailHeading("Локальный Git"));
        fields.Children.Add(mode);fields.Children.Add(form);
        void Draw()
        {
            form.Children.Clear();
            if(mode.SelectedIndex==2)
            {
                var defaults=LocalRepository.Options;
                var exe=Field("Путь к git · автоматически",defaults.Exe);
                var author=Field("Имя",defaults.Name);
                var email=Field("Электронная почта",defaults.Email);
                var info=Text("",13,Muted);
                form.Children.Add(Stack(Text("Настройки текущего запуска. Пустые поля оставляют системные настройки Git.",14,Muted),
                    exe,author,email,Click("Проверить и применить",()=>_=Run(async ()=>{
                        info.Text=await LocalRepository.Configure(exe.Text??"",author.Text??"",email.Text??"",default);
                    }),true),info));return;
            }
            bool clone=mode.SelectedIndex==1;
            var url=Field("HTTPS, SSH или путь к репозиторию");
            if(clone)form.Children.Add(url);
            var path=Field("Полный путь к локальной папке",clone?"":project);
            var branch=Field("Начальная ветка",clone?"":"main");
            var browse=Click("…",()=>_=Run(async ()=>{
                var dialog=TopLevel.GetTopLevel(this)!.StorageProvider;
                var folders=await dialog.OpenFolderPickerAsync(new(){Title="Выберите каталог"});
                if(folders.FirstOrDefault()?.TryGetLocalPath() is {} dir)path.Text=dir;
            }));
            var submit=Click(clone?"Клонировать":"Создать",()=>{},true);
            var cancel=Click("Отмена",()=>{});
            cancel.IsVisible=false;
            CancellationTokenSource? active=null;
            cancel.Click+=(_,_)=>active?.Cancel();
            var progress=Text("",13,Muted);
            submit.Click+=(_,_)=>_=Run(async ()=>{
                var destination=path.Text?.Trim()??"";
                if(active!=null)return;
                if(local!=null&&(await local.Call(new("list"))).State!.Chats.Any(x=>x.Busy))
                {Notice("Дождитесь завершения активных агентов.",true);return;}
                active=new CancellationTokenSource();
                submit.IsEnabled=mode.IsEnabled=path.IsEnabled=branch.IsEnabled=url.IsEnabled=browse.IsEnabled=false;
                cancel.IsVisible=true;progress.Text="Выполняется…";
                int view=revision;
                try
                {
                    if(clone)await LocalRepository.Clone(url.Text??"",destination,branch.Text?.Trim()??"",active.Token);
                    else await LocalRepository.Init(destination,branch.Text?.Trim()??"",active.Token);
                    progress.Text="Готово";
                    if(disposed||revision!=view)return;
                    await Local(destination);
                    if(local!=null&&service==local&&project==Path.GetFullPath(destination))Navigate(2);
                }
                catch(OperationCanceledException){progress.Text="Отменено";}
                catch(Exception ex){progress.Text=ex.Message.Short(300);}
                finally
                {
                    active.Dispose();active=null;
                    submit.IsEnabled=mode.IsEnabled=path.IsEnabled=branch.IsEnabled=url.IsEnabled=browse.IsEnabled=true;
                    cancel.IsVisible=false;
                }
            });
            form.Children.Add(Stack(Columns("*,Auto",path,browse),branch,
                Text(clone?"Выберите новую или пустую папку. Для ветки по умолчанию оставьте поле пустым.":
                    "В выбранной папке будет создан каталог .git.",13,Muted),Row(submit,cancel),progress));
        }
        mode.SelectionChanged+=(_,_)=>Draw();Draw();
    }
}
