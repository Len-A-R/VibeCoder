using System.Windows.Threading;

namespace VibeCoder;

public partial class MainWindow
{
    readonly DispatcherTimer limitsTimer=new(){Interval=TimeSpan.FromMinutes(1)};
    AgentLimit[]? currentLimits;
    string? limitsProblem;
    bool limitsBusy;

    void InitializeLimits()
    {
        if(testing)return;
        if(session.Main!=this)
        {
            if(session.Main.currentLimits is { } current)RenderLimits(current,session.Main.limitsProblem);
            return;
        }
        limitsTimer.Tick+=async(_,_)=>await RefreshLimits();
        limitsTimer.Start();
        _=RefreshLimits();
    }

    async Task RefreshLimits()
    {
        if(limitsBusy||stopping)return;
        limitsBusy=true;
        try
        {
            currentLimits=await AgentLimits.Fetch(lifetime.Token);
            limitsProblem=null;
        }
        catch(Exception ex)
        {
            if(stopping)return;
            limitsProblem=ex.Message;
        }
        finally{limitsBusy=false;}
        if(!stopping)
            foreach(var window in session.Windows)window.RenderLimits(currentLimits??[],limitsProblem);
    }

    internal void RenderLimits(AgentLimit[] limits,string? problem=null)
    {
        foreach(var (agent,button,label) in new[]{
            ("Codex",CodexLimitButton,CodexLimit),("Claude",ClaudeLimitButton,ClaudeLimit),("Kimi",KimiLimitButton,KimiLimit)})
        {
            var limit=limits.FirstOrDefault(row=>row.Agent.Equals(agent,StringComparison.OrdinalIgnoreCase));
            bool known=limit?.Quota.Percent!=null;
            label.Text=known?limit!.Quota.PercentText:"";
            label.Visibility=known?Visibility.Visible:Visibility.Collapsed;
            label.SetResourceReference(TextBlock.ForegroundProperty,limit?.Quota.Percent<=10?"Error":limit?.Quota.Percent<=25?"Warning":"Muted");
            string launch="Новый диалог "+agent+" · Ctrl+"+(agent=="Codex"?"1":agent=="Claude"?"2":"3");
            string details=limit?.Details??"";
            if(problem is {Length:>0})details+=(details.Length>0?"\n":"")+"Лимиты: "+problem;
            button.ToolTip=details.Length>0?details+"\n\n"+launch:launch;
        }
    }
}
