namespace VibeCoder;

public partial class MainWindow
{
    internal Window PromptWindow(PageState page,string title,int height)
    {
        var window=Dialog(this,page.Agent+(page.MainChat==null?"  ·  ":"  ·  Боковой чат  ·  ")+title,710,height);
        if(!IsVisible||WindowState==WindowState.Minimized)
        {
            window.ShowInTaskbar=true;
            window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        }
        return window;
    }

    internal IDisposable? RemoteQuestion(PageState page,Window dialog,string message,AgentQuestion[] questions,
        Action<Dictionary<string,string[]>> apply)
    {
        if(link is not {Running:true} device||!device.CanAnswer(page)||questions.Any(q=>q.Secret))return null;
        var prompt=new Runtime.Prompt(Guid.NewGuid().ToString("N"),message,questions.Select(q=>
            new Runtime.Question(q.Key,q.Title,q.Choices.Select(c=>c.Label).ToArray(),q.Multiple,false)).ToArray());
        device.Prompts[page.Id]=(prompt,reply=>{
            if(!dialog.IsVisible)return;
            if(reply.Accept&&reply.Answers!=null)apply(reply.Answers);
            dialog.DialogResult=reply.Accept;
        });
        session.DeviceRevision++;
        return new EndQuestion(()=>{device.Prompts.Remove(page.Id);session.DeviceRevision++;});
    }

    sealed class EndQuestion(Action finish):IDisposable
    {
        public void Dispose()=>finish();
    }

    async Task<Dictionary<string,string[]>?> AskQuestions(PageState page,AgentQuestion[] questions)
    {
        var survey=new AgentSurvey(Guid.NewGuid().ToString("N"),questions);
        page.ActiveSurvey=survey;
        page.Waiting=true;page.Refresh();UpdateNav();
        try
        {
            Signal(SignalEvent.Question,page);
            var token=page.Stop?.Token??session.AgentsLifetime.Token;
            return await survey.Response.Task.WaitAsync(token);
        }
        finally
        {
            page.ActiveSurvey=null;
            page.Waiting=false;page.Refresh();
            if(!stopping)QueueNav();
        }
    }
}
