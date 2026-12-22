using Avalonia;
using Avalonia.Controls;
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
    public override void Initialize()
    {
        // macOS shows this name in the menu bar and in Hide/Quit; the default is "Avalonia Application".
        Name="Remote Explorer";
        Design.Install(this);
        if(!OperatingSystem.IsMacOS())return;
        var about=new NativeMenuItem("About Remote Explorer");
        about.Click+=async(_,_)=>{if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime{MainWindow:MainWindow window})await window.ShowAbout();};
        NativeMenu.SetMenu(this,new NativeMenu{Items={about}});
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new MainWindow(SmokeRoot,code=>desktop.Shutdown(code));
        base.OnFrameworkInitializationCompleted();
    }
}
