using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task SettingsChecks(MainWindow w)
    {
        SettingsWindow Dialog(bool jira=false,string? agent=null)=>new(w,jira,agent)
        {
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000
        };
        static void Save(SettingsWindow d)=>d.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Select(SettingsWindow d,TabItem tab)
        {
            d.Tabs.SelectedItem=tab;
            d.UpdateLayout();
        }
        var pref=w.Pref;
        var before=System.Text.Json.JsonSerializer.Serialize(pref);
        var d=Dialog();
        d.Show();
        try
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Check(d.Tabs.Items.Count==5&&d.AgentsTab.IsSelected,"settings open on local agents");
            foreach(var tab in d.Tabs.Items.Cast<TabItem>())
            {
                Select(d,tab);
                var scroller=(ScrollViewer)tab.Content;
                Check(scroller.IsVisible&&d.SaveButton.IsVisible&&d.Tabs.Items.Cast<TabItem>().Count(t=>((UIElement)t.Content).IsVisible)==1,
                    "one settings page and shared actions: "+tab.Header);
                CaptureElement((FrameworkElement)d.Content,"settings-"+tab.Name);
            }
            Select(d,d.AgentsTab);
            var paths=Descendants<TextBox>(d).ToArray();
            Check(paths.Length==3&&!Descendants<PasswordBox>(d).Any(),"CLI paths separate from keys");
            paths[1].Text="missing-file";
            Select(d,d.ApiTab);
            var keys=Descendants<PasswordBox>(d).ToArray();
            Check(keys.Length==3&&!Descendants<TextBox>(d).Any(),"isolated API keys");
            Select(d,d.SignalsTab);
            Check(Descendants<CheckBox>(d.SignalFields).Count()==4,"two independent notification events");
            Select(d,d.ThemeTab);
            d.Dark.IsChecked=true;
            Save(d);
            Check(d.AgentsTab.IsSelected&&d.Error.Text.Contains("Claude")&&paths[1].Text=="missing-file","invalid CLI path selects agent tab");
            paths[1].Text="";
            Select(d,d.ApiTab);
            keys[1].Password="sample";
            Select(d,d.JiraTab);
            var address=Descendants<TextBox>(d.JiraFields).First();
            address.Text="invalid";
            Select(d,d.ApiTab);
            Check(Descendants<PasswordBox>(d).ElementAt(1).Password=="sample","switching tabs retains pending input");
            keys[1].Clear();
            Save(d);
            Check(d.JiraTab.IsSelected&&d.Error.Text.Contains("Jira"),"invalid address selects Jira tab");
            d.Width=d.MinWidth;d.Height=d.MinHeight;d.UpdateLayout();
            Check(((ScrollViewer)d.JiraTab.Content).ScrollableHeight>0&&d.SaveButton.IsVisible,"small settings window scrolls content only");
            CaptureElement((FrameworkElement)d.Content,"settings-narrow");
        }
        finally{d.Close();}
        Check(before==System.Text.Json.JsonSerializer.Serialize(pref),"closing discards edits on all settings tabs");

        App.Theme(true);
        var api=Dialog(agent:"Claude");
        api.Show();
        try
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Check(api.ApiTab.IsSelected&&Descendants<PasswordBox>(api).ElementAt(1).IsFocused,"missing API key opens requested input");
            CaptureElement((FrameworkElement)api.Content,"settings-dark");
        }
        finally{api.Close();App.Theme(pref.Dark);}

        var original=(pref.Jira,pref.OnFinished,pref.Dark);
        var pathsBefore=new Dictionary<string,string>(pref.Paths);
        var save=Dialog(jira:true);
        var action=w.Dispatcher.InvokeAsync(()=>{
            try
            {
                Check(save.JiraTab.IsSelected,"Jira setup opens Jira tab");
                Descendants<TextBox>(save.JiraFields).First().Text="https://example.test/";
                Select(save,save.SignalsTab);
                Descendants<CheckBox>(save.SignalFields).First().IsChecked=true;
                Select(save,save.ThemeTab);
                save.Dark.IsChecked=true;
                Save(save);
            }
            finally{if(save.IsVisible)save.Close();}
        },DispatcherPriority.ApplicationIdle);
        try
        {
            var result=save.ShowDialog();
            await action;
            Check(result==true&&pref.Jira=="https://example.test"&&pref.OnFinished==SignalChannels.Sound&&pref.Dark,"save applies all settings tabs");
        }
        finally
        {
            (pref.Jira,pref.OnFinished,pref.Dark)=original;
            pref.Paths=pathsBefore;
            w.Flush();
        }
    }
}
