using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using System.Collections.Concurrent;
using System.Globalization;

namespace RemoteExplorer;
public static class OpenSsh
{
    public static string Executable {get { var configured=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_SSH");if(!string.IsNullOrWhiteSpace(configured))return configured;var standard=OperatingSystem.IsWindows()?Path.Combine(Environment.SystemDirectory,"OpenSSH","ssh.exe"):"/usr/bin/ssh";return File.Exists(standard)?standard:"ssh"; }}
    public static void ValidateHost(string host) { if(string.IsNullOrWhiteSpace(host)||host.StartsWith('-')||host.Any(char.IsWhiteSpace)||host.Any(char.IsControl)) throw new ArgumentException("Invalid SSH destination."); }
    // Use OpenSSH's own multiplexing. The private directory is short enough for Unix sockets.
    static readonly Lazy<string?> ControlDirectory = new(() => {
        if (OperatingSystem.IsWindows()) return null;
        try { return Directory.CreateTempSubdirectory("rex-").FullName; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    });
    static readonly ConcurrentDictionary<(string Host,string Lane), string> MasterPaths = new();
    public static string[] MultiplexOptions(string host,string lane="bulk") {
        var dir = ControlDirectory.Value;
        if (dir == null) return [];
        var path = MasterPaths.GetOrAdd((host,lane), key => Path.Combine(dir, Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key.Host+"\0"+key.Lane)))[..24]));
        // macOS/Linux Unix socket paths have a small length limit.
        if (System.Text.Encoding.UTF8.GetByteCount(path) >= 95) return [];
        return ["-o", "ControlMaster=auto", "-o", "ControlPersist=30", "-o", "ControlPath="+path.Replace("%","%%")];
    }
    public static async Task CloseMasters() {
        foreach (var (key,path) in MasterPaths) {
            // On some runtimes File.Exists does not report Unix-domain socket nodes.
            try {
                var info = new ProcessStartInfo(Executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                foreach(var arg in new[]{"-S",path,"-O","exit",key.Host}) info.ArgumentList.Add(arg);
                using var p = Process.Start(info); if(p==null)continue;
                var output=p.StandardOutput.ReadToEndAsync(); var error=p.StandardError.ReadToEndAsync();
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await p.WaitForExitAsync(timeout.Token); await Task.WhenAll(output,error); } catch { try {p.Kill(true);}catch{} }
            }catch{}
        }
        // Never recursively remove a live socket; idle masters expire automatically.
        if(ControlDirectory.IsValueCreated && ControlDirectory.Value is string dir) try { Directory.Delete(dir); }catch{}
    }
    public static ProcessStartInfo StartInfo(string host,string lane="bulk") { ValidateHost(host); var p=new ProcessStartInfo(Executable){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true}; foreach(var a in new[]{"-o","BatchMode=yes","-o","StrictHostKeyChecking=yes","-o","ConnectTimeout=10","-o","ServerAliveInterval=15","-o","ServerAliveCountMax=2","-o","ClearAllForwardings=yes","-o","RequestTTY=no","-o","RemoteCommand=none","-o","PermitLocalCommand=no"}) p.ArgumentList.Add(a); foreach(var a in lane=="fresh"?new[]{"-o","ControlMaster=no","-o","ControlPath=none"}:MultiplexOptions(host,lane))p.ArgumentList.Add(a); return p; }
    public static IEnumerable<string> Hosts()=>HostSettings.ConfigHosts();
    public static string Quote(string s) => "'"+s.Replace("'","'\\''")+"'";
}
// Each operation owns its helper and SSH channel. No SFTP packet handling in C#.
public sealed class SftpFileSystem : IFileSystem, IMetadataFileSystem
{
    public string Label { get; }
    public bool IsBroken => false; // Stateless operations reconnect automatically.
    readonly bool browser;
    static readonly ConcurrentDictionary<string,bool> FreshBrowserHosts=new(StringComparer.OrdinalIgnoreCase);
    private SftpFileSystem(string host,bool browser=false){Label=host;this.browser=browser;}
    // Browser metadata has a separate SSH master on Unix: transfers and previews do not share its transport.
    internal static SftpFileSystem Browser(string host){OpenSsh.ValidateHost(host);return new SftpFileSystem(host,true);}
    public sealed record FolderListing(string Path,Entry[] Entries);
    public async Task<FolderListing> Browse(string path,CancellationToken ct){
        var result=await Metadata<FolderListing>("browse",[TerminalLauncher.NormalizeRemotePath(path)],ct);
        if(!result.Path.StartsWith('/')||result.Path.Contains('\0'))throw new IOException("Invalid canonical remote path.");
        ValidateListing(result.Path,result.Entries);return result with{Path=TerminalLauncher.NormalizeRemotePath(result.Path)};
    }
    public static async Task<SftpFileSystem> Connect(string host, CancellationToken ct)
    {
        OpenSsh.ValidateHost(host);
        var fs = new SftpFileSystem(host);
        await fs.Home(ct);
        return fs;
    }
    static string Helper => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "remote-explorer-sftp.exe" : "remote-explorer-sftp");
    public string Join(string folder,string name){FileOperations.ValidateName(name);return folder.TrimEnd('/')+"/"+name;}
    public string Parent(string path)=>TerminalLauncher.RemoteParent(path);
    async Task<T> Invoke<T>(string operation, string[] args, Func<Process,CancellationToken,Task<T>> action, CancellationToken ct, bool transfer=false,bool fresh=false)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(Helper)) throw new IOException("SFTP helper not built. Run the build script or dotnet build with Go installed.");
        var ssh=OpenSsh.StartInfo(Label,fresh?"fresh":browser&&(operation is "browse" or "list" or "realpath")?"browser":"bulk");ssh.ArgumentList.Add("-s");ssh.ArgumentList.Add(Label);ssh.ArgumentList.Add("sftp");
        var psi=new ProcessStartInfo(Helper){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        psi.ArgumentList.Add(operation);foreach(var a in args)psi.ArgumentList.Add(a);
        psi.ArgumentList.Add(ssh.FileName);foreach(var a in ssh.ArgumentList)psi.ArgumentList.Add(a);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        if(!transfer)timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var p=Process.Start(psi)??throw new IOException("Cannot launch SFTP helper.");
        var stderr=p.StandardError.ReadToEndAsync();
        void Kill(){try{if(!p.HasExited)p.Kill(true);}catch{}}
        using var cancellation=timeout.Token.Register(Kill);
        try{
            var result=await action(p,timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
            var error=await stderr.WaitAsync(timeout.Token);
            if(p.ExitCode!=0)throw new IOException($"{Label}: {operation} failed: {error.Trim()}");
            return result;
        }catch(Exception ex){
            Kill();try{await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}catch{}
            if(ct.IsCancellationRequested)throw new OperationCanceledException(ct);
            if(timeout.IsCancellationRequested)throw new IOException($"{Label}: {operation} timed out.",ex);
            var error=stderr.IsCompletedSuccessfully?stderr.Result.Trim():"";
            if(error.Length>0)throw new IOException($"{Label}: {operation}: {error}",ex);
            throw;
        }
    }
    async Task<T> Metadata<T>(string op,string[] args,CancellationToken ct){
        async Task<T> Read(bool fresh){var json=await Invoke(op,args,async(p,t)=>{p.StandardInput.Close();return await p.StandardOutput.ReadToEndAsync(t);},ct,fresh:fresh);
            var value=JsonSerializer.Deserialize<T>(json);if(value is null)throw new IOException("Empty helper response.");return value;}
        bool readOnly=op is "browse" or "list" or "realpath";try{return await Read(browser&&readOnly&&FreshBrowserHosts.ContainsKey(Label));}catch(IOException ex) when(IsRetryableMetadata(op,ex.Message)&&!ct.IsCancellationRequested){if(browser)FreshBrowserHosts[Label]=true;await Task.Delay(150,ct);return await Read(true);}

    }
    internal static bool IsRetryableMetadata(string op,string error)=>(op is "browse" or "list" or "realpath")&&error.Contains("SFTP handshake",StringComparison.OrdinalIgnoreCase)&&(error.Contains("EOF",StringComparison.OrdinalIgnoreCase)||error.Contains("closed connection",StringComparison.OrdinalIgnoreCase)||error.Contains("connection reset",StringComparison.OrdinalIgnoreCase));
    public async Task<string[]> WindowsDrives(CancellationToken ct){
        var psi=OpenSsh.StartInfo(Label,"fresh");psi.ArgumentList.Add(Label);psi.ArgumentList.Add(TerminalLauncher.WindowsShellCommand("[System.IO.DriveInfo]::GetDrives() | Where-Object {$_.IsReady} | ForEach-Object {$_.Name}"));
        using var p=Process.Start(psi)??throw new IOException("Cannot query Windows drives.");p.StandardInput.Close();using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var cancel=timeout.Token.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch{}});var output=p.StandardOutput.ReadToEndAsync(timeout.Token);var error=p.StandardError.ReadToEndAsync(timeout.Token);await p.WaitForExitAsync(timeout.Token);var text=await output;var stderr=await error;
        if(p.ExitCode!=0)throw new IOException("Drive discovery failed: "+stderr.Trim());return text.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Where(x=>x.Length==3&&char.IsAsciiLetter(x[0])&&x[1]==':'&&x[2]=='\\').Select(x=>"/"+x[..2]+"/").Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();
    }
    public Task<string> Home(CancellationToken ct)=>Canonical(".",ct);
    public async Task<string> Canonical(string path,CancellationToken ct)=>TerminalLauncher.NormalizeRemotePath(await Metadata<string>("realpath",[TerminalLauncher.NormalizeRemotePath(path)],ct));
    public async Task<IReadOnlyList<Entry>> List(string path,CancellationToken ct){
        var entries=await Metadata<Entry[]>("list",[path],ct);
        ValidateListing(path,entries);return entries;
    }
    void ValidateListing(string path,Entry[] entries){foreach(var e in entries)if(e.Name is "." or ".."||e.Path!=Join(path,e.Name))throw new IOException("Invalid remote directory entry.");}
    public async Task Mkdir(string path,CancellationToken ct)=>await Metadata<bool>("mkdir",[path],ct);
    public async Task Rename(string from,string to,CancellationToken ct)=>await Metadata<bool>("rename",[from,to],ct);
    public async Task Remove(Entry e,CancellationToken ct)=>await Metadata<bool>(e.Directory&&!e.Link?"rmdir":"remove",[e.Path],ct);
    public Task Read(string path,Stream dest,Action<long> progress,CancellationToken ct)=>ReadFrom(path,0,dest,progress,ct);
    public Task Write(string path,Stream source,Action<long> progress,CancellationToken ct)=>WriteFrom(path,0,source,progress,ct);
    public async Task ReadFrom(string path,long offset,Stream dest,Action<long> progress,CancellationToken ct)=>await Invoke("read-from",[path,offset.ToString(CultureInfo.InvariantCulture)],async(p,t)=>{p.StandardInput.Close();await LocalFileSystem.Copy(p.StandardOutput.BaseStream,dest,progress,t);return true;},ct,true);
    public async Task WriteFrom(string path,long offset,Stream source,Action<long> progress,CancellationToken ct)=>await Invoke("write-from",[path,offset.ToString(CultureInfo.InvariantCulture)],async(p,t)=>{
        var drain=p.StandardOutput.BaseStream.CopyToAsync(Stream.Null,t);
        try{await LocalFileSystem.Copy(source,p.StandardInput.BaseStream,progress,t);}finally{p.StandardInput.Close();}
        await drain;return true;
    },ct,true);
    public async Task Preview(string path,Func<string,CancellationToken,Task> consume,CancellationToken ct,bool streaming=false){
        var ssh=OpenSsh.StartInfo(Label,streaming?"fresh":"preview");ssh.ArgumentList.Add("-s");ssh.ArgumentList.Add(Label);ssh.ArgumentList.Add("sftp");
        var psi=new ProcessStartInfo(Helper){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        foreach(var a in new[]{streaming?"stream":"preview",path,ssh.FileName}.Concat(ssh.ArgumentList))psi.ArgumentList.Add(a);
        using var p=Process.Start(psi)??throw new IOException("Cannot start preview helper.");var stderr=p.StandardError.ReadToEndAsync();p.StandardInput.Close();
        try{var url=await p.StandardOutput.ReadLineAsync(ct);if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="http"||uri.Host!="127.0.0.1")throw new IOException("Preview unavailable.");if(!streaming)await consume(url!,ct);else{
            using var scope=CancellationTokenSource.CreateLinkedTokenSource(ct);var consumption=consume(url!,scope.Token);var exit=p.WaitForExitAsync(scope.Token);
            try{if(await Task.WhenAny(consumption,exit)==exit){ct.ThrowIfCancellationRequested();throw new IOException("Streaming helper exited unexpectedly.");}await consumption;}
            finally{scope.Cancel();try{await consumption;}catch{}try{await exit;}catch{}}
        }}
        finally{try{if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(streaming?2:1));}catch{} if(!streaming&&Environment.GetEnvironmentVariable("REMOTE_EXPLORER_THUMB_PROFILE")=="1"){try{Console.Error.WriteLine(await stderr.WaitAsync(TimeSpan.FromMilliseconds(200)));}catch{}} }
    }
    public async Task SetMetadata(string path,Entry source,CancellationToken ct)=>await Metadata<bool>("metadata",[path,source.Modified.ToString(CultureInfo.InvariantCulture),(source.Mode is int mode?mode&511:-1).ToString(CultureInfo.InvariantCulture),source.Directory?"directory":"file"],ct);
    public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
}
