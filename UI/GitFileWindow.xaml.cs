using System.Globalization;
using System.Windows.Input;
using static VibeCoder.MainWindow;

namespace VibeCoder;

// A commit that changed the file, or the working copy when Hash is empty.
internal sealed class FileRevision
{
    static readonly CultureInfo russian=CultureInfo.GetCultureInfo("ru-RU");
    public required string Hash {get;init;}
    public string Short {get;init;}="";
    public string Parent {get;init;}="";
    public long Unix {get;init;}
    public string Author {get;init;}="";
    public string Subject {get;init;}="";
    public string Path {get;init;}="";
    public string? From {get;init;}
    public char Status {get;init;}=' ';
    public Brush Age {get;set;}=Brushes.Gray;
    public bool Pending=>Hash=="";
    DateTime Local=>DateTimeOffset.FromUnixTimeSeconds(Unix).LocalDateTime;
    public string Day=>Pending?"":Local.ToString("d MMM yyyy",russian);
    public string When=>Local.ToString("d MMM yyyy, HH:mm",russian);
    public string Badge=>Status switch{'A'=>"+",'D'=>"−",'M'=>"M",'R'=>"R",'C'=>"C",'T'=>"T",_=>"•"};
    public Brush BadgeBrush=>Paint(Status switch{'A'=>"Green",'D'=>"Error",'M'=>"Warning",_=>"Brand"});
    // The closed revision box shows the item as text.
    public override string ToString()=>Pending?Subject:Short+"   "+Author+"   ·   "+Subject+"   ·   "+Day;
    internal string Describe=>Pending?Subject:Short+"  ·  "+Author+", "+When+"\n"+Subject;
}

// A line of the blamed revision: unchanged, removed or added by that revision.
internal sealed class BlameRow
{
    public int? Old {get;init;}
    public int? New {get;init;}
    public string Kind {get;init;}="context";
    public required DiffLine Code {get;init;}
    public FileRevision? Owner {get;init;}
    public FileRevision? Head {get;init;}
    public Thickness Rule {get;init;}
    public Brush? Bar=>Owner?.Age;
    public Visibility Shown=>Head!=null?Visibility.Visible:Visibility.Collapsed;
    public Cursor? Cursor=>Owner is {Pending:false}?Cursors.Hand:null;
    public string? Tip=>Owner?.Describe;
}

// Blame and history of one file. Both only read the repository.
internal partial class GitFileWindow : Window
{
    const int Limit=2000;
    readonly MainWindow host;
    readonly string root;
    readonly string path;
    readonly string? start;
    readonly bool deleted;
    readonly bool blame;
    readonly CancellationTokenSource life;
    CancellationTokenSource? reading;
    readonly List<FileRevision> revisions=[];
    long oldest,newest;
    bool syncing;
    int current=-1;

    // The self-check waits for these.
    internal bool Ready {get;private set;}
    internal IReadOnlyList<FileRevision> Revisions=>revisions;
    internal int Current=>current;
    internal int LineCount=>Lines.Items.Count;
    internal IEnumerable<BlameRow> Rows=>Lines.Items.Cast<BlameRow>();

    // Start is the commit to select first; without it the newest revision is shown.
    internal GitFileWindow(MainWindow host,string root,string path,bool blame,CancellationToken lifetime,string? start=null,bool deleted=false)
    {
        this.host=host;this.root=root;this.path=path;this.blame=blame;this.start=start;this.deleted=deleted;
        life=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        Owner=host;
        InitializeComponent();
        Width=Math.Min(1400,SystemParameters.WorkArea.Width*.96);
        Height=Math.Min(860,SystemParameters.WorkArea.Height*.94);
        Heading.Text=blame?"Авторство строк":"История";
        Title=Heading.Text+" · "+path;
        FileIcon.Source=host.TabIcon(Syntax(path)==""?"document":"code");
        Location.Text=path;Location.ToolTip=System.IO.Path.Combine(root,path);
        Navigation.Visibility=blame?Visibility.Visible:Visibility.Collapsed;
        (blame?Lines:(UIElement)History).Visibility=Visibility.Visible;
        Notice.Text="Чтение истории Git…";
        Older.IsEnabled=Newer.IsEnabled=false;
        Timeline.Picked+=Choose;
        if(!blame)Diff.Initialize(host,life.Token);
        Closed+=(_,_)=>life.Cancel();
        _=LoadHistory("HEAD");
    }

    // From HEAD first. A file renamed or deleted after the start commit is followed from that commit instead.
    async Task LoadHistory(string from)
    {
        try
        {
            string text=await GitRead(root,life.Token,"log","--follow","-M","--name-status","--no-show-signature","-n",Limit.ToString(),
                "--format=%x1e%H%x1f%h%x1f%at%x1f%an%x1f%P%x1f%s",from,"--",path);
            if(start!=null&&from=="HEAD"&&!text.Contains("\u001e"+start))
            {
                await LoadHistory(start);
                return;
            }
            string walk=path;
            foreach(var record in text.Split('\u001e',StringSplitOptions.RemoveEmptyEntries))
            {
                var lines=record.Split('\n');
                var p=lines[0].TrimEnd('\r').Split('\u001f',6);
                if(p.Length<6||!long.TryParse(p[2],out long unix))continue;
                string at=walk;string? old=null;char status=' ';
                // A merge lists no files: it keeps the path of the newer commit.
                foreach(var line in lines.Skip(1))
                {
                    var f=line.TrimEnd('\r').Split('\t');
                    if(f.Length<2||f[0].Length==0)continue;
                    status=f[0][0];
                    if(f.Length>=3){old=f[1];at=f[2];}else at=f[1];
                    break;
                }
                revisions.Add(new(){Hash=p[0],Short=p[1],Unix=unix,Author=p[3],Parent=p[4].Split(' ')[0],Subject=p[5],Path=at,From=old,Status=status});
                walk=old??at;
            }
            if(revisions.Count>0){oldest=revisions.Min(r=>r.Unix);newest=revisions.Max(r=>r.Unix);}
            foreach(var r in revisions)r.Age=AgeOf(r.Unix);
            if(blame&&!deleted&&from=="HEAD"&&File.Exists(System.IO.Path.Combine(root,this.path)))
                revisions.Insert(0,new(){Hash="",Short="",Unix=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),Subject="Рабочая копия",
                    Path=this.path,Status='M',Age=Paint("Brand")});
            Timeline.Show(revisions);
            Revision.ItemsSource=revisions;
            if(!blame)Commits.ItemsSource=revisions;
            if(revisions.Count==0){Notice.Text="Файл ещё не входил в коммиты.";Ready=true;return;}
            if(revisions.Count>=Limit)Location.Text=this.path+"  ·  показаны последние "+Limit+" коммитов";
            Choose(Math.Max(0,revisions.FindIndex(r=>start!=null&&r.Hash==start)));
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException){Notice.Text=ex.Message.Trim();Ready=true;}
        catch(OperationCanceledException){}
    }

    // Red for the oldest change of the file, through orange to green for the newest.
    Brush AgeOf(long unix)
    {
        double t=newest>oldest?Math.Clamp((unix-oldest)/(double)(newest-oldest),0,1):1;
        Color red=Color.FromRgb(0xE5,0x53,0x4B),orange=Color.FromRgb(0xF0,0xA0,0x30),green=Color.FromRgb(0x3F,0xB9,0x50);
        static Color Mix(Color a,Color b,double k)=>Color.FromRgb((byte)(a.R+(b.R-a.R)*k),(byte)(a.G+(b.G-a.G)*k),(byte)(a.B+(b.B-a.B)*k));
        var brush=new SolidColorBrush(t<.5?Mix(red,orange,t*2):Mix(orange,green,(t-.5)*2));
        brush.Freeze();
        return brush;
    }

    internal void Choose(int index)
    {
        if(index<0||index>=revisions.Count)return;
        syncing=true;
        Revision.SelectedIndex=index;Timeline.Selected=index;
        if(!blame)Commits.SelectedIndex=index;
        syncing=false;
        Older.IsEnabled=index<revisions.Count-1;Newer.IsEnabled=index>0;
        if(index==current)return;
        current=index;
        var r=revisions[index];
        if(blame){_=ShowBlame(r);return;}
        Commits.ScrollIntoView(r);
        Notice.Text="";
        Diff.Display(new DiffSource(root,r.Path,r.Parent==""?"До первого коммита":r.Parent[..Math.Min(8,r.Parent.Length)],r.Short,Commit:r.Hash));
        Ready=true;
    }

    async Task ShowBlame(FileRevision revision)
    {
        reading?.Cancel();
        var source=reading=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        var cancel=source.Token;
        Ready=false;
        if(Lines.Items.Count==0)Notice.Text="Чтение авторства строк…";
        try
        {
            string[] at=revision.Pending?[]:[revision.Hash];
            var annotate=revision.Status=='D'?Task.FromResult(""):GitRead(root,cancel,["blame","--porcelain",..at,"--",revision.Path]);
            var change=Changes(revision,cancel);
            await Task.WhenAll(annotate,change);
            var uncommitted=new FileRevision{Hash="",Subject="Не в коммите",Status='M',Age=Paint("Brand"),Unix=DateTimeOffset.UtcNow.ToUnixTimeSeconds()};
            var (rows,cut)=await Task.Run(()=>Build(annotate.Result,change.Result,uncommitted,cancel),cancel);
            if(cancel.IsCancellationRequested)return;
            var language=Syntax(revision.Path);
            if(language!="")
            {
                await Task.WhenAll(GitComparison.Colorize(rows.Where(r=>r.Kind!="old").Select(r=>r.Code).ToList(),language,cancel),
                    GitComparison.Colorize(rows.Where(r=>r.Kind=="old").Select(r=>r.Code).ToList(),language,cancel));
                if(cancel.IsCancellationRequested)return;
            }
            Lines.ItemsSource=rows;
            Notice.Text=rows.Count==0?"Файл пуст.":"";
            Location.Text=path+(cut?"  ·  показано начало файла":"");
            // Bring the first line this revision changed into view.
            int first=rows.FindIndex(r=>r.Kind!="context");
            await Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Loaded);
            if(cancel.IsCancellationRequested)return;
            GitDiffViewer.Scroller(Lines)?.ScrollToVerticalOffset(first<0?0:Math.Max(0,first*(double)FindResource("GitRowHeight")-80));
            Ready=true;
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException)
        {
            if(cancel.IsCancellationRequested)return;
            Lines.ItemsSource=null;Notice.Text=ex.Message.Trim();Ready=true;
        }
        catch(OperationCanceledException){}
    }

    // The patch of the revision with the whole file as context, so every line keeps both numbers.
    async Task<string> Changes(FileRevision revision,CancellationToken cancel)
    {
        string[] common=["--no-ext-diff","--no-textconv","--no-color","--no-relative","-U1000000"];
        string[] paths=revision.From!=null?["--",":(top,literal)"+revision.Path,":(top,literal)"+revision.From]:["--",":(top,literal)"+revision.Path];
        try
        {
            return revision.Pending?await GitRead(root,cancel,["diff",..common,"HEAD",..paths]):
                await GitRead(root,cancel,["show","--format=","--root","--diff-merges=first-parent","--no-show-signature","-M",..common,revision.Hash,..paths]);
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException){return "";}
    }

    (List<BlameRow> Rows,bool Cut) Build(string annotations,string patch,FileRevision uncommitted,CancellationToken cancel)
    {
        var known=revisions.Where(r=>!r.Pending).GroupBy(r=>r.Hash).ToDictionary(g=>g.Key,g=>g.First());
        var meta=new Dictionary<string,(string Author,long At,string Summary)>();
        var owners=new List<FileRevision>();var texts=new List<string>();
        string hash="";
        foreach(string raw in annotations.Split('\n'))
        {
            if(raw.StartsWith('\t'))
            {
                texts.Add(raw[1..].TrimEnd('\r'));
                owners.Add(hash.All(c=>c=='0')?uncommitted:known.TryGetValue(hash,out var r)?r:known[hash]=Outside(hash));
                continue;
            }
            var parts=raw.Split(' ');
            if(parts.Length>=3&&parts[0].Length==40&&parts[0].All(Uri.IsHexDigit)){hash=parts[0];continue;}
            var m=meta.GetValueOrDefault(hash);
            if(raw.StartsWith("author "))meta[hash]=m with{Author=raw[7..]};
            else if(raw.StartsWith("author-time ")&&long.TryParse(raw[12..],out long unix))meta[hash]=m with{At=unix};
            else if(raw.StartsWith("summary "))meta[hash]=m with{Summary=raw[8..]};
        }
        FileRevision Outside(string h)
        {
            var m=meta.GetValueOrDefault(h);
            return new(){Hash=h,Short=h[..7],Author=m.Author??"",Unix=m.At,Subject=m.Summary??"",Age=AgeOf(m.At)};
        }
        cancel.ThrowIfCancellationRequested();

        // The patch of the revision; without it every line is shown as unchanged.
        var lines=new List<(int? Old,int? New,string Text,string Kind)>();
        bool inside=false;int oldNo=0,newNo=0;
        if(patch.Length<1_000_000)
            foreach(var raw in patch.Split('\n'))
            {
                var line=raw.TrimEnd('\r');
                if(line.StartsWith("@@ "))
                {
                    var match=System.Text.RegularExpressions.Regex.Match(line,@"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@");
                    if(!match.Success||inside){lines.Clear();break;}
                    oldNo=int.Parse(match.Groups[1].Value);newNo=int.Parse(match.Groups[2].Value);inside=true;
                    if(oldNo==0)oldNo=1;
                    if(newNo==0)newNo=1;
                    continue;
                }
                if(!inside||line.Length==0)continue;
                switch(line[0])
                {
                    case '-':lines.Add((oldNo++,null,line[1..],"old"));break;
                    case '+':lines.Add((null,newNo++,line[1..],"new"));break;
                    case ' ':lines.Add((oldNo++,newNo++,line[1..],"context"));break;
                }
            }
        int kept=lines.Count(l=>l.New!=null);
        if(lines.Count==0||annotations!=""&&kept!=texts.Count)
            lines=texts.Select((t,i)=>((int?)(i+1),(int?)(i+1),t,"context")).ToList();

        var rows=new List<BlameRow>(lines.Count);
        FileRevision? previous=null;
        foreach(var (old,@new,text,kind) in lines)
        {
            var owner=@new is int n&&n<=owners.Count?owners[n-1]:null;
            var head=owner!=null&&owner!=previous?owner:null;
            rows.Add(new(){Old=kind=="new"?null:old,New=@new,Kind=kind,Owner=owner,Head=head,
                Code=new DiffLine(kind=="old"?old:@new,text,kind),Rule=new Thickness(0,head!=null&&rows.Count>0?1:0,1,0)});
            previous=owner;
        }
        return (rows,annotations.Length>=1_000_000);
    }

    void RevisionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!syncing&&Revision.SelectedIndex>=0)Choose(Revision.SelectedIndex);
    }
    void CommitChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!syncing&&Commits.SelectedIndex>=0)Choose(Commits.SelectedIndex);
    }
    void Step(object sender,RoutedEventArgs e)=>Choose(current+(sender==Older?1:-1));

    // A click on a line's commit blames the file as it was in that commit.
    void AnnotationClick(object sender,MouseButtonEventArgs e)
    {
        if((sender as FrameworkElement)?.DataContext is not BlameRow {Owner:{Pending:false} owner})return;
        int index=revisions.IndexOf(owner);
        if(index>=0)Choose(index);
        else host.OpenGraph(new(owner.Short,owner.Hash));
    }
    void OpenCommit(object sender,RoutedEventArgs e)
    {
        var revision=(sender as FrameworkElement)?.DataContext switch{FileRevision r=>r,BlameRow row=>row.Owner,_=>null};
        if(revision is {Pending:false})host.OpenGraph(new(revision.Short,revision.Hash));
    }

    void CopyLines(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.C||Keyboard.Modifiers!=ModifierKeys.Control||Lines.SelectedItems.Count==0)return;
        e.Handled=true;
        var rows=Lines.SelectedItems.Cast<BlameRow>().OrderBy(r=>Lines.Items.IndexOf(r));
        try{Clipboard.SetText(string.Join(Environment.NewLine,rows.Select(r=>r.Code.Text)));}
        catch(System.Runtime.InteropServices.COMException){}
    }
    void KeyPressed(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){e.Handled=true;Close();return;}
        if(blame&&e.Key==Key.System&&Keyboard.Modifiers==ModifierKeys.Alt&&e.SystemKey is Key.Left or Key.Right)
        {
            e.Handled=true;
            Choose(current+(e.SystemKey==Key.Left?1:-1));
        }
    }
}

// The file's commits on a time axis: months and years, a mark per commit and the selected revision.
internal sealed class GitTimeline : FrameworkElement
{
    const double Pad=16;
    static readonly CultureInfo russian=CultureInfo.GetCultureInfo("ru-RU");
    IReadOnlyList<FileRevision> items=[];
    long from,to;
    int selected=-1;
    internal event Action<int>? Picked;

    public GitTimeline()
    {
        Cursor=Cursors.Hand;
        SnapsToDevicePixels=true;
        System.Windows.Automation.AutomationProperties.SetName(this,"Шкала времени");
    }

    internal void Show(IReadOnlyList<FileRevision> list)
    {
        items=list;
        if(list.Count>0)
        {
            from=list.Min(r=>r.Unix);to=list.Max(r=>r.Unix);
            const long Span=86400L*20;
            if(to-from<Span){long middle=(from+to)/2;from=middle-Span/2;to=middle+Span/2;}
        }
        InvalidateVisual();
    }
    internal int Selected
    {
        get=>selected;
        set{selected=value;InvalidateVisual();}
    }

    double X(long unix)=>Pad+(unix-from)/(double)Math.Max(1,to-from)*Math.Max(1,ActualWidth-2*Pad);
    static long Unix(DateTime local)=>new DateTimeOffset(local).ToUnixTimeSeconds();

    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;
        if(w<2*Pad)return;
        dc.DrawRoundedRectangle(Paint("Rail"),new Pen(Paint("Edge"),1),new Rect(.5,.5,w-1,h-1),6,6);
        if(items.Count==0)return;
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var muted=Paint("Muted");var ink=Paint("Ink");
        FormattedText Label(string text,Brush brush,bool bold)=>new(text,russian,FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal),10.5,brush,dpi);

        var tick=new Pen(Paint("Edge"),1);
        var year=new Pen(muted,1){DashStyle=new DashStyle([2,2],0)};
        double month=(w-2*Pad)/Math.Max(1,(to-from)/(86400*30.44));
        var start=DateTimeOffset.FromUnixTimeSeconds(from).LocalDateTime;
        double lastYearLabel=double.NegativeInfinity;
        for(var m=new DateTime(start.Year,start.Month,1);Unix(m)<=to;m=m.AddMonths(1))
        {
            double x=X(Unix(m)),next=X(Unix(m.AddMonths(1)));
            if(x>=Pad)
            {
                if(m.Month==1)dc.DrawLine(year,new Point(Math.Round(x)+.5,3),new Point(Math.Round(x)+.5,h-3));
                else if(month>=5)dc.DrawLine(tick,new Point(Math.Round(x)+.5,17),new Point(Math.Round(x)+.5,21));
            }
            if(month>=34)
            {
                var name=Label(russian.DateTimeFormat.GetAbbreviatedMonthName(m.Month).TrimEnd('.'),muted,false);
                double middle=(Math.Max(x,Pad)+Math.Min(next,w-Pad))/2;
                if(Math.Min(next,w-Pad)-Math.Max(x,Pad)>name.Width+4)dc.DrawText(name,new Point(middle-name.Width/2,3));
            }
            if(m.Month==1||m==new DateTime(start.Year,start.Month,1))
            {
                var label=Label(m.Year.ToString(),ink,true);
                double left=Math.Max(x,Pad)+4;
                if(left-lastYearLabel>label.Width+10&&left+label.Width<w-4)
                {
                    dc.DrawText(label,new Point(left,h-16));
                    lastYearLabel=left;
                }
            }
        }
        for(int i=items.Count-1;i>=0;i--)
        {
            double x=Math.Round(X(items[i].Unix));
            dc.DrawRoundedRectangle(items[i].Age,null,new Rect(x-1.5,21,3,12),1,1);
        }
        if(selected>=0&&selected<items.Count)
        {
            double x=Math.Round(X(items[selected].Unix));
            var brand=Paint("Brand");
            dc.DrawRectangle(brand,null,new Rect(x-1,18,2,h-20));
            dc.DrawEllipse(brand,new Pen(Paint("Paper"),1.5),new Point(x,27),5,5);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        CaptureMouse();Pick(e.GetPosition(this).X);e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if(IsMouseCaptured)Pick(e.GetPosition(this).X);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if(IsMouseCaptured)ReleaseMouseCapture();
    }
    void Pick(double x)
    {
        if(items.Count==0)return;
        int best=0;
        for(int i=1;i<items.Count;i++)
            if(Math.Abs(X(items[i].Unix)-x)<Math.Abs(X(items[best].Unix)-x))best=i;
        if(best!=selected)Picked?.Invoke(best);
    }
}
