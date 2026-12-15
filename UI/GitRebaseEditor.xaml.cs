using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;

namespace VibeCoder;

// Git launches this small, separate editor before the regular single-instance gate.
internal partial class GitRebaseEditor : Window
{
    internal sealed class Step(string hash,string subject)
    {
        public string Hash {get;}=hash;
        public string Subject {get;}=subject;
        public string Mode {get;set;}="pick";
        public Dictionary<string,string> Choices=>Modes;
        internal static readonly Dictionary<string,string> Modes=new()
        {
            ["pick"]="Применить",["reword"]="Изменить сообщение",["edit"]="Остановиться",
            ["squash"]="Объединить",["fixup"]="Объединить без текста",["drop"]="Исключить"
        };
    }
    readonly string file;
    readonly bool sequence;
    internal readonly ObservableCollection<Step> Steps=[];
    internal GitRebaseEditor(string path,bool sequence)
    {
        file=Path.GetFullPath(path);this.sequence=sequence;
        InitializeComponent();
        if(sequence)
        {
            foreach(var line in File.ReadLines(file,Encoding.UTF8))
            {
                if(string.IsNullOrWhiteSpace(line)||line.StartsWith('#')||line=="noop")continue;
                var match=Regex.Match(line,@"^pick ([0-9a-f]{4,64})(?: (.*))?$");
                if(!match.Success)throw new IOException("Неизвестная команда Git. План перебазирования оставлен без изменений.");
                Steps.Add(new(match.Groups[1].Value,match.Groups[2].Value));
            }
            Plan.ItemsSource=Steps;
            if(Steps.Count==0){Hint.Text="Нет коммитов для перебазирования.";Confirm.IsEnabled=false;}
        }
        else
        {
            Title="VibeCoder · Сообщение коммита";Heading.Text="Сообщение коммита";
            Hint.Text="Сохраните сообщение, чтобы продолжить Rebase.";
            Confirm.Content="Сохранить";
            Plan.Visibility=Visibility.Collapsed;Message.Visibility=Visibility.Visible;
            Message.Text=File.ReadAllText(file);Loaded+=(_,_)=>Message.Focus();
        }
    }

    void Move(object sender,RoutedEventArgs e)
    {
        var b=(Button)sender;
        int index=Steps.IndexOf((Step)b.DataContext),target=index+int.Parse((string)b.Tag);
        if(index<0||target<0||target>=Steps.Count)return;
        Steps.Move(index,target);
        Plan.ScrollIntoView(Steps[target]);
    }
    internal string Sequence()
    {
        var first=Steps.FirstOrDefault(s=>s.Mode!="drop");
        if(first==null)throw new IOException("Оставьте хотя бы один коммит.");
        if(first.Mode is "squash" or "fixup")throw new IOException("Первый коммит нельзя объединить с предыдущим.");
        if(Steps.Any(s=>!Step.Modes.ContainsKey(s.Mode)))throw new IOException("Выберите действие для каждой строки.");
        return string.Concat(Steps.Select(s=>$"{s.Mode} {s.Hash} {s.Subject}\n"));
    }
    void Save(object sender,RoutedEventArgs e)
    {
        try
        {
            var text=sequence?Sequence():Message.Text.ReplaceLineEndings("\n");
            if(string.IsNullOrWhiteSpace(text))throw new IOException("Введите сообщение коммита.");
            int dropped=Steps.Count(s=>s.Mode=="drop");
            if(dropped>0&&MessageBox.Show(this,$"Исключить коммиты из истории ветки ({dropped})?","Rebase",MessageBoxButton.YesNo,
                MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            File.WriteAllText(file,text,new UTF8Encoding(false));
            DialogResult=true;
        }
        catch(Exception ex){Error.Text=ex.Message;}
    }

    internal static void Start(App app,string[] args)
    {
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try
        {
            bool sequence=args[0]=="--git-sequence-editor";
            string name=Path.GetFileName(args[1]);
            if(sequence?name!="git-rebase-todo":name is not ("COMMIT_EDITMSG" or "MERGE_MSG" or "SQUASH_MSG"))
                throw new IOException("Git передал неожиданный файл редактора.");
            bool dark=Environment.GetEnvironmentVariable("VIBECODER_GIT_DARK")=="1";
            App.Theme(dark,Environment.GetEnvironmentVariable("VIBECODER_GIT_ACCENT"));
            var editor=new GitRebaseEditor(args[1],sequence);
            app.Shutdown(editor.ShowDialog()==true?0:1);
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"VibeCoder · Rebase");app.Shutdown(1);}
    }
}
