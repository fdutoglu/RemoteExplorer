using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace RemoteExplorer;
internal static class Program
{
    [STAThread] public static int Main(string[] args){
        if(ThumbnailWorker.IsCommand(args))return ThumbnailWorker.Execute(args);
        string? root=null;
        if(args.Contains("--smoke-test",StringComparer.Ordinal)){
            root=Directory.CreateTempSubdirectory("rex-native-smoke-").FullName;
            App.SmokeRoot=root;Environment.SetEnvironmentVariable("REMOTE_EXPLORER_THUMB_CACHE",Path.Combine(root,"cache"));
            args=args.Where(a=>a!="--smoke-test").ToArray();
        }
        try{return AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);}
        finally{ThumbnailWorker.Shutdown();if(root!=null)try{Directory.Delete(root,true);}catch(Exception e){Console.Error.WriteLine("Smoke fixture cleanup: "+e.Message);}}
    }
}
public sealed class App : Application
{
    internal static string? SmokeRoot;
    public override void Initialize() => Design.Install(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new MainWindow(SmokeRoot,code=>desktop.Shutdown(code));
        base.OnFrameworkInitializationCompleted();
    }
}
