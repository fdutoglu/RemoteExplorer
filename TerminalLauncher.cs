using System.Diagnostics;
using System.Text;
namespace RemoteExplorer;
public static class TerminalLauncher
{
    public static bool IsWindowsPath(string path)=>path.Length>=3&&path[0]=='/'&&char.IsAsciiLetter(path[1])&&path[2]==':'&&(path.Length==3||path[3]=='/');
    public static string NormalizeRemotePath(string path){if(path.Length>=3&&char.IsAsciiLetter(path[0])&&path[1]==':'&&(path[2]=='/'||path[2]=='\\'))path="/"+path.Replace('\\','/');return IsWindowsPath(path)&&path.Length==3?path+"/":path;}
    public static string RemoteParent(string path){path=NormalizeRemotePath(path);if(IsWindowsPath(path)&&path.Length==4)return path;var i=path.TrimEnd('/').LastIndexOf('/');return NormalizeRemotePath(i<=0?"/":path[..i]);}
    public static string WindowsNativePath(string path){if(!IsWindowsPath(path)||path.Any(char.IsControl))throw new ArgumentException("Invalid Windows SFTP directory.");return NormalizeRemotePath(path)[1..].Replace('/','\\');}
    public static string WindowsShellCommand(string script,bool interactive=false)=>"powershell.exe -NoLogo -NoProfile "+(interactive?"-NoExit ":"")+"-EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    public static string WindowsDirectoryCommand(string path)=>"Set-Location -LiteralPath '"+WindowsNativePath(path).Replace("'","''")+"'";
    public static string? ReportedDirectory(string host,string? path){
        if(string.IsNullOrWhiteSpace(path))return null;
        if(Uri.TryCreate(path,UriKind.Absolute,out var uri)&&uri.IsFile)path=host==HostSettings.Local?uri.LocalPath:Uri.UnescapeDataString(uri.AbsolutePath);
        if(path.Any(char.IsControl))return null;
        if(host!=HostSettings.Local&&path.Length>=3&&char.IsAsciiLetter(path[0])&&path[1]==':'&&(path[2]=='\\'||path[2]=='/'))path="/"+path.Replace('\\','/');
        if(host!=HostSettings.Local)path=NormalizeRemotePath(path);
        return (host==HostSettings.Local?Path.IsPathFullyQualified(path):path.StartsWith('/'))?path:null;
    }
    public static bool MatchesFolder(string browserHost,string browserPath,string terminalHost,string? reportedPath,bool exited){
        if(exited||browserHost!=terminalHost||string.IsNullOrEmpty(browserPath))return false;
        var path=ReportedDirectory(terminalHost,reportedPath);
        return path!=null&&string.Equals(browserPath,path,StringComparison.Ordinal);
    }
    public static string DirectoryCommand(string host,string path){
        if(path.Any(char.IsControl))throw new IOException("Control characters in directory names are not supported by shell synchronization.");
        if(host==HostSettings.Local&&OperatingSystem.IsWindows())throw new IOException("Use the terminal's own cd command on Windows; cmd.exe and PowerShell quoting differ.");
        return IsWindowsPath(path)?WindowsDirectoryCommand(path):"cd -- "+OpenSsh.Quote(path);
    }
    public static string RemoteCommand(string path)=>IsWindowsPath(path)?WindowsShellCommand("try { "+WindowsDirectoryCommand(path)+" -ErrorAction Stop } catch { Write-Error $_; exit 1 }",true):"cd -- "+OpenSsh.Quote(path)+" && exec \"${SHELL:-/bin/sh}\" -l";
    public static string[] Arguments(string host,string path)=>["-tt","-o","StrictHostKeyChecking=yes","-o","BatchMode=yes","-o","RemoteCommand=none","-o","ClearAllForwardings=yes","-o","PermitLocalCommand=no",host,RemoteCommand(path)];
    public static void Open(string host,string path)
    {
        bool local=host==HostSettings.Local;if(!local)OpenSsh.ValidateHost(host);
        if(OperatingSystem.IsMacOS()){
            var command=local?"cd -- "+OpenSsh.Quote(path):string.Join(" ",new[]{OpenSsh.Executable}.Concat(Arguments(host,path)).Select(OpenSsh.Quote));
            // AppleScript receives the command as argv, not as interpolated script source.
            Start("/usr/bin/osascript",["-e","on run argv","-e","tell application \"Terminal\"","-e","activate","-e","do script (item 1 of argv)","-e","end tell","-e","end run",command]);return;
        }
        if(OperatingSystem.IsWindows()){
            static string PS(string s)=>"'"+s.Replace("'","''")+"'";
            var script=local?"Set-Location -LiteralPath "+PS(path):"& "+PS(OpenSsh.Executable)+" "+string.Join(" ",Arguments(host,path).Select(PS));
            var encoded=Convert.ToBase64String(Encoding.Unicode.GetBytes(script));var args=new[]{"-NoLogo","-NoExit","-EncodedCommand",encoded};
            try{Start("wt.exe",new[]{"new-tab","powershell.exe"}.Concat(args));}catch(System.ComponentModel.Win32Exception){Start("powershell.exe",args);}return;
        }
        var shell=Environment.GetEnvironmentVariable("SHELL")??"/bin/sh";var exec=local?shell:OpenSsh.Executable;var arguments=local?Array.Empty<string>():Arguments(host,path);
        foreach(var candidate in new[]{"x-terminal-emulator","gnome-terminal","konsole","kitty","alacritty","foot","xterm"}){
            var prefix=candidate=="gnome-terminal"?new[]{"--"}:candidate is "kitty" or "foot"?Array.Empty<string>():new[]{"-e"};
            try{Start(candidate,prefix.Concat(new[]{exec}).Concat(arguments),local?path:null);return;}catch(System.ComponentModel.Win32Exception){}
        }throw new IOException("No supported terminal emulator found. Install xterm, Konsole, GNOME Terminal, Kitty, Alacritty or Foot.");
    }
    static void Start(string exe,IEnumerable<string> args,string? cwd=null){var info=new ProcessStartInfo(exe){UseShellExecute=false};if(cwd!=null)info.WorkingDirectory=cwd;foreach(var arg in args)info.ArgumentList.Add(arg);using var p=Process.Start(info)??throw new IOException("Could not start terminal.");}
}

// A browser navigation is consumed exactly once. A terminal-originated navigation
// is acknowledged without requesting a second terminal, preventing feedback loops.
public enum FolderFollowAction { None, Route, HostChanged }
public sealed class BrowserFolderFollow
{
    string? host, lastPath;
    public void Enable(string boundHost){host=boundHost;lastPath=null;}
    public void Disable(){host=null;lastPath=null;}
    public FolderFollowAction Observe(string currentHost,string path){
        if(host==null||string.IsNullOrEmpty(path))return FolderFollowAction.None;
        if(!string.Equals(host,currentHost,StringComparison.Ordinal)){Disable();return FolderFollowAction.HostChanged;}
        if(string.Equals(path,lastPath,StringComparison.Ordinal))return FolderFollowAction.None;
        lastPath=path;return FolderFollowAction.Route;
    }
    public void AcknowledgeTerminalNavigation(string currentHost,string path){if(host==currentHost)lastPath=path;}
}
