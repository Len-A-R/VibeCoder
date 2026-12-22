using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    sealed partial class Manager
    {
        FileListOptions options=FileListOptions.Load();
        Func<string,int> tone;
        Control Binary(string path)
        {
            var text=Field("HEX");text.IsReadOnly=true;text.AcceptsReturn=true;text.FontFamily=new Avalonia.Media.FontFamily("monospace");
            Avalonia.Controls.ScrollViewer.SetHorizontalScrollBarVisibility(text,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            Avalonia.Controls.ScrollViewer.SetVerticalScrollBarVisibility(text,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            var position=Field("0x0");position.Width=114;
            var caption=Single("",12,Muted);
            HexPage? page=null;
            int request=0;
            async Task Load(long address)
            {
                int id=++request;
                try
                {
                    var value=await Task.Run(()=>HexPage.Read(path,address));
                    if(id!=request)return;
                    page=value;text.Text=value.Text;text.CaretIndex=0;
                    position.Text="0x"+page.Start.ToString("X");caption.Text=page.Caption;
                }
                catch(Exception e){if(id==request)caption.Text=e.Message;}
            }
            var prev=Click("‹",()=>_=Load(Math.Max(0,(page?.Start??0)-HexPage.BlockSize)));
            var next=Click("›",()=>{if(page!=null&&page.End<page.Length)_=Load(page.End);});
            var go=Click("Перейти",()=>{
                if(HexPage.ParseOffset(position.Text??"",out var offset))_=Load(offset);
                else caption.Text="Неверный адрес";
            });
            _=Load(0);
            return Rows("Auto,*",Row(Text("HEX",14,Accent,true),prev,next,position,go,caption),text);
        }

        void ListSettings()
        {
            var mode=Select(FileListOptions.Modes,options.Mode);
            CheckBox Flag(string caption,bool value)=>new(){Content=caption,Foreground=Ink,IsChecked=value};
            var type=Flag("Тип",options.Extension);var size=Flag("Размер",options.Size);var date=Flag("Изменён",options.Modified);
            var colors=Flag("Цвета по маскам файлов",options.Colors);
            var form=Stack(mode,Row(type,size,date),colors,Text("Имена или маски через точку с запятой. Первое совпадение задаёт цвет.",12,Muted));
            var masks=new List<TextBox>();
            for(int i=0;i<options.Masks.Length;i++)
            {
                var field=Field("Например, *.sql;*.pas",options.Masks[i]);field.MaxLength=1024;
                masks.Add(field);
                form.Children.Add(Columns("Auto,*",new Border{Width=17,Height=17,CornerRadius=new CornerRadius(5),
                    Background=Color((dark?FileListOptions.Dark:FileListOptions.Light)[i])},field));
            }
            var error=Text("",12,Red);form.Children.Add(error);
            form.Children.Add(Row(Click("По умолчанию",()=>{
                var defaults=new FileListOptions();
                mode.SelectedIndex=0;
                colors.IsChecked=type.IsChecked=size.IsChecked=date.IsChecked=true;
                for(int i=0;i<masks.Count;i++)masks[i].Text=defaults.Masks[i];
            }),Click("Применить",()=>{
                try
                {
                    var updated=new FileListOptions{Mode=mode.SelectedIndex,Extension=type.IsChecked==true,
                        Size=size.IsChecked==true,Modified=date.IsChecked==true,Colors=colors.IsChecked==true,
                        Masks=masks.Select(b=>b.Text?.Trim()??"").ToArray()};
                    updated.Save();options=updated;tone=options.Matcher();
                    left.Appearance();right.Appearance();owner.CloseChooser();active.FocusListing();
                }
                catch(Exception e){error.Text=e.Message;}
            },true)));
            owner.Choose("Вид списка и цвета",form);
        }
        void Archive(bool extract)
        {
            if(op!=null||closed)return;
            var files=active.Selection;
            if(files.Length==0||files.Any(f=>!f.CanChange)){Error("Выберите файлы или папки без ссылок.");return;}
            if(extract&&(files.Length!=1||!FileOperations.IsZip(files[0]))){Error("Выберите один ZIP-архив.");return;}
            var current=active.Folder;
            var other=(active==left?right:left).Folder;
            string title=extract?"Распаковать ZIP":"Создать ZIP-архив";
            var target=Select(["Соседняя панель","Текущая панель"]);
            var path=Text(other.Address,13,Muted);
            target.SelectionChanged+=(_,_)=>path.Text=(target.SelectedIndex==0?other:current).Address;
            var field=Field(extract?"Новая папка":"Имя архива",extract?FileOperations.DestinationName(files[0]):FileOperations.ArchiveName(files));
            owner.Choose(title,Stack(target,path,field,Click(extract?"Распаковать":"Упаковать",()=>{
                var name=field.Text?.Trim()??"";
                if(name=="")return;
                if(!extract&&!name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))name+=".zip";
                var dir=target.SelectedIndex==0?other:current;owner.CloseChooser();
                _=Run(title,io=>extract?io.Extract(files[0],dir.Child(name)):io.Pack(files,dir.Child(name)));
            },true)));
        }
        async Task Compare()
        {
            if(op!=null||closed)return;
            FileRow first,second;
            if(active.Selection is [{Directory:false} a,{Directory:false} b]){first=a;second=b;}
            else if(left.Selection is [{Directory:false} x]&&right.Selection is [{Directory:false} y]){first=x;second=y;}
            else{Error("Выберите два файла в одной панели или по одному в каждой.");return;}
            try
            {
                using var scratch=new FileScratch();
                string? patch=null;
                await Run("Сравнение",async io=>{
                    var files=await io.Compare(first,second,scratch);
                    patch=files.Patch(12,life.Token);
                },false);
                if(patch==null||closed||TopLevel.GetTopLevel(this) is not Window parent)return;
                var body=Stack();
                AppendComparison(body,patch,false,first.Name,second.Name);
                await new Window{Title=first.Name+" ↔ "+second.Name,Width=1000,Height=680,
                    WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=Box(Scroll(body),Paper,12,0)}.ShowDialog(parent);
                active.FocusListing();
            }
            catch(Exception e){Error(e.Message);}
        }
    }
}
