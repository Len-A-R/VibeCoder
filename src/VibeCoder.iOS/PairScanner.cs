using AVFoundation;
using CoreFoundation;
using UIKit;

namespace VibeCoder.IPhone;

internal sealed class PairScanner(Action<string> scanned) : AVCaptureMetadataOutputObjectsDelegate
{
    public override void DidOutputMetadataObjects(AVCaptureMetadataOutput output,AVMetadataObject[] items,AVCaptureConnection connection)
    {
        if(items.OfType<AVMetadataMachineReadableCodeObject>().FirstOrDefault()?.StringValue is {} value)scanned(value);
    }
    sealed class Preview(AVCaptureVideoPreviewLayer layer):UIViewController
    {
        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();layer.Frame=View!.Bounds;
        }
    }
    internal static async Task<string?> Scan()
    {
        if(!await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Video))
            throw new IOException("Разрешите доступ к камере или вставьте приглашение вручную.");
        var root=UIApplication.SharedApplication.ConnectedScenes.OfType<UIWindowScene>()
            .SelectMany(scene=>scene.Windows).FirstOrDefault(w=>w.IsKeyWindow)?.RootViewController;
        if(root==null)throw new IOException("Окно приложения недоступно.");
        using var session=new AVCaptureSession();
        using var camera=AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Video)??throw new IOException("Нет камеры.");
        using var input=AVCaptureDeviceInput.FromDevice(camera,out var error)??throw new IOException(error?.LocalizedDescription);
        using var output=new AVCaptureMetadataOutput();
        session.AddInput(input);
        if(!session.CanAddOutput(output))throw new IOException("Камера недоступна.");
        session.AddOutput(output);
        var done=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reader=new PairScanner(value=>done.TrySetResult(value));
        output.SetDelegate(reader,DispatchQueue.MainQueue);
        output.MetadataObjectTypes=AVMetadataObjectType.QRCode;
        using var layer=AVCaptureVideoPreviewLayer.FromSession(session);
        layer.VideoGravity=AVLayerVideoGravity.ResizeAspectFill;
        using var view=new Preview(layer){Title="Сканировать QR-код"};
        view.View!.Layer.AddSublayer(layer);
        view.NavigationItem.LeftBarButtonItem=new UIBarButtonItem(UIBarButtonSystemItem.Cancel,(_,_)=>done.TrySetResult(null));
        using var nav=new UINavigationController(view){ModalPresentationStyle=UIModalPresentationStyle.FullScreen};
        await root.PresentViewControllerAsync(nav,true);
        try
        {
            await Task.Run(session.StartRunning);
            if(!session.Running)throw new IOException("Камера недоступна.");
            return await done.Task;
        }
        finally
        {
            await Task.Run(session.StopRunning);
            await nav.DismissViewControllerAsync(true);
        }
    }
}
