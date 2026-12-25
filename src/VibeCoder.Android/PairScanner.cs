using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Views;
using Android.Widget;
using Camera=Android.Hardware.Camera;
using ZXing;

namespace VibeCoder.Droid;

// The preview stays in the app. No photos, temporary files or external scanner.
#pragma warning disable CS0618,CA1422
[Activity(Label="Сканировать QR-код",Theme="@style/Theme.AppCompat.NoActionBar",Exported=false,
    ScreenOrientation=ScreenOrientation.Portrait,ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize)]
public sealed class PairScanner : Activity,ISurfaceHolderCallback,Camera.IPreviewCallback
{
    static TaskCompletionSource<string?>? pending;
    const string PermissionName=global::Android.Manifest.Permission.Camera;
    Camera? camera;
    ISurfaceHolder? preview;
    bool decoding;
    long next;

    internal static async Task<string?> Scan(Activity owner)
    {
        if(pending!=null)return null;
        var task=pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        try{owner.StartActivity(new Intent(owner,typeof(PairScanner)));return await task.Task;}
        finally{pending=null;}
    }
    protected override void OnCreate(global::Android.OS.Bundle? saved)
    {
        base.OnCreate(saved);
        if(pending==null){Finish();return;}
        var body=new LinearLayout(this){Orientation=Orientation.Vertical};
        var title=new TextView(this){Text="Наведите камеру на QR-код VibeCoder",TextSize=18,Gravity=GravityFlags.Center};
        title.SetPadding(24,24,24,24);
        var view=new SurfaceView(this);
        view.Holder!.AddCallback(this);
        var cancel=new Button(this){Text="Отмена"};
        cancel.Click+=(_,_)=>Finish();
        body.AddView(title);body.AddView(view,new LinearLayout.LayoutParams(-1,0,1));body.AddView(cancel);
        if(OperatingSystem.IsAndroidVersionAtLeast(35))body.SetOnApplyWindowInsetsListener(new PreviewActivity.Insets());
        SetContentView(body);
        if(CheckSelfPermission(PermissionName)!=Permission.Granted)RequestPermissions([PermissionName],74);
    }
    public override void OnRequestPermissionsResult(int code,string[] permissions,Permission[] results)
    {
        base.OnRequestPermissionsResult(code,permissions,results);
        if(code!=74)return;
        if(results.Length==0||results[0]!=Permission.Granted)Fail();
        else StartPreview();
    }
    void Fail()
    {
        pending?.TrySetException(new IOException("Камера недоступна. Разрешите доступ к камере или вставьте приглашение вручную."));
        Finish();
    }
    public void SurfaceCreated(ISurfaceHolder holder){preview=holder;StartPreview();}
    public void SurfaceChanged(ISurfaceHolder holder,global::Android.Graphics.Format format,int width,int height){}
    public void SurfaceDestroyed(ISurfaceHolder holder){preview=null;ClosePreview();}
    protected override void OnResume(){base.OnResume();StartPreview();}
    protected override void OnPause(){ClosePreview();base.OnPause();}
    protected override void OnDestroy(){pending?.TrySetResult(null);base.OnDestroy();}
    void StartPreview()
    {
        if(preview==null||camera!=null||IsFinishing||CheckSelfPermission(PermissionName)!=Permission.Granted)return;
        try
        {
            camera=Camera.Open()??throw new IOException();
            using var p=camera.GetParameters()!;
            var size=p.SupportedPreviewSizes?.OrderBy(s=>Math.Abs(s.Width-1280)).FirstOrDefault();
            if(size!=null)p.SetPreviewSize(size.Width,size.Height);
            p.PreviewFormat=global::Android.Graphics.ImageFormatType.Nv21;
            if(p.SupportedFocusModes?.Contains(Camera.Parameters.FocusModeContinuousPicture)==true)
                p.FocusMode=Camera.Parameters.FocusModeContinuousPicture;
            camera.SetParameters(p);camera.SetDisplayOrientation(90);
            camera.SetPreviewDisplay(preview);camera.SetPreviewCallback(this);camera.StartPreview();
        }
        catch{ClosePreview();Fail();}
    }
    void ClosePreview()
    {
        var current=camera;camera=null;
        if(current==null)return;
        try{current.SetPreviewCallback(null);current.StopPreview();}
        finally{current.Release();current.Dispose();}
    }
    public async void OnPreviewFrame(byte[]? data,Camera? source)
    {
        if(source==null||data==null||camera!=source||decoding||Environment.TickCount64<next)return;
        decoding=true;
        try
        {
            using var p=source.GetParameters();
            var size=p?.PreviewSize;
            if(size==null)return;
            int w=size.Width,h=size.Height;
            var frame=data.AsSpan(0,w*h).ToArray();
            var result=await Task.Run(()=>new BarcodeReaderGeneric{Options=new(){PossibleFormats=[BarcodeFormat.QR_CODE]}}
                .Decode(frame,w,h,RGBLuminanceSource.BitmapFormat.Gray8)?.Text);
            if(result!=null&&source==camera&&!IsFinishing){pending?.TrySetResult(result);Finish();}
        }
        catch(Exception){if(camera==source)Fail();}
        finally{decoding=false;next=Environment.TickCount64+160;}
    }
}
#pragma warning restore CS0618,CA1422
