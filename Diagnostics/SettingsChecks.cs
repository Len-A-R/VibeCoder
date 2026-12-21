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
            var gitBefore=GitConfig.Current;
            Check(d.Tabs.Items.Count==7&&d.AgentsTab.IsSelected,"settings open on local agents");
            Check(d.KimiButton is {IsVisible:true}&&d.KimiStatus!=null,"Kimi Code CLI can be installed from the agents page");
            foreach(var tab in d.Tabs.Items.Cast<TabItem>())
            {
                Select(d,tab);
                var scroller=(ScrollViewer)tab.Content;
                Check(scroller.IsVisible&&d.SaveButton.IsVisible&&d.Tabs.Items.Cast<TabItem>().Count(t=>((UIElement)t.Content).IsVisible)==1,
                    "one settings page and shared actions: "+tab.Header);
                CaptureElement((FrameworkElement)d.Content,"settings-"+tab.Name);
            }
            Select(d,d.GitTab);
            for(int i=1;i<4;i++){d.GitPage.Open(i);d.UpdateLayout();CaptureElement((FrameworkElement)d.Content,"settings-git-"+i);}
            d.GitPage.Open(1);d.UpdateLayout();
            Check(d.GitScroll.ScrollableHeight<1,"Git author preview fits the standard dialog");
            var profile=new GitAccountWindow(d,gitBefore,new GitAccount("test","Рабочий","https://git.example.test","test",Tls:GitTls.Pem))
                {WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000};
            profile.Show();await Capture(profile,"git-account");profile.Close();
            Check(await d.GitPage.ChangedOptions()==null,"unchanged Git settings preserve defaults");
            d.GitPage.Scope.SelectedIndex=0;
            d.GitPage.Author.Text="Test";
            Save(d);
            Check(d.GitTab.IsSelected&&d.Error.Text.Contains("почту"),"Git identity validation");
            d.GitPage.Email.Text="user@example.test";
            var candidate=await d.GitPage.ChangedOptions();
            Check(candidate?.Default.Email=="user@example.test"&&GitConfig.Current==gitBefore,"Git settings stay in draft until saved");
            d.GitPage.Email.Text=d.GitPage.Author.Text="";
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
            var colors=d.AccentChoices.Children.OfType<RadioButton>().ToArray();
            Check(colors.Single(c=>c.IsChecked==true).Tag as string==ThemeAccent.Default,"default accent for existing preferences");
            var originalBrand=Paint("Brand");
            colors.Single(c=>c.Tag as string=="#2966D3").IsChecked=true;
            d.UpdateLayout();
            Check(d.AccentLabel.Text=="Синий"&&d.SaveButton.Background==d.Resources["Accent"]&&
                Paint("Brand")==originalBrand&&pref.AccentColor==ThemeAccent.Default,"accent preview stays inside settings");
            CaptureElement((FrameworkElement)d.Content,"settings-accent");
            foreach(var value in colors.Select(c=>(string)c.Tag).Concat(["#000000","#FFFFFF","#FFFF00","#1AB693"]))
            {
                foreach(var dark in new[]{true,false})
                {
                    var palette=ThemeAccent.Create(ThemeAccent.Parse(value),dark);
                    var brand=ThemeAccent.Luminance(palette.Brand.Color)+.05;
                    var tint=ThemeAccent.Luminance(palette.Tint.Color)+.05;
                    if(Math.Max(brand,tint)/Math.Min(brand,tint)<4.5||1.05/(ThemeAccent.Luminance(palette.Accent.Color)+.05)<4.5)
                        throw new InvalidOperationException("accent contrast "+value);
                }
            }
            Check(ThemeAccent.Parse("invalid")==ThemeAccent.Parse(ThemeAccent.Default),"accent contrast and invalid preference fallback");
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

        var darkBeforeTest=pref.Dark;
        pref.Dark=true;
        App.Theme(true,pref.AccentColor);
        var api=Dialog(agent:"Claude");
        api.Show();
        try
        {
            await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Check(api.ApiTab.IsSelected&&Descendants<PasswordBox>(api).ElementAt(1).IsFocused,"missing API key opens requested input");
            CaptureElement((FrameworkElement)api.Content,"settings-dark");
            Select(api,api.ThemeTab);
            api.SelectAccent(ThemeAccent.Parse("#A358F0"));
            api.Width=api.MinWidth;
            api.UpdateLayout();
            Check(api.CustomSample.IsVisible&&api.AccentLabel.Text=="#A358F0"&&
                !api.AccentChoices.Children.OfType<RadioButton>().Any(x=>x.IsChecked==true),"custom colour preview in dark theme");
            CaptureElement((FrameworkElement)api.Content,"settings-accent-dark");
        }
        finally{api.Close();pref.Dark=darkBeforeTest;App.Theme(pref.Dark,pref.AccentColor);}

        var original=(pref.Jira,pref.OnFinished,pref.Dark,pref.AccentColor);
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
                save.SelectAccent(ThemeAccent.Parse("#A358F0"));
                Save(save);
            }
            finally{if(save.IsVisible)save.Close();}
        },DispatcherPriority.ApplicationIdle);
        try
        {
            var result=save.ShowDialog();
            await action;
            Check(result==true&&pref.Jira=="https://example.test"&&pref.OnFinished==SignalChannels.Sound&&pref.Dark,"save applies all settings tabs");
            var stored=System.Text.Json.JsonSerializer.Deserialize<Preferences>(w.Db.Get("settings")!)!;
            App.Theme(stored.Dark,stored.AccentColor);
            Check(stored.AccentColor=="#A358F0"&&((SolidColorBrush)Paint("Brand")).Color==
                ThemeAccent.Create(ThemeAccent.Parse("#A358F0"),true).Brand.Color,"custom accent restored from saved settings");
            var reopened=Dialog();
            try{Check(reopened.AccentLabel.Text=="#A358F0","settings reopen with saved accent");}
            finally{reopened.Close();}
        }
        finally
        {
            (pref.Jira,pref.OnFinished,pref.Dark,pref.AccentColor)=original;
            App.Theme(pref.Dark,pref.AccentColor);
            pref.Paths=pathsBefore;
            w.Flush();
        }
    }
}
