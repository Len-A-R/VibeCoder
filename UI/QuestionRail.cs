using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Input;

namespace VibeCoder;

// Only the ruler and its open preview participate in hit testing. The rest of the
// canvas stays transparent to the scroll viewer and the Markdown controls below it.
internal sealed class QuestionRail : Canvas
{
    const double Step=11, Strip=36;
    readonly PageState chat;
    readonly Store db;
    readonly Action<int> jump;
    readonly List<int> questions=[];
    readonly HashSet<int> bookmarks;
    readonly TextBlock title=Text("",13,"Ink",true);
    readonly TextBlock reply=Text("",13,"Muted");
    readonly System.Windows.Shapes.Path ribbon=new()
    {
        Data=Geometry.Parse("M3,2 Q3,1 4,1 H12 Q13,1 13,2 V14 L8,11 L3,14 Z"),
        Width=16,Height=16,Stretch=Stretch.None,StrokeThickness=1.35,StrokeLineJoin=PenLineJoin.Round
    };
    internal readonly Button Bookmark=new(){Padding=new Thickness(5,3,5,3),Focusable=false};
    internal readonly Border Card;
    string KeyName=>"question-bookmarks/"+chat.Id;
    int windowStart,active=-1,hover=-1;
    double pointer=double.NaN;
    internal int Count=>questions.Count;
    internal int ActiveEntry=>active<0?-1:questions[active];
    internal int PreviewEntry=>hover<0?-1:questions[hover];
    internal string PreviewText=>reply.Text;
    internal bool IsMarked(int entry)=>bookmarks.Contains(entry);
    int Capacity=>Math.Max(1,(int)((ActualHeight-34)/Step));
    int VisibleCount=>Math.Min(Capacity,Count);
    // WPF can arrange and render the new viewport before raising SizeChanged.
    int First
    {
        get=>Math.Clamp(windowStart,0,Count-VisibleCount);
        set=>windowStart=Math.Clamp(value,0,Count-VisibleCount);
    }
    double Top=>(ActualHeight-VisibleCount*Step)/2;
    double Center(int position)=>Top+(position-First+.5)*Step;

    internal QuestionRail(PageState chat,Store db,bool dark,Action<int> jump)
    {
        this.chat=chat;this.db=db;this.jump=jump;
        bookmarks=JsonSerializer.Deserialize<HashSet<int>>(db.Get(KeyName)??"[]")??[];
        Focusable=true;ClipToBounds=true;
        AutomationProperties.SetName(this,"Навигация по вопросам");
        AutomationProperties.SetHelpText(this,"Стрелки выбирают вопрос, Enter открывает его, пробел переключает закладку.");
        var body=new StackPanel();
        var header=new DockPanel();
        Bookmark.Content=ribbon;
        Bookmark.Margin=new Thickness(6,-2,-4,0);
        Bookmark.VerticalAlignment=VerticalAlignment.Top;
        Bookmark.Click+=(_,_)=>ToggleBookmark();
        header.Place(Bookmark,Dock.Right);
        title.LineHeight=18;title.MaxHeight=36;title.TextTrimming=TextTrimming.CharacterEllipsis;
        header.Children.Add(title);
        reply.LineHeight=18;reply.MaxHeight=72;reply.TextTrimming=TextTrimming.CharacterEllipsis;
        reply.Margin=new Thickness(0,5,0,0);
        body.Children.Add(header);body.Children.Add(reply);
        Card=PanelBox(body,dark?"Hover":"Paper",12);
        Card.CornerRadius=new CornerRadius(12);
        Card.Cursor=Cursors.Hand;Card.Visibility=Visibility.Collapsed;
        Card.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=14,ShadowDepth=2,Opacity=.16};
        SetLeft(Card,Strip-1);
        Card.SizeChanged+=(_,e)=>{if(hover>=0)PlaceCard(e.NewSize.Height);};
        Children.Add(Card);
        SizeChanged+=(_,_)=>{ClosePreview();Reveal(active);};
        IsVisibleChanged+=(_,_)=>{if(!IsVisible)ClosePreview();};
        LostKeyboardFocus+=(_,_)=>{if(!IsMouseOver)ClosePreview();};
    }

    internal void Rebuild()
    {
        ClosePreview();
        questions.Clear();
        for(int i=0;i<chat.History.Count;i++)
            if(chat.History[i].Role=="Вы")questions.Add(i);
        active=-1;
        Visibility=Count==0?Visibility.Collapsed:Visibility.Visible;
        Reveal(Count-1);
    }
    void Reveal(int index)
    {
        if(index<First)First=index;
        else if(index>=First+VisibleCount)First=index-VisibleCount+1;
        InvalidateVisual();
    }
    internal void Track(int entry)
    {
        int position=questions.BinarySearch(entry);
        if(position<0)position=~position-1;
        if(active==position)return;
        active=position;
        if(hover<0)Reveal(active);else InvalidateVisual();
    }
    internal void ClosePreview()
    {
        hover=-1;pointer=double.NaN;
        Card.Visibility=Visibility.Collapsed;
        InvalidateVisual();
    }

    static string Snippet(string text,int limit,bool paragraphs=false)
    {
        var trimmed=text.AsSpan().TrimStart();
        var sample=trimmed[..Math.Min(trimmed.Length,limit*3)].ToString().ReplaceLineEndings("\n");
        sample=Regex.Replace(sample,@"(?m)^\s{0,3}#{1,6}\s+","").Replace("**","").Replace("```","");
        sample=Regex.Replace(sample,paragraphs?@"[^\S\n]+":@"\s+"," ").Trim();
        if(paragraphs)sample=Regex.Replace(sample,@"\n{3,}","\n\n");
        return sample.Short(limit);
    }
    string Answer(int position)
    {
        int last=position+1<Count?questions[position+1]:chat.History.Count;
        if(position==Count-1&&chat.Busy&&!string.IsNullOrWhiteSpace(chat.Live))return Snippet(ChatText.Clean(chat.Live),220,true);
        for(int i=last-1;i>questions[position];i--)
        {
            var entry=chat.History[i];
            if(entry.Role==chat.Agent&&!entry.Commentary&&!string.IsNullOrWhiteSpace(entry.Text))return Snippet(ChatText.Answer(entry),220,true);
        }
        return position==Count-1&&chat.Busy?"Агент работает…":"Нет текстового ответа";
    }

    internal void Preview(int position)
    {
        if(position<0||position>=Count){ClosePreview();return;}
        if(position==hover)return;
        hover=position;Reveal(position);
        var prompt=chat.History[questions[position]];
        title.Text=string.IsNullOrWhiteSpace(prompt.Text)?prompt.File?.Name??"Вложение":Snippet(prompt.Text,130);
        reply.Text=Answer(position);
        UpdateBookmark();
        PositionCard();
    }
    internal void UpdateLive()
    {
        if(hover<0||hover!=Count-1)return;
        var text=Answer(hover);
        if(text!=reply.Text){reply.Text=text;PositionCard();}
    }
    void PositionCard()
    {
        Card.Width=Math.Clamp(ActualWidth-Strip-15,60,340);
        Card.MaxHeight=Math.Max(0,ActualHeight-12);
        Card.Visibility=Visibility.Visible;
        PlaceCard(Card.ActualHeight);
    }
    void PlaceCard(double height)=>
        SetTop(Card,Math.Clamp(Center(hover)-height/2,6,Math.Max(6,ActualHeight-height-6)));
    void UpdateBookmark()
    {
        var marked=IsMarked(PreviewEntry);
        ribbon.Stroke=Paint(marked?"Brand":"Muted");
        ribbon.Fill=marked?Paint("Brand"):Brushes.Transparent;
        var action=marked?"Убрать закладку":"Добавить закладку";
        Bookmark.ToolTip=action;AutomationProperties.SetName(Bookmark,action);
    }
    void ToggleBookmark()
    {
        var index=PreviewEntry;
        if(index<0)return;
        if(!bookmarks.Add(index))bookmarks.Remove(index);
        db.Set(KeyName,JsonSerializer.Serialize(bookmarks));
        UpdateBookmark();InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if(Count==0||ActualHeight<Step)return;
        var start=Math.Max(0,Top-12);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,start,Strip,ActualHeight-2*start));
        var muted=Paint("Muted");var accent=Paint("Brand");
        for(int pos=First;pos<First+VisibleCount;pos++)
        {
            bool selected=pos==active,marked=bookmarks.Contains(questions[pos]),over=pos==hover;
            double y=Center(pos);
            double distance=double.IsNaN(pointer)?Math.Abs(pos-hover):Math.Abs(y-pointer)/Step;
            double width=over?25:Math.Max(selected?16:marked?12:6,hover<0?0:22-5*distance);
            if(!over&&!selected&&!marked)dc.PushOpacity(.53);
            dc.DrawRoundedRectangle(over?Paint("Ink"):selected||marked?accent:muted,null,
                new Rect(8,Math.Round(y)-1,width,2),1,1);
            if(!over&&!selected&&!marked)dc.Pop();
            if(marked)dc.DrawEllipse(accent,null,new Point(4,Math.Round(y)),2,2);
        }
        if(First>0)Chevron(Top-7,-1);
        if(First+VisibleCount<Count)Chevron(ActualHeight-Top+7,1);
        void Chevron(double y,int direction)
        {
            var pen=new Pen(muted,1.3);
            dc.DrawLine(pen,new Point(9,y),new Point(13,y+direction*3));
            dc.DrawLine(pen,new Point(13,y+direction*3),new Point(17,y));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pt=e.GetPosition(this);
        if(pt.X>=Strip||Card.IsMouseOver)return;
        Cursor=Cursors.Hand;
        pointer=pt.Y;
        var index=(int)Math.Floor((pt.Y-Top)/Step);
        Preview(index<0||index>=VisibleCount?-1:First+index);
        InvalidateVisual();
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);ClosePreview();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if(e.Handled||Bookmark.IsMouseOver)return;
        e.Handled=true;
        var pt=e.GetPosition(this);
        if(!Card.IsMouseOver)
        {
            if(pt.Y<Top){MoveWindow(-VisibleCount);return;}
            if(pt.Y>=ActualHeight-Top){MoveWindow(VisibleCount);return;}
            Preview(First+(int)((pt.Y-Top)/Step));
        }
        Go();
    }
    internal void Go()
    {
        int index=PreviewEntry;
        if(index<0)return;
        ClosePreview();Focus();jump(index);
    }
    void MoveWindow(int delta)
    {
        ClosePreview();
        First+=delta;
        InvalidateVisual();
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if(Count<=VisibleCount)return;
        MoveWindow(-Math.Sign(e.Delta)*Math.Max(1,VisibleCount/5));e.Handled=true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if(Count==0||Keyboard.Modifiers!=ModifierKeys.None)return;
        int index=hover<0?Math.Max(0,active):hover;
        pointer=double.NaN;
        switch(e.Key)
        {
            case Key.Up:Preview(Math.Max(index-1,0));break;
            case Key.Down:Preview(Math.Min(index+1,Count-1));break;
            case Key.Home:Preview(0);break;
            case Key.End:Preview(Count-1);break;
            case Key.Enter:Preview(index);Go();break;
            case Key.Space:Preview(index);ToggleBookmark();break;
            case Key.Escape:ClosePreview();break;
            default:return;
        }
        e.Handled=true;
    }
}
