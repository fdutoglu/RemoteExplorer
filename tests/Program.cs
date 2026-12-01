using RemoteExplorer;
using System.Security.Cryptography;
static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);}
// Collision suggestions must preserve file extensions and avoid reserved names.
var reservedNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"movie.srt","MOVIE COPY.SRT","movie copy 2.srt"};
Check(FileOperations.SuggestCopyName(new Entry("movie.srt","/movie.srt",false,false,0),reservedNames)=="movie copy 3.srt","copy suggestion preserves extension and skips occupied names");
var emptyNames=new HashSet<string>(StringComparer.Ordinal);
Check(FileOperations.SuggestCopyName(new Entry(".gitignore","/.gitignore",false,false,0),emptyNames)==".gitignore copy","copy suggestion preserves extensionless dotfile");
Check(FileOperations.SuggestCopyName(new Entry("folder.v2","/folder.v2",true,false,0),emptyNames)=="folder.v2 copy","copy suggestion preserves dotted directory name");
Check(FileOperations.SuggestCopyName(new Entry("README","/README",false,false,0),emptyNames)=="README copy","copy suggestion handles extensionless file");
Check(FileOperations.SuggestCopyName(new Entry("film.en.srt","/film.en.srt",false,false,0),emptyNames)=="film.en copy.srt","copy suggestion preserves final extension of multi-dot file");
var root=Path.Combine(Path.GetTempPath(),"remote-explorer-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try{
    var from=Path.Combine(root,"from");var to=Path.Combine(root,"to");Directory.CreateDirectory(from);Directory.CreateDirectory(to);var tree=Path.Combine(from,"tree");Directory.CreateDirectory(tree);Directory.CreateDirectory(Path.Combine(tree,"empty"));var payload=RandomNumberGenerator.GetBytes(1024*1024+123);await File.WriteAllBytesAsync(Path.Combine(tree,"file ' x.txt"),payload);
    await using var src=new LocalFileSystem();await using var dst=new LocalFileSystem();var ct=CancellationToken.None;var e=(await src.List(from,ct)).Single();var snapshot=await FileOperations.Snapshot(src,e,ct);Check(snapshot.Total==payload.Length,"recursive size");long progress=0;await FileOperations.Copy(src,snapshot,dst,to,"tree",n=>progress+=n,ct);Check(progress==payload.Length,"progress");Check(File.ReadAllBytes(Path.Combine(to,"tree","file ' x.txt")).SequenceEqual(payload),"byte-for-byte transfer");Check(Directory.Exists(Path.Combine(to,"tree","empty")),"empty directory copied");
    var hashProgress=new List<VerificationProgress>();await FileOperations.Copy(src,snapshot,dst,to,"verified-progress",_=>{},ct,true,verification:hashProgress.Add);
    Check(hashProgress.Count>2&&hashProgress[0].Bytes==0&&hashProgress[^1].Bytes==2L*payload.Length&&hashProgress.All(x=>x.Total==2L*payload.Length)&&hashProgress.Zip(hashProgress.Skip(1)).All(x=>x.First.Bytes<=x.Second.Bytes),"SHA-256 progress reports actual source and target bytes");
    await FileOperations.Delete(dst,(await dst.List(to,ct)).Single(x=>x.Name=="verified-progress"),ct);
    bool blocked=false;try{await FileOperations.Copy(src,snapshot,dst,to,"tree",_=>{},ct);}catch(IOException){blocked=true;}Check(blocked,"collision blocked");
    using var cts=new CancellationTokenSource();bool cancelled=false;try{await FileOperations.Copy(src,snapshot,dst,to,"cancelled",_=>cts.Cancel(),cts.Token);}catch(OperationCanceledException){cancelled=true;}Check(cancelled,"cancellation");Check(!Directory.Exists(Path.Combine(to,"cancelled"))&&!Directory.EnumerateFileSystemEntries(to).Any(x=>Path.GetFileName(x).EndsWith(".partial")),"staging cleaned on local cancellation");
    var filePath=Path.Combine(tree,"file ' x.txt");await File.AppendAllTextAsync(filePath,"changed");bool changed=false;try{await FileOperations.Copy(src,snapshot,dst,to,"changed",_=>{},ct);}catch(IOException){changed=true;}Check(changed&&!Directory.Exists(Path.Combine(to,"changed")),"changed source size blocks commit");await File.WriteAllBytesAsync(filePath,payload);
    await using(var interrupted=new InterruptedFileSystem()){
        var resumedHash=new List<VerificationProgress>();await FileOperations.Copy(src,snapshot,interrupted,to,"resume",_=>{},ct,false,verification:resumedHash.Add);
        Check(resumedHash.Count>0&&resumedHash[^1].Bytes==2L*payload.Length,"resumed copy reports mandatory verification despite disabled option");
        Check(interrupted.ResumeOffset>0,"resume continues from nonzero offset");
        Check(File.ReadAllBytes(Path.Combine(to,"resume","file ' x.txt")).SequenceEqual(payload),"resumed transfer matches source");
        await FileOperations.Delete(dst,(await dst.List(to,ct)).Single(x=>x.Name=="resume"),ct);
    }
    Check(TerminalLauncher.RemoteCommand("/a'b").Contains("'\\''"),"POSIX path escaping");
    await FileOperations.Delete(dst,(await dst.List(to,ct)).Single(),ct);Check(!Directory.EnumerateFileSystemEntries(to).Any(),"recursive deletion");
    if(!OperatingSystem.IsWindows()){var link=Path.Combine(from,"link");Directory.CreateSymbolicLink(link,tree);var l=(await src.List(from,ct)).Single(x=>x.Name=="link");bool reject=false;try{await FileOperations.Snapshot(src,l,ct);}catch(IOException){reject=true;}Check(reject,"link copy rejected");await FileOperations.Delete(src,l,ct);Check(Directory.Exists(tree),"link deletion does not follow target");}
    await AutomationTests.Run(root,ct);
}finally{Directory.Delete(root,true);}

// Simulate a connection failure after a real partial write; the next call can resume.
sealed class InterruptedFileSystem : IFileSystem {
    readonly IFileSystem inner; readonly bool owns; bool fail=true;
    public InterruptedFileSystem():this(new LocalFileSystem(),true){}
    public InterruptedFileSystem(IFileSystem inner,bool owns){this.inner=inner;this.owns=owns;}
    public long ResumeOffset {get;private set;}
    public string Label=>inner.Label;
    public string Join(string f,string n)=>inner.Join(f,n);
    public string Parent(string p)=>inner.Parent(p);
    public Task<string> Home(CancellationToken ct)=>inner.Home(ct);
    public Task<string> Canonical(string p,CancellationToken ct)=>inner.Canonical(p,ct);
    public Task<IReadOnlyList<Entry>> List(string p,CancellationToken ct)=>inner.List(p,ct);
    public Task Mkdir(string p,CancellationToken ct)=>inner.Mkdir(p,ct);
    public Task Rename(string a,string b,CancellationToken ct)=>inner.Rename(a,b,ct);
    public Task Remove(Entry e,CancellationToken ct)=>inner.Remove(e,ct);
    public Task Read(string p,Stream d,Action<long> cb,CancellationToken ct)=>inner.Read(p,d,cb,ct);
    public Task Write(string p,Stream s,Action<long> cb,CancellationToken ct)=>WriteFrom(p,0,s,cb,ct);
    public Task ReadFrom(string p,long o,Stream d,Action<long> cb,CancellationToken ct)=>inner.ReadFrom(p,o,d,cb,ct);
    public async Task WriteFrom(string p,long o,Stream s,Action<long> cb,CancellationToken ct){
        if(!fail){ResumeOffset=o;await inner.WriteFrom(p,o,s,cb,ct);return;}
        fail=false;var buffer=new byte[65536];await s.ReadExactlyAsync(buffer,ct);
        await using var initial=new MemoryStream(buffer);await inner.WriteFrom(p,o,initial,cb,ct);
        throw new IOException("Simulated transport interruption");
    }
    public ValueTask DisposeAsync()=>owns?inner.DisposeAsync():ValueTask.CompletedTask;
}
