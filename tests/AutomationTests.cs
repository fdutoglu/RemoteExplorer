using RemoteExplorer;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

internal static class AutomationTests
{
    static void Check(bool pass,string label){if(!pass)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);}
    static async Task Expect<T>(Func<Task> action,string label) where T:Exception {try{await action();}catch(T){Check(true,label);return;}throw new Exception("FAIL: "+label);}
    static async Task<Entry> Find(IFileSystem fs,string dir,string name,CancellationToken ct)=>(await fs.List(dir,ct)).Single(x=>x.Name==name);
    static async Task<byte[]> Hash(IFileSystem fs,string path,CancellationToken ct){using var sha=SHA256.Create();await using var sink=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write,true);await fs.Read(path,sink,_=>{},ct);await sink.FlushFinalBlockAsync(ct);return sha.Hash!;}
    static async Task WriteRandom(string path,int mib,CancellationToken ct){await using var stream=File.Create(path);var buffer=new byte[1024*1024];for(int i=0;i<mib;i++){RandomNumberGenerator.Fill(buffer);await stream.WriteAsync(buffer,ct);}}
    static bool Equal(byte[] a,byte[] b)=>CryptographicOperations.FixedTimeEquals(a,b);
    static async Task<bool> Probe(string banner,CancellationToken ct){var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();try{var endpoint=(IPEndPoint)listener.LocalEndpoint;var serve=Task.Run(async()=>{using var client=await listener.AcceptTcpClientAsync(ct);await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(banner),ct);},ct);var result=await HostSettings.ProbeSsh(IPAddress.Loopback,endpoint.Port,ct);await serve;return result;}finally{listener.Stop();}}
    static async Task TestTerminal(string host,string folder,CancellationToken ct){
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var info=new ProcessStartInfo(OpenSsh.Executable){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in TerminalLauncher.Arguments(host,folder))info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Cannot start SSH terminal");var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();using var cancel=timeout.Token.Register(()=>{try{process.Kill(true);}catch{}});
        await process.StandardInput.WriteLineAsync("printf '\\nREX_CWD:%s\\n' \"$(pwd -P)\"");await process.StandardInput.WriteLineAsync("exit");await process.StandardInput.FlushAsync();process.StandardInput.Close();
        await process.WaitForExitAsync(timeout.Token);var text=await output;var err=await errors;
        Check(process.ExitCode==0&&text.Replace("\r","").Split('\n').Any(line=>line=="REX_CWD:"+folder),"real SSH PTY starts shell in selected directory");
    }
    static async Task TestWindowsShell(string host,string folder,CancellationToken ct){
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(45));var token=timeout.Token;
        var info=new ProcessStartInfo(OpenSsh.Executable){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in TerminalLauncher.Arguments(host,folder))info.ArgumentList.Add(arg);
        using var p=Process.Start(info)??throw new IOException("Cannot start Windows terminal");
        var stderr=p.StandardError.ReadToEndAsync();var transcript=new StringBuilder();var buffer=new char[4096];var stage="startup prompt";
        using var cancel=token.Register(()=>{try{p.Kill(true);}catch{}});
        async Task<string> ReadUntil(Func<string,bool> predicate){while(true){var text=System.Text.RegularExpressions.Regex.Replace(transcript.ToString(),@"\x1B\[[0-?]*[ -/]*[@-~]", "");if(predicate(text))return text;var n=await p.StandardOutput.ReadAsync(buffer.AsMemory(),token);if(n==0)throw new IOException("Shell exited during "+stage+": "+text);transcript.Append(buffer,0,n);}}
        async Task Send(string command){await p.StandardInput.WriteAsync((command+"\r").AsMemory(),token);await p.StandardInput.FlushAsync(token);}
        bool HasPrompt(string text)=>System.Text.RegularExpressions.Regex.IsMatch(text,@"PS\s+[^>]*>");
        try{await ReadUntil(HasPrompt);stage="directory verification";var expected=TerminalLauncher.WindowsNativePath(folder).Replace("'","''");
            await Send("if ((Get-Location).ProviderPath -ieq '"+expected+"') { Write-Output ('REX_'+'CWD_OK') } else { Write-Output ('REX_'+'CWD_BAD:'+(Get-Location).ProviderPath) }");
            var result=await ReadUntil(t=>t.Contains("REX_CWD_OK")||t.Contains("REX_CWD_BAD:"));if(!result.Contains("REX_CWD_OK"))throw new IOException("Unexpected Windows directory: "+result);
            stage="command prompt";await ReadUntil(t=>{var i=t.IndexOf("REX_CWD_OK",StringComparison.Ordinal);return i>=0&&HasPrompt(t[(i+10)..]);});
            stage="shell exit";await Send("exit");var remaining=p.StandardOutput.ReadToEndAsync(token);await p.WaitForExitAsync(token);await remaining;await stderr;
            Check(p.ExitCode==0,"live Windows SSH PTY starts PowerShell in selected directory");
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new IOException("Windows shell timeout during "+stage+": "+transcript);}
    }
    static async Task TestManagedTerminal(string host,string folder,IFileSystem remote,CancellationToken ct){
        var session=new ManagedShell(host);
        if(!await session.SupportsAsync(ct)){Console.WriteLine("SKIP: same-session synchronization (remote login shell is not Bash 5.1+)");return;}
        var child=remote.Join(folder,"shell sync ' ü $(false)");await remote.Mkdir(child,ct);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(75));var token=timeout.Token;
        var info=new ProcessStartInfo(OpenSsh.Executable){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in session.Arguments(folder))info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Cannot start integrated Bash test");
        var errors=process.StandardError.ReadToEndAsync();using var cancel=token.Register(()=>{try{process.Kill(true);}catch{}});
        async Task Send(string command){await process.StandardInput.WriteLineAsync(command);await process.StandardInput.FlushAsync();}
        async Task ReadMarker(string marker){
            while(await process.StandardOutput.ReadLineAsync(token) is string line){if(line.TrimEnd('\r')==marker)return;}
            throw new IOException("Shell exited before marker: "+marker+"; "+await errors);
        }
        async Task<string> RequestWhenReady(string path){
            string result="unavailable";
            for(int i=0;i<12;i++){result=await session.RequestAsync(path,token);if(result is not ("busy" or "unavailable"))return result;await Task.Delay(200,token);}
            return result;
        }
        try{
            await Send("rex_state=preserved; printf '\\nREX_STATE:%s:%s\\n' \"$rex_state\" \"$PWD\"");await ReadMarker("REX_STATE:preserved:"+folder);
            var first=await RequestWhenReady(child);Check(first=="applied","live managed Bash accepts idle directory change ("+first+")");
            await Send("printf '\\nREX_STATE:%s:%s\\n' \"$rex_state\" \"$PWD\"");await ReadMarker("REX_STATE:preserved:"+child);
            Check(true,"live same shell, variable retained and literal Unicode/quoted directory name");
            await Send("printf '\\nREX_BUSY\\n'; sleep 6; printf '\\nREX_BUSY_END:%s\\n' \"$PWD\"");await ReadMarker("REX_BUSY");
            Check(await session.RequestAsync(folder,token)=="busy","live running command rejects directory request");
            await ReadMarker("REX_BUSY_END:"+child);Check(true,"live foreground command completed in original cwd");
            Check(await RequestWhenReady(folder)=="applied","live same-session sync works after command exits");
            Check(await RequestWhenReady(remote.Join(folder,"does-not-exist"))=="failed","live missing directory rejected");
            await Send("printf '\\nREX_STATE:%s:%s\\n' \"$rex_state\" \"$PWD\"");await ReadMarker("REX_STATE:preserved:"+folder);
            await Send("exit");process.StandardInput.Close();var remaining=process.StandardOutput.ReadToEndAsync();await process.WaitForExitAsync(token);await Task.WhenAll(remaining,errors);
            Check(process.ExitCode==0&&!await session.SessionExistsAsync(token),"live managed shell exits normally and removes private session files");
        }finally{try{if(!process.HasExited)process.Kill(true);}catch{}}
    }
    static async Task<double> Scp(string source,string dest,int mib,CancellationToken ct){
        var info=new ProcessStartInfo("scp"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-B","-o","Compression=no","-o","StrictHostKeyChecking=yes","-o","ClearAllForwardings=yes","-o","ConnectTimeout=10",source,dest})info.ArgumentList.Add(arg);
        var clock=Stopwatch.StartNew();using var process=Process.Start(info)??throw new IOException("Cannot start scp");var error=process.StandardError.ReadToEndAsync();var output=process.StandardOutput.ReadToEndAsync();using var cancel=ct.Register(()=>{try{process.Kill(true);}catch{}});await process.WaitForExitAsync(ct);await Task.WhenAll(error,output);if(process.ExitCode!=0)throw new IOException("SCP: "+await error);return mib/clock.Elapsed.TotalSeconds;
    }
    public static async Task Run(string root,CancellationToken ct){
        var settingsPath=Path.Combine(root,"settings","settings.json");var settings=new HostSettings{Hosts=["test-host"],Favorites=[new("test-host","/tmp/test")],DiscoveryPorts=[22,2222,54321],ParallelTransfers=3,LeftGrid=true,RightGrid=false,LeftThumbnailSize=144,RightThumbnailSize=96,Theme="Dark",EnableThumbnails=false,ThumbnailCacheMiB=512,ThumbnailCacheDays=14,WindowWidth=1400,WindowHeight=900,SidebarVisible=false,DrawerHeight=320};settings.SetDeviceName("test-host","Studio workstation");settings.Save(settingsPath);var saved=HostSettings.Load(settingsPath);
        Check(saved.DisplayName("test-host")=="Studio workstation"&&saved.Hosts.Contains("test-host")&&saved.DisplayName("other")=="other","device display names persist without changing SSH identity");saved.SetDeviceName("test-host",null);Check(saved.DisplayName("test-host")=="test-host","reset device name restores original identity");
        Check(saved.Hosts.SequenceEqual(settings.Hosts)&&saved.Favorites.SequenceEqual(settings.Favorites)&&saved.DiscoveryPorts.SequenceEqual(settings.DiscoveryPorts),"saved hosts, bookmarks and custom ports roundtrip");
        Check(saved.LeftGrid&&!saved.RightGrid&&saved.LeftThumbnailSize==144&&saved.RightThumbnailSize==96&&saved.Theme=="Dark"&&saved.ParallelTransfers==3&&!saved.EnableThumbnails,"independent view settings roundtrip");
        Check(saved.WindowWidth==1400&&saved.WindowHeight==900&&!saved.SidebarVisible&&saved.DrawerHeight==320,"workspace chrome settings roundtrip");
        Check(saved.ThumbnailCacheMiB==512&&saved.ThumbnailCacheDays==14,"thumbnail cache policy roundtrip");
        File.WriteAllText(settingsPath,"not JSON");Check(HostSettings.Load(settingsPath).DiscoveryPorts.SequenceEqual(new[]{22}),"invalid settings fall back to defaults");
        var metadataRoot=Path.Combine(root,"metadata");Directory.CreateDirectory(metadataRoot);var metaSource=Path.Combine(metadataRoot,"source.txt");await File.WriteAllTextAsync(metaSource,"metadata",ct);var stamp=new DateTime(2024,2,3,4,5,6,DateTimeKind.Utc);File.SetLastWriteTimeUtc(metaSource,stamp);if(!OperatingSystem.IsWindows())File.SetUnixFileMode(metaSource,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.GroupRead);
        await using(var metaFs=new LocalFileSystem()){var e=await Find(metaFs,metadataRoot,"source.txt",ct);await FileOperations.Copy(metaFs,await FileOperations.Snapshot(metaFs,e,ct),metaFs,metadataRoot,"copy.txt",_=>{},ct,true,true);var result=await Find(metaFs,metadataRoot,"copy.txt",ct);Check(result.Modified==e.Modified&&result.Mode==e.Mode,"local regular file metadata preserved");}
        await using(var fs=new LocalFileSystem()){
            var dir=Path.Combine(metadataRoot,"folder");Directory.CreateDirectory(dir);await File.WriteAllTextAsync(Path.Combine(dir,"child"),"child",ct);Directory.SetLastWriteTimeUtc(dir,stamp);if(!OperatingSystem.IsWindows())File.SetUnixFileMode(dir,(UnixFileMode)488); // 0750
            var entry=await Find(fs,metadataRoot,"folder",ct);await FileOperations.Copy(fs,await FileOperations.Snapshot(fs,entry,ct),fs,metadataRoot,"folder-copy",_=>{},ct,true,true);var copied=await Find(fs,metadataRoot,"folder-copy",ct);Check(copied.Modified==entry.Modified&&copied.Mode==entry.Mode,"local directory metadata preserved");
            var journalDir=Path.Combine(root,"journal");var j=new TransferJournal(journalDir);var file=Path.Combine(metadataRoot,"recovery.bin");var data=RandomNumberGenerator.GetBytes(262144);await File.WriteAllBytesAsync(file,data,ct);var source=await Find(fs,metadataRoot,"recovery.bin",ct);var canonical=await fs.Canonical(metadataRoot,ct);var job=new RecoveryJob(Guid.NewGuid(),fs.Label,source,fs.Label,canonical,"recovered.bin",false);
            using(j.Lock(job.Id)){j.Save(job);await File.WriteAllBytesAsync(fs.Join(canonical,FileOperations.StageName(job.Id)),data[..65536],ct);}
            var reopened=new TransferJournal(journalDir);Check(reopened.Pending().Single()==job,"recovery journal survives reopening");using(reopened.Lock(job.Id)){await TransferJournal.Resume(reopened.Read(job.Id),fs,fs,_=>{},ct);reopened.Complete(job.Id);}Check(File.ReadAllBytes(fs.Join(canonical,job.Name)).SequenceEqual(data)&&reopened.Pending().Length==0,"restart recovery verifies and commits partial file");
            var clash=job with{Id=Guid.NewGuid()};await Expect<IOException>(()=>TransferJournal.Resume(clash,fs,fs,_=>{},ct),"restart recovery refuses existing final target");
            var corrupt=job with{Id=Guid.NewGuid(),Name="corrupt-recovery.bin"};await File.WriteAllBytesAsync(fs.Join(canonical,FileOperations.StageName(corrupt.Id)),new byte[65536],ct);await Expect<IOException>(()=>TransferJournal.Resume(corrupt,fs,fs,_=>{},ct),"restart recovery rejects corrupt partial");Check(!File.Exists(fs.Join(canonical,corrupt.Name)),"corrupt recovery never commits");
            var changed=job with{Id=Guid.NewGuid(),Name="changed-recovery.bin",Source=source with{Modified=source.Modified-1000}};await Expect<IOException>(()=>TransferJournal.Resume(changed,fs,fs,_=>{},ct),"restart recovery rejects changed source metadata");
        }
        Check(TerminalLauncher.ReportedDirectory("test-host","file://test-host/home/test/a%20b")=="/home/test/a b"&&TerminalLauncher.ReportedDirectory("test-host","relative")==null&&TerminalLauncher.ReportedDirectory("test-host","/bad\nname")==null,"OSC 7 directory validation");
        Check(TerminalLauncher.MatchesFolder("host","/home/test/a b","host","file://host/home/test/a%20b",false),"folder terminal reuses matching reported directory");
        Check(!TerminalLauncher.MatchesFolder("host","/home/test","other","/home/test",false)&&!TerminalLauncher.MatchesFolder("host","/home/test","host","/home/test",true)&&!TerminalLauncher.MatchesFolder("host","/home/test","host",null,false)&&!TerminalLauncher.MatchesFolder("host","/home/test","host","/home/other",false),"folder terminal never reuses mismatched, exited or unreported session");
        Check(TerminalLauncher.RemoteParent("/D:/Movies")=="/D:/"&&TerminalLauncher.RemoteParent("/D:")=="/D:/"&&TerminalLauncher.RemoteParent("/D:/")=="/D:/"&&TerminalLauncher.RemoteParent("/home/user")=="/home","Windows drive roots stop at drive boundary");
        Check(TerminalLauncher.WindowsNativePath("/D:/Movies/a ' b")=="D:\\Movies\\a ' b"&&TerminalLauncher.WindowsDirectoryCommand("/D:/Movies/a ' b").EndsWith("a '' b'"),"Windows terminal path conversion and literal quoting");
        Check(TerminalLauncher.NormalizeRemotePath("D:\\Movies")=="/D:/Movies"&&TerminalLauncher.ReportedDirectory("win","D:\\Movies")=="/D:/Movies","Windows absolute path and directory reporting");
        var winArgs=TerminalLauncher.RemoteCommand("/D:/Movies/a ' b");var decoded=Encoding.Unicode.GetString(Convert.FromBase64String(winArgs.Split(' ').Last()));Check(winArgs.StartsWith("powershell.exe ")&&decoded.Contains("Set-Location -LiteralPath")&&decoded.Contains("a '' b'"),"Windows terminal uses encoded PowerShell command");
        Check(SftpFileSystem.IsRetryableMetadata("browse","SFTP handshake: unexpected EOF")&&!SftpFileSystem.IsRetryableMetadata("rename","SFTP handshake: unexpected EOF")&&!SftpFileSystem.IsRetryableMetadata("list","Permission denied"),"only read-only transient handshake failures eligible for retry");
        Check(OpenSsh.StartInfo("host","fresh").ArgumentList.Contains("ControlPath=none"),"fresh retry disables SSH multiplexing");
        var follow=new BrowserFolderFollow();follow.Enable("host");
        Check(follow.Observe("host","/one")==FolderFollowAction.Route&&follow.Observe("host","/one")==FolderFollowAction.None,"browser follow routes one time per location");
        Check(follow.Observe("host","/two")==FolderFollowAction.Route,"browser follow detects new directory");
        follow.AcknowledgeTerminalNavigation("host","/three");
        Check(follow.Observe("host","/three")==FolderFollowAction.None,"terminal navigation does not cause browser follow feedback");
        Check(follow.Observe("other","/three")==FolderFollowAction.HostChanged&&follow.Observe("other","/four")==FolderFollowAction.None,"browser follow stops on host change");
        follow.Enable("other");follow.Disable();Check(follow.Observe("other","/four")==FolderFollowAction.None,"browser follow opt out");
        Check(TerminalLauncher.DirectoryCommand("test-host","/home/test/a'b")=="cd -- "+OpenSsh.Quote("/home/test/a'b"),"copy cd command uses POSIX quoting");
        await using(var fs=new LocalFileSystem()){
            var qRoot=Path.Combine(root,"pending-queue");Directory.CreateDirectory(qRoot);var srcFolder=Path.Combine(qRoot,"source");Directory.CreateDirectory(srcFolder);await File.WriteAllTextAsync(Path.Combine(srcFolder,"hello.txt"),"queued data",ct);Directory.CreateDirectory(Path.Combine(srcFolder,"empty"));
            var canonical=await fs.Canonical(qRoot,ct);var dir=await Find(fs,qRoot,"source",ct);var tree=await FileOperations.Snapshot(fs,dir,ct);var file=await Find(fs,srcFolder,"hello.txt",ct);
            var j=new TransferJournal(Path.Combine(root,"pending-journal"));var fileJob=new RecoveryJob(Guid.NewGuid(),fs.Label,file,fs.Label,canonical,"queued-file.txt",true);var dirJob=new RecoveryJob(Guid.NewGuid(),fs.Label,dir,fs.Label,canonical,"queued-dir",true,tree);
            using(j.Lock(fileJob.Id))j.Save(fileJob);using(j.Lock(dirJob.Id))j.Save(dirJob);
            var reopened=new TransferJournal(Path.Combine(root,"pending-journal"));Check(reopened.Pending().Length==2,"pending file and directory jobs survive reopening before start");
            var intent=new QueuedTransferIntent(Guid.NewGuid(),fs.Label,dir,fs.Label,canonical,true,true,2);using(reopened.Lock(intent.Id)){reopened.SaveIntent(intent);}
            var again=new TransferJournal(Path.Combine(root,"pending-journal"));Check(again.PendingIntents().Single()==intent,"unprepared directory queue intent survives reopening");
            using(again.Lock(intent.Id)){var promoted=new RecoveryJob(intent.Id,fs.Label,dir,fs.Label,canonical,"promoted-dir",true,tree);again.Save(promoted);Check(again.PendingIntents().Length==0&&again.Pending().Any(x=>x.Id==intent.Id),"prepared record supersedes waiting intent without duplicate recovery");again.Complete(intent.Id);}
            Check(again.PendingIntents().Length==0&&again.Pending().All(x=>x.Id!=intent.Id),"completing prepared record removes stale waiting intent");
            using(reopened.Lock(fileJob.Id)){await TransferJournal.Resume(reopened.Read(fileJob.Id),fs,fs,_=>{},ct);reopened.Complete(fileJob.Id);}Check(File.ReadAllText(Path.Combine(canonical,fileJob.Name))=="queued data","queued file starts without existing partial");
            using(reopened.Lock(dirJob.Id)){await TransferJournal.Resume(reopened.Read(dirJob.Id),fs,fs,_=>{},ct);reopened.Complete(dirJob.Id);}Check(File.ReadAllText(Path.Combine(canonical,dirJob.Name,"hello.txt"))=="queued data"&&Directory.Exists(Path.Combine(canonical,dirJob.Name,"empty"))&&reopened.Pending().Length==0,"queued directory starts from persisted tree");
            var interrupted=dirJob with{Id=Guid.NewGuid(),Name="partial-dir"};var partial=fs.Join(canonical,FileOperations.StageName(interrupted.Id));Directory.CreateDirectory(partial);await File.WriteAllTextAsync(Path.Combine(partial,"sentinel"),"keep",ct);await Expect<IOException>(()=>TransferJournal.Resume(interrupted,fs,fs,_=>{},ct),"interrupted directory stage refused safely");Check(File.ReadAllText(Path.Combine(partial,"sentinel"))=="keep"&&!Directory.Exists(fs.Join(canonical,interrupted.Name)),"interrupted directory stage left untouched");
            var fileNode=await FileOperations.Snapshot(fs,file,ct);Check(!await FileOperations.Copy(fs,fileNode,fs,canonical,"unverified.txt",_=>{},ct,false),"ordinary unchecked copy reports no SHA-256");Check(await FileOperations.Copy(fs,fileNode,fs,canonical,"verified.txt",_=>{},ct,true),"verified copy reports SHA-256");
            var valid=dirJob with{Id=Guid.NewGuid(),Name="resumed-dir"};var validStage=fs.Join(canonical,FileOperations.StageName(valid.Id));Directory.CreateDirectory(validStage);await File.WriteAllTextAsync(Path.Combine(validStage,"hello.txt"),"queued",ct);await TransferJournal.Resume(valid,fs,fs,_=>{},ct);Check(File.ReadAllText(Path.Combine(canonical,valid.Name,"hello.txt"))=="queued data"&&Directory.Exists(Path.Combine(canonical,valid.Name,"empty"))&&!Directory.Exists(validStage),"restart recovery resumes partial directory and verifies tree");
            var bad=dirJob with{Id=Guid.NewGuid(),Name="bad-partial-dir"};var badStage=fs.Join(canonical,FileOperations.StageName(bad.Id));Directory.CreateDirectory(badStage);await File.WriteAllTextAsync(Path.Combine(badStage,"hello.txt"),"broken data",ct);await Expect<IOException>(()=>TransferJournal.Resume(bad,fs,fs,_=>{},ct),"corrupt complete directory member refused");Check(Directory.Exists(badStage)&&!Directory.Exists(Path.Combine(canonical,bad.Name)),"corrupt directory stage preserved without publication");
            await File.AppendAllTextAsync(Path.Combine(srcFolder,"hello.txt"),"changed",ct);var changed=dirJob with{Id=Guid.NewGuid(),Name="changed-dir"};await Expect<IOException>(()=>TransferJournal.Resume(changed,fs,fs,_=>{},ct),"queued directory rejects changed tree");
        }
        var fakeHome=Path.Combine(root,"home");var ssh=Path.Combine(fakeHome,".ssh");Directory.CreateDirectory(Path.Combine(ssh,"conf.d"));File.WriteAllText(Path.Combine(ssh,"config"),"Host alpha beta *.example !excluded\nInclude conf.d/*.conf\n");File.WriteAllText(Path.Combine(ssh,"conf.d","a.conf"),"Host custom-port\n Port 2222\n");Check(HostSettings.ConfigHosts(fakeHome).SequenceEqual(new[]{"alpha","beta","custom-port"}),"SSH alias and Include parsing (isolated config)");
        Check(await Probe("notice\r\nSSH-2.0-Test\r\n",ct),"SSH discovery accepts banner on nonstandard loopback port");Check(!await Probe("HTTP/1.1 200 OK\r\n",ct),"SSH discovery rejects non-SSH listener");
        foreach(var invalid in new[]{"-oProxyCommand=bad","user name","bad\nname"})await Expect<ArgumentException>(()=>{OpenSsh.ValidateHost(invalid);return Task.CompletedTask;},"unsafe SSH destination rejected");
        var host=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_TEST_HOST");if(string.IsNullOrWhiteSpace(host)){Console.WriteLine("SKIP: real SSH tests (set REMOTE_EXPLORER_TEST_HOST)");return;}
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromMinutes(20));ct=deadline.Token;
        var localRoot=Path.Combine(root,"live");Directory.CreateDirectory(localRoot);await using var local=new LocalFileSystem();
        await using var remote=await SftpFileSystem.Connect(host,ct);var home=await remote.Home(ct);var unique="remote-explorer-autotest-"+Guid.NewGuid().ToString("N");var folder=remote.Join(home,unique);
        await remote.Mkdir(folder,ct);Console.WriteLine("INFO: isolated remote fixture: "+folder);
        try{
            Check(await remote.Canonical(folder,ct)==folder,"live SFTP canonical directory");
            await using var browser=SftpFileSystem.Browser(host);var firstBrowse=await browser.Browse(folder+"/.",ct);
            Check(firstBrowse.Path==folder&&firstBrowse.Entries.Length==0,"live combined browser canonical and directory listing");
            await TestTerminal(host,folder,ct);
            await TestManagedTerminal(host,folder,remote,ct);
            var tree=Path.Combine(localRoot,"tree");Directory.CreateDirectory(Path.Combine(tree,"inner","empty"));var bytes=RandomNumberGenerator.GetBytes(2*1024*1024+13);var unusual="çığ ' file #.bin";await File.WriteAllBytesAsync(Path.Combine(tree,"inner",unusual),bytes,ct);await File.WriteAllBytesAsync(Path.Combine(tree,"zero.bin"),Array.Empty<byte>(),ct);
            var treeNode=await FileOperations.Snapshot(local,await Find(local,localRoot,"tree",ct),ct);await FileOperations.Copy(local,treeNode,remote,folder,"tree",_=>{},ct,true);
            var remoteTree=await Find(remote,folder,"tree",ct);var remoteNode=await FileOperations.Snapshot(remote,remoteTree,ct);await FileOperations.Copy(remote,remoteNode,local,localRoot,"roundtrip",_=>{},ct,true);
            Check(File.ReadAllBytes(Path.Combine(localRoot,"roundtrip","inner",unusual)).SequenceEqual(bytes)&&Directory.Exists(Path.Combine(localRoot,"roundtrip","inner","empty"))&&new FileInfo(Path.Combine(localRoot,"roundtrip","zero.bin")).Length==0,"live nested tree, Unicode filename, empty folder/file and verified roundtrip");
            var metaEntry=await Find(local,metadataRoot,"source.txt",ct);await FileOperations.Copy(local,await FileOperations.Snapshot(local,metaEntry,ct),remote,folder,"metadata.txt",_=>{},ct,true,true);var metaRemote=await Find(remote,folder,"metadata.txt",ct);
            Check(metaRemote.Modified==metaEntry.Modified&&(metaEntry.Mode==null||metaRemote.Mode==metaEntry.Mode),"live regular file timestamp and POSIX mode upload");
            await FileOperations.Copy(remote,await FileOperations.Snapshot(remote,metaRemote,ct),local,metadataRoot,"download.txt",_=>{},ct,true,true);var metaResult=await Find(local,metadataRoot,"download.txt",ct);Check(metaResult.Modified==metaRemote.Modified&&(OperatingSystem.IsWindows()||metaResult.Mode==metaRemote.Mode),"live regular file timestamp and POSIX mode download");
            var directoryEntry=await Find(local,metadataRoot,"folder",ct);await FileOperations.Copy(local,await FileOperations.Snapshot(local,directoryEntry,ct),remote,folder,"metadata-folder",_=>{},ct,true,true);var remoteDirectory=await Find(remote,folder,"metadata-folder",ct);Check(remoteDirectory.Modified==directoryEntry.Modified&&(directoryEntry.Mode==null||remoteDirectory.Mode==directoryEntry.Mode),"live directory timestamp and POSIX mode upload");await FileOperations.Copy(remote,await FileOperations.Snapshot(remote,remoteDirectory,ct),local,metadataRoot,"folder-download",_=>{},ct,true,true);var downloadedDirectory=await Find(local,metadataRoot,"folder-download",ct);Check(downloadedDirectory.Modified==remoteDirectory.Modified&&(OperatingSystem.IsWindows()||downloadedDirectory.Mode==remoteDirectory.Mode),"live directory timestamp and POSIX mode download");
            var recovery= new RecoveryJob(Guid.NewGuid(),local.Label,metaEntry,remote.Label,folder,"recovered-meta.txt",false);await using(var prefix=new MemoryStream(Encoding.UTF8.GetBytes("meta")))await remote.Write(remote.Join(folder,FileOperations.StageName(recovery.Id)),prefix,_=>{},ct);await TransferJournal.Resume(recovery,local,remote,_=>{},ct);Check(Equal(await Hash(local,metaEntry.Path,ct),await Hash(remote,remote.Join(folder,recovery.Name),ct)),"live restart recovery from partial SFTP file");
            var queuedDir=new RecoveryJob(Guid.NewGuid(),local.Label,treeNode.Entry,remote.Label,folder,"queued-tree",true,treeNode);var liveJournal=new TransferJournal(Path.Combine(root,"live-queue"));using(liveJournal.Lock(queuedDir.Id)){liveJournal.Save(queuedDir);await TransferJournal.Resume(liveJournal.Read(queuedDir.Id),local,remote,_=>{},ct);liveJournal.Complete(queuedDir.Id);}Check((await remote.List(folder,ct)).Any(e=>e.Name=="queued-tree"&&e.Directory),"live queued directory recovered from persisted snapshot");
            var partialDir=queuedDir with{Id=Guid.NewGuid(),Name="resumed-tree"};var partialRoot=remote.Join(folder,FileOperations.StageName(partialDir.Id));await remote.Mkdir(partialRoot,ct);var inner=remote.Join(partialRoot,"inner");await remote.Mkdir(inner,ct);await using(var prefix=new MemoryStream(bytes[..65536]))await remote.Write(remote.Join(inner,unusual),prefix,_=>{},ct);await TransferJournal.Resume(partialDir,local,remote,_=>{},ct);var resumedRoot=remote.Join(folder,partialDir.Name);Check(Equal(await Hash(local,Path.Combine(tree,"inner",unusual),ct),await Hash(remote,remote.Join(remote.Join(resumedRoot,"inner"),unusual),ct))&&(await remote.List(remote.Join(resumedRoot,"inner"),ct)).Any(x=>x.Name=="empty"&&x.Directory),"live restart recovery resumes partial directory and verifies tree");
            await Expect<IOException>(()=>FileOperations.Copy(local,treeNode,remote,folder,"tree",_=>{},ct),"live collision blocked");
            await using var remote2=await SftpFileSystem.Connect(host,ct);await FileOperations.Copy(remote,remoteNode,remote2,folder,"streamed",_=>{},ct,true);Check((await remote2.List(folder,ct)).Any(x=>x.Name=="streamed"),"live remote-to-remote via two sessions");
            var renamed=remote.Join(folder,"renamed");await remote.Rename(remoteTree.Path,renamed,ct);Check((await remote.List(folder,ct)).All(x=>x.Name!="tree"),"live rename");await FileOperations.Delete(remote,await Find(remote,folder,"renamed",ct),ct);Check((await remote.List(folder,ct)).All(x=>x.Name!="renamed"),"live recursive delete");
            var mib=64;if(int.TryParse(Environment.GetEnvironmentVariable("REMOTE_EXPLORER_TEST_MIB"),out var requested)&&requested is >=16 and <=1024)mib=requested;
            var large=Path.Combine(localRoot,"large.bin");await WriteRandom(large,mib,ct);var node=await FileOperations.Snapshot(local,await Find(local,localRoot,"large.bin",ct),ct);var expected=await Hash(local,large,ct);
            var clock=Stopwatch.StartNew();await FileOperations.Copy(local,node,remote,folder,"large.bin",_=>{},ct);clock.Stop();var upload=mib/clock.Elapsed.TotalSeconds;Console.WriteLine($"METRIC: upload {upload:F2} MiB/s ({mib} MiB, full operation, no readback)");
            var largeRemote=await Find(remote,folder,"large.bin",ct);Check(Equal(expected,await Hash(remote,largeRemote.Path,ct)),"live large upload SHA-256");
            clock.Restart();await FileOperations.Copy(remote,await FileOperations.Snapshot(remote,largeRemote,ct),local,localRoot,"download.bin",_=>{},ct);clock.Stop();var download=mib/clock.Elapsed.TotalSeconds;Console.WriteLine($"METRIC: download {download:F2} MiB/s ({mib} MiB, full operation, no readback)");Check(Equal(expected,await Hash(local,Path.Combine(localRoot,"download.bin"),ct)),"live large download SHA-256");
            if(Environment.GetEnvironmentVariable("REMOTE_EXPLORER_TEST_BENCHMARK")=="1"&&!host.Contains(':')&&!host.Contains('/')){
                var scpPath=remote.Join(folder,"native-scp.bin");var nativeUp=await Scp(large,host+":"+scpPath,mib,ct);var nativeDown=await Scp(host+":"+scpPath,Path.Combine(localRoot,"native-download.bin"),mib,ct);
                Check(Equal(expected,await Hash(local,Path.Combine(localRoot,"native-download.bin"),ct)),"native SCP benchmark SHA-256");Console.WriteLine($"METRIC: SCP upload {nativeUp:F2} MiB/s; download {nativeDown:F2} MiB/s; app/SCP ratios {upload/nativeUp:P1} / {download/nativeDown:P1} (diagnostic only)");
                            int repeats=3;if(int.TryParse(Environment.GetEnvironmentVariable("REMOTE_EXPLORER_DOWNLOAD_ROUNDS"),out var rounds))repeats=Math.Clamp(rounds,1,5);
                var appRates=new List<double>();var scpRates=new List<double>();
                for(int sample=0;sample<repeats;sample++){
                    string appName=$"paired-app-{sample}.bin",scpName=$"paired-scp-{sample}.bin";var appPath=Path.Combine(localRoot,appName);var scpLocal=Path.Combine(localRoot,scpName);
                    var snapshot=await FileOperations.Snapshot(remote,largeRemote,ct);
                    async Task AppDownload(){var timer=Stopwatch.StartNew();await FileOperations.Copy(remote,snapshot,local,localRoot,appName,_=>{},ct);timer.Stop();appRates.Add(mib/timer.Elapsed.TotalSeconds);}
                    async Task ScpDownload(){scpRates.Add(await Scp(host+":"+largeRemote.Path,scpLocal,mib,ct));}
                    if(sample%2==0){await AppDownload();await ScpDownload();}else{await ScpDownload();await AppDownload();}
                    Check(Equal(expected,await Hash(local,appPath,ct))&&Equal(expected,await Hash(local,scpLocal,ct)),"paired download benchmark SHA-256");
                    Console.WriteLine($"METRIC: paired download {sample+1}/{repeats}: app {appRates[^1]:F2} MiB/s, SCP {scpRates[^1]:F2} MiB/s, ratio {appRates[^1]/scpRates[^1]:P1}");File.Delete(appPath);File.Delete(scpLocal);
                }
                double Median(IEnumerable<double> values){var sorted=values.Order().ToArray();int n=sorted.Length;return n%2==0?(sorted[n/2-1]+sorted[n/2])/2:sorted[n/2];}
                Console.WriteLine($"METRIC: paired download median app {Median(appRates):F2} MiB/s, SCP {Median(scpRates):F2} MiB/s, ratio {Median(appRates.Zip(scpRates,(a,b)=>a/b)):P1} (diagnostic only)");
            }else Console.WriteLine("SKIP: native SCP benchmark (enable REMOTE_EXPLORER_TEST_BENCHMARK=1 with a standard host/alias)");
            using(var one=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                int threshold=1024*1024;long moved=0;var cancelled=Expect<OperationCanceledException>(()=>FileOperations.Copy(local,node,remote,folder,"cancelled.bin",n=>{if(Interlocked.Add(ref moved,n)>=threshold)one.Cancel();},one.Token,true),"live individual cancellation");
                var other1=FileOperations.Copy(local,node,remote,folder,"parallel-1.bin",_=>{},ct,true);var other2=FileOperations.Copy(local,node,remote,folder,"parallel-2.bin",_=>{},ct,true);
                var browseClock=Stopwatch.StartNew();var during=await browser.Browse(folder,ct);browseClock.Stop();Check(during.Path==folder&&during.Entries.Any(e=>e.Name=="large.bin"),"live independent browser listing during parallel transfers");Console.WriteLine($"METRIC: browser listing during transfer {browseClock.Elapsed.TotalMilliseconds:F1} ms");
                await Task.WhenAll(cancelled,other1,other2);
                var contents=await remote.List(folder,ct);Check(!contents.Any(x=>x.Name=="cancelled.bin"||x.Name.EndsWith(".partial",StringComparison.Ordinal)),"live cancelled stage cleaned");Check(Equal(expected,await Hash(remote,remote.Join(folder,"parallel-1.bin"),ct))&&Equal(expected,await Hash(remote,remote.Join(folder,"parallel-2.bin"),ct)),"live parallel copies survive individual cancellation");
            }
            await remote.Preview(largeRemote.Path,async(url,t)=>{using var http=new HttpClient(new HttpClientHandler{UseProxy=false});using var request=new HttpRequestMessage(HttpMethod.Get,url);request.Headers.Range=new RangeHeaderValue(100,199);using var response=await http.SendAsync(request,t);var actual=await response.Content.ReadAsByteArrayAsync(t);await using var file=File.OpenRead(large);file.Position=100;var sample=new byte[100];await file.ReadExactlyAsync(sample,t);Check(response.StatusCode==HttpStatusCode.PartialContent&&actual.SequenceEqual(sample),"live SFTP preview HTTP range bytes");var bad=new Uri(new Uri(url),"/invalid");using var rejected=await http.GetAsync(bad,t);Check(rejected.StatusCode==HttpStatusCode.NotFound,"live preview rejects unknown token");},ct);
            // Optional real fault injection: the destination wrapper writes a confirmed prefix to the real server, then fails once.
            await using(var interrupted=new InterruptedFileSystem(remote,false)){
                var resumedVerified=await FileOperations.Copy(local,node,interrupted,folder,"resumed.bin",_=>{},ct,false);Check(resumedVerified,"live resumed transfer reports mandatory SHA-256 despite unchecked option");Check(interrupted.ResumeOffset>0,"live injected interruption resumes at nonzero offset");Check(Equal(expected,await Hash(remote,remote.Join(folder,"resumed.bin"),ct)),"live resumed file SHA-256");
            }
            var otherHost=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_TEST_HOST_2");if(!string.IsNullOrWhiteSpace(otherHost)){await using var second=await SftpFileSystem.Connect(otherHost,ct);var h=await second.Home(ct);var n=unique+"-second";var f=second.Join(h,n);await second.Mkdir(f,ct);try{
                if(TerminalLauncher.IsWindowsPath(h)){
                    await using var secondBrowser=SftpFileSystem.Browser(otherHost);var drives=await secondBrowser.WindowsDrives(ct);Check(drives.Contains(h[..4],StringComparer.OrdinalIgnoreCase),"live Windows drive discovery includes home drive");
                    var drive=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_TEST_WINDOWS_DRIVE")??h[..4];drive=TerminalLauncher.NormalizeRemotePath(drive);if(!TerminalLauncher.IsWindowsPath(drive)||drive.Length!=4)throw new IOException("Expected Windows drive root, e.g. /D:/");
                    for(int i=0;i<3;i++){var r=await secondBrowser.Browse(drive,ct);Check(r.Path.Equals(drive,StringComparison.OrdinalIgnoreCase),"live Windows repeated drive-root browsing");}
                    await TestWindowsShell(otherHost,f,ct);
                }else Console.WriteLine("SKIP: Windows-specific second-host tests (home is not a Windows drive path)");
                await FileOperations.Copy(remote,await FileOperations.Snapshot(remote,largeRemote,ct),second,f,"cross-host.bin",_=>{},ct,true);Check(Equal(expected,await Hash(second,second.Join(f,"cross-host.bin"),ct)),"live two-host streaming SHA-256");
                var cross=await Find(second,f,"cross-host.bin",ct);await FileOperations.Copy(second,await FileOperations.Snapshot(second,cross,ct),remote,folder,"cross-host-return.bin",_=>{},ct,true);Check(Equal(expected,await Hash(remote,remote.Join(folder,"cross-host-return.bin"),ct)),"live reverse two-host streaming SHA-256");
            }finally{using var cleanup=new CancellationTokenSource(TimeSpan.FromMinutes(2));await FileOperations.Delete(second,await Find(second,h,n,cleanup.Token),cleanup.Token);}}
            else Console.WriteLine("SKIP: distinct second SSH host (optional REMOTE_EXPLORER_TEST_HOST_2)");
        }finally{try{using var cleanup=new CancellationTokenSource(TimeSpan.FromMinutes(2));await FileOperations.Delete(remote,await Find(remote,home,unique,cleanup.Token),cleanup.Token);Console.WriteLine("PASS: remote fixture cleaned");}finally{await OpenSsh.CloseMasters();}}
    }
}
