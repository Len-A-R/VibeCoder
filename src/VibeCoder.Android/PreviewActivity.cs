using Android.App;
using Android.Views;
using Android.Webkit;
using Android.Widget;

namespace VibeCoder.Droid;

[Activity(Label="Просмотр",Theme="@style/Theme.AppCompat.NoActionBar",Exported=false,
    ConfigurationChanges=global::Android.Content.PM.ConfigChanges.Orientation|global::Android.Content.PM.ConfigChanges.ScreenSize)]
public sealed class PreviewActivity : Activity
{
    internal static string? Page;
    WebView? viewer;
    sealed class LocalOnly:WebViewClient
    {
        public override bool ShouldOverrideUrlLoading(WebView? view,IWebResourceRequest? request)=>
            request?.Url?.ToString() is not ("about:blank" or "about:srcdoc");
    }
    protected override void OnCreate(global::Android.OS.Bundle? saved)
    {
        base.OnCreate(saved);
        var html=Interlocked.Exchange(ref Page,null);
        if(html==null){Finish();return;}
        var body=new LinearLayout(this){Orientation=Orientation.Vertical};
        var close=new Button(this){Text="Закрыть макет"};
        close.Click+=(_,_)=>Finish();
        body.AddView(close);
        viewer=new WebView(this);
        viewer.SetWebViewClient(new LocalOnly());
        viewer.Settings.AllowContentAccess=false;
        viewer.Settings.AllowFileAccess=false;
        viewer.Settings.BlockNetworkLoads=true;
        viewer.Settings.JavaScriptCanOpenWindowsAutomatically=false;
        viewer.Settings.JavaScriptEnabled=true;
        viewer.Settings.BuiltInZoomControls=true;
        viewer.Settings.DisplayZoomControls=false;
        body.AddView(viewer,new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent,0,1));
        SetContentView(body);
        body.SetOnApplyWindowInsetsListener(new Insets());
        viewer.LoadDataWithBaseURL(null,html,"text/html","utf-8",null);
    }
    internal sealed class Insets:Java.Lang.Object,View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View? v,WindowInsets? insets)
        {
            if(OperatingSystem.IsAndroidVersionAtLeast(30)&&insets!=null)
            {
                var inset=insets.GetInsets(WindowInsets.Type.SystemBars());
                v?.SetPadding(inset.Left,inset.Top,inset.Right,inset.Bottom);
            }
            return insets!;
        }
    }
    protected override void OnDestroy()
    {
        if(viewer!=null)
        {
            (viewer.Parent as ViewGroup)?.RemoveView(viewer);
            viewer.StopLoading();viewer.Destroy();viewer=null;
        }
        base.OnDestroy();
    }
}
