using System.Windows.Input;

namespace VibeCoder;

internal partial class GitGraph
{
    string filter="";
    GitCommit? unfilteredSelection;
    bool switchingResults,hasMore;
    List<GitCommit>? index;
    CancellationTokenSource? indexing;

    internal bool Searching=>indexing!=null;

    void ResetSearch()
    {
        Stop(ref indexing);
        index=null;unfilteredSelection=null;hasMore=false;
        Matches.Visibility=Visibility.Collapsed;
    }

    void ClearClick(object sender,RoutedEventArgs e){Filter.Clear();Filter.Focus();}
    void FilterKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape&&Filter.Text.Length!=0){Filter.Clear();e.Handled=true;}
    }
    void FilterChanged(object sender,TextChangedEventArgs e)
    {
        ClearFilter.Visibility=Filter.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        Placeholder.Visibility=Filter.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        var value=Filter.Text.Trim();
        if(value==filter)return;
        if(filter.Length==0)unfilteredSelection=Commits.SelectedItem as GitCommit;
        filter=value;
        if(IsLoaded&&rows.Count>0)ApplyFilter();
    }

    void ApplyFilter()
    {
        bool active=filter.Length!=0;
        More.Visibility=!hasMore?Visibility.Collapsed:active?Visibility.Hidden:Visibility.Visible;
        Matches.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        var previous=Commits.SelectedItem as GitCommit;
        bool incomplete=false;
        IList<GitCommit> visible=rows;
        if(active)
        {
            // Show the loaded page synchronously. All keystrokes share a single background read.
            if(index==null)
            {
                index=rows.Select(c=>c.WithoutLanes()).ToList();
                if(hasMore)ReadRemaining(index.Count);
            }
            incomplete=Searching;
            visible=index.FindAll(c=>c.Matches(filter));
            Matches.Text=visible.Count+(incomplete?"…":"");
        }
        var selected=active?visible.FirstOrDefault(c=>c.Hash==previous?.Hash):unfilteredSelection;
        if(!active)unfilteredSelection=null;
        if(originalHistory.HasValue)Enlarge(false);
        switchingResults=true;
        try
        {
            Commits.ItemsSource=visible;
            if(visible.Count!=0)
            {
                if(selected==null&&!active)SelectDefault();
                else
                {
                    Commits.SelectedItem=selected??visible[0];
                    Commits.ScrollIntoView(Commits.SelectedItem);
                }
            }
        }
        finally{switchingResults=false;}
        Notice.Text=visible.Count>0?"":incomplete?"Поиск в истории…":"Коммиты не найдены.";
        if((Commits.SelectedItem as GitCommit)?.Hash!=previous?.Hash)ReadSelection();
    }

    async void ReadRemaining(int skip)
    {
        var token=Start(ref indexing);
        var scope=folder;var target=Target;
        try
        {
            var rest=await Task.Run(()=>GitHistory.Read(scope,target,skip,token,all:true),token);
            if(token.IsCancellationRequested)return;
            if(rest.Count==0||rest[0].Hash!=index![^1].Hash)
            {
                Reload();return;
            }
            index.AddRange(rest.Skip(1));
            Stop(ref indexing);
            if(filter.Length!=0)ApplyFilter();
        }
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            Stop(ref indexing);
            index=null;
            if(filter.Length!=0)
            {
                Matches.Text="!";
                Notice.Text=ex.Message.Trim().Short();
            }
        }
    }
}
