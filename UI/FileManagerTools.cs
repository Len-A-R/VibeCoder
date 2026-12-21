using System.Windows.Input;

namespace VibeCoder;

internal sealed partial class FileManagerView
{
    internal FileListOptions Options {get;private set;}=FileListOptions.Load();
    internal Func<string,int> Tone {get;private set;}=null!;
    internal Brush[] Palette {get;private set;}=[];
    void ReadPalette()
    {
        Tone=Options.Matcher();
        Palette=(host.Pref.Dark?FileListOptions.Dark:FileListOptions.Light)
            .Select(c=>(Brush)new SolidColorBrush((Color)ColorConverter.ConvertFromString(c))).ToArray();
    }
    internal void ApplyOptions(FileListOptions settings)
    {
        settings.Save();
        Options=settings;RefreshAppearance();
        Active.FocusListing();
    }
    internal void RefreshAppearance()
    {
        ReadPalette();
        Left.ApplyView();Right.ApplyView();
    }
    internal FrameworkElement ViewOptions(Window dialog)
    {
        var form=new StackPanel{Margin=new Thickness(20,6,20,16)};
        var mode=new ComboBox{ItemsSource=FileListOptions.Modes,SelectedIndex=Options.Mode};
        Field(form,"Вид обеих панелей",mode);
        CheckBox Flag(string caption,bool value)=>new(){Content=caption,IsChecked=value,Margin=new Thickness(0,12,16,6)};
        var ext=Flag("Тип",Options.Extension);
        var size=Flag("Размер",Options.Size);
        var date=Flag("Изменён",Options.Modified);
        var columns=new WrapPanel();
        columns.Children.Add(ext);columns.Children.Add(size);columns.Children.Add(date);
        columns.IsEnabled=mode.SelectedIndex!=2;
        mode.SelectionChanged+=(_,_)=>columns.IsEnabled=mode.SelectedIndex!=2;
        form.Children.Add(columns);
        var colors=Flag("Подсвечивать имена файлов",Options.Colors);form.Children.Add(colors);
        form.Children.Add(Text("Укажите имена или маски через точку с запятой. Первое совпадение задаёт цвет.",12,"Muted"));
        var rules=new StackPanel{Margin=new Thickness(0,6,0,6),IsEnabled=Options.Colors};
        colors.Click+=(_,_)=>rules.IsEnabled=colors.IsChecked==true;
        var masks=new List<TextBox>();
        for(int i=0;i<Options.Masks.Length;i++)
        {
            var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
            row.Place(new Border{Background=Palette[i],Width=19,Height=19,CornerRadius=new CornerRadius(6),
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,11,0)},Dock.Left);
            var field=Box(Options.Masks[i]);field.MaxLength=1024;field.FontSize=13;
            field.ToolTip="Например, *.sql;*.pas;README.md";
            masks.Add(field);row.Children.Add(field);rules.Children.Add(row);
        }
        form.Children.Add(rules);
        var buttons=new DockPanel{Margin=new Thickness(0,10,0,0)};
        buttons.Place(Btn("По умолчанию",()=>{
            var defaults=new FileListOptions();
            mode.SelectedIndex=0;
            colors.IsChecked=ext.IsChecked=size.IsChecked=date.IsChecked=true;rules.IsEnabled=true;
            for(int i=0;i<masks.Count;i++)masks[i].Text=defaults.Masks[i];
        }),Dock.Left);
        var apply=Btn("Применить",()=>{
            try
            {
                ApplyOptions(new FileListOptions{Mode=mode.SelectedIndex,Extension=ext.IsChecked==true,
                    Size=size.IsChecked==true,Modified=date.IsChecked==true,Colors=colors.IsChecked==true,
                    Masks=masks.Select(b=>b.Text.Trim()).ToArray()});
                dialog.DialogResult=true;
            }
            catch(Exception e){MessageBox.Show(dialog,e.Message,"Вид списка");}
        },"Solid");
        apply.IsDefault=true;buttons.Place(apply,Dock.Right);
        var close=Btn("Отмена",()=>dialog.DialogResult=false);close.IsCancel=true;close.HorizontalAlignment=HorizontalAlignment.Right;
        buttons.Children.Add(close);form.Children.Add(buttons);
        return new ScrollViewer{Content=form,Background=Paint("Paper"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    void ChangeView()
    {
        var dialog=Dialog(Owner,"Вид списка и цвета",545,580);
        dialog.Content=ViewOptions(dialog);
        dialog.ShowDialog();Active.FocusListing();
    }
    void Archive(bool extract)
    {
        if(Busy||Active.Loading||Other.Loading)return;
        var files=Active.Selection;
        if(files.Length==0||files.Any(f=>!f.CanChange)){Message("Выберите файлы или папки без ссылок.");return;}
        if(extract&&(files.Length!=1||!FileOperations.IsZip(files[0]))){Message("Выберите один ZIP-архив.");return;}
        var title=extract?"Распаковать ZIP":"Создать ZIP-архив";
        var dialog=Dialog(Owner,title,560,270);
        var form=new StackPanel{Margin=new Thickness(20,7,20,14)};
        var target=new ComboBox{ItemsSource=new[]{"Соседняя панель · "+Other.Folder.Address,"Текущая панель · "+Active.Folder.Address},SelectedIndex=0};
        Field(form,"Куда",target);
        var name=Box(extract?FileOperations.DestinationName(files[0]):FileOperations.ArchiveName(files));
        Field(form,extract?"Новая папка":"Имя архива",name);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,15,0,0)};
        var close=Btn("Отмена",()=>dialog.DialogResult=false);close.IsCancel=true;buttons.Children.Add(close);
        var ok=Btn(extract?"Распаковать":"Упаковать",()=>dialog.DialogResult=true,"Solid");
        ok.IsDefault=true;buttons.Children.Add(ok);form.Children.Add(buttons);
        dialog.Content=form;dialog.Loaded+=(_,_)=>{name.Focus();name.SelectAll();};
        if(dialog.ShowDialog()!=true||string.IsNullOrWhiteSpace(name.Text)){Active.FocusListing();return;}
        string value=name.Text.Trim();
        if(!extract&&!value.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))value+=".zip";
        var folder=target.SelectedIndex==0?Other.Folder:Active.Folder;
        _=Execute(title,io=>extract?io.Extract(files[0],folder.Child(value)):io.Pack(files,folder.Child(value)));
    }
    internal (FileRow Left,FileRow Right)? Pair()
    {
        if(Active.Selection is [var first,var second]&&!first.Directory&&!second.Directory)return(first,second);
        if(Left.Selection is [{Directory:false} a]&&Right.Selection is [{Directory:false} b])return(a,b);
        return null;
    }
    internal GitDiffViewer ComparisonViewer(FileComparison pair,FileRow a,FileRow b,CancellationToken cancel)
    {
        var viewer=new GitDiffViewer();
        viewer.Initialize(host,cancel);
        viewer.Display(new DiffSource(page.Folder,a.Name,a.Name,b.Name){Pair=pair});
        viewer.Before.ToolTip=a.Address;viewer.After.ToolTip=b.Address;
        return viewer;
    }
    async Task Compare()
    {
        if(Busy||Left.Loading||Right.Loading)return;
        if(Pair() is not {} files){Message("Выберите по одному файлу в каждой панели или отметьте два файла пробелом.");return;}
        using var scratch=new FileScratch();
        FileComparison? pair=null;
        await Execute("Сравнение",async io=>pair=await io.Compare(files.Left,files.Right,scratch),false);
        if(pair==null||!IsLoaded)return;
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(host.FileManagerLifetime);
        var window=Dialog(Owner,"Сравнение · "+files.Left.Name+" ↔ "+files.Right.Name,Math.Min(1200,Owner.ActualWidth),780);
        window.Content=ComparisonViewer(pair,files.Left,files.Right,stop.Token);
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;window.Close();}};
        window.ShowDialog();stop.Cancel();Active.FocusListing();
    }
}
