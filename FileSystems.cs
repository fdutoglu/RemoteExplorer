using System.Security.Cryptography;

namespace RemoteExplorer;

public sealed record Entry(string Name, string Path, bool Directory, bool Link, long Size, long Modified=0, int? Mode=null)
{
    public override string ToString() => $"{(Link ? "↗" : Directory ? "▸" : "·")}  {Name}" + (Directory || Link ? "" : $"    {FormatSize(Size)}");
    public static string FormatSize(long size) => size < 1024 ? $"{size} B" : size < 1048576 ? $"{size / 1024d:F1} KiB" : size < 1073741824 ? $"{size / 1048576d:F1} MiB" : $"{size / 1073741824d:F2} GiB";
}
public interface IFileSystem : IAsyncDisposable
{
    string Label { get; }
    string Join(string folder, string name);
    string Parent(string path);
    Task<string> Home(CancellationToken ct);
    Task<string> Canonical(string path,CancellationToken ct);
    Task<IReadOnlyList<Entry>> List(string path, CancellationToken ct);
    Task Mkdir(string path, CancellationToken ct);
    Task Rename(string from, string to, CancellationToken ct);
    Task Remove(Entry entry, CancellationToken ct);
    Task Read(string path, Stream dest, Action<long> progress, CancellationToken ct);
    Task Write(string path, Stream source, Action<long> progress, CancellationToken ct);
    Task ReadFrom(string path,long offset,Stream dest,Action<long> progress,CancellationToken ct);
    Task WriteFrom(string path,long offset,Stream source,Action<long> progress,CancellationToken ct);
}
public interface IMetadataFileSystem
{
    Task SetMetadata(string path,Entry source,CancellationToken ct);
}
public sealed class LocalFileSystem : IFileSystem, IMetadataFileSystem
{
    public string Label => "This computer";
    public string Join(string folder, string name) { FileOperations.ValidateName(name); if(name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || Path.IsPathRooted(name)) throw new IOException("Invalid local file name."); return Path.Combine(folder, name); }
    public string Parent(string path) => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) ?? path;
    public Task<string> Home(CancellationToken ct) => Task.FromResult(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    public Task<string> Canonical(string path,CancellationToken ct) { ct.ThrowIfCancellationRequested(); var full=Path.GetFullPath(path); var root=Path.GetPathRoot(full)!;var current=root; foreach(var part in full[root.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){var next=new DirectoryInfo(Path.Combine(current,part)); current=next.ResolveLinkTarget(true)?.FullName??next.FullName;}return Task.FromResult(Path.TrimEndingDirectorySeparator(current)); }
    public Task<IReadOnlyList<Entry>> List(string path, CancellationToken ct) => Task.Run<IReadOnlyList<Entry>>(() => new DirectoryInfo(path).EnumerateFileSystemInfos().Select(x => { ct.ThrowIfCancellationRequested(); return new Entry(x.Name,x.FullName,x.Attributes.HasFlag(FileAttributes.Directory),x.Attributes.HasFlag(FileAttributes.ReparsePoint), x is FileInfo f && !x.Attributes.HasFlag(FileAttributes.ReparsePoint) ? f.Length : 0,new DateTimeOffset(x.LastWriteTimeUtc).ToUnixTimeMilliseconds(),OperatingSystem.IsWindows()||x.Attributes.HasFlag(FileAttributes.ReparsePoint)?null:(int)File.GetUnixFileMode(x.FullName)&511); }).ToArray(),ct);
    public Task Mkdir(string path, CancellationToken ct) { ct.ThrowIfCancellationRequested(); if (Directory.Exists(path)||File.Exists(path)) throw new IOException("Destination already exists."); Directory.CreateDirectory(path); return Task.CompletedTask; }
    public Task Rename(string from, string to, CancellationToken ct) { ct.ThrowIfCancellationRequested(); if (Directory.Exists(from)) Directory.Move(from,to); else File.Move(from,to,false); return Task.CompletedTask; }
    public Task Remove(Entry e, CancellationToken ct) { ct.ThrowIfCancellationRequested(); if (e.Directory) Directory.Delete(e.Path,false); else File.Delete(e.Path); return Task.CompletedTask; }
    public Task Read(string path,Stream dest,Action<long> progress,CancellationToken ct)=>ReadFrom(path,0,dest,progress,ct);
    public Task Write(string path,Stream source,Action<long> progress,CancellationToken ct)=>WriteFrom(path,0,source,progress,ct);
    public async Task ReadFrom(string path,long offset,Stream dest,Action<long> progress,CancellationToken ct){
        if(offset<0||File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Invalid source or symbolic link: "+path);
        await using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
        if(offset>f.Length)throw new IOException("Source shrank during transfer.");f.Position=offset;await Copy(f,dest,progress,ct);
    }
    public async Task WriteFrom(string path,long offset,Stream source,Action<long> progress,CancellationToken ct){
        if(offset<0)throw new ArgumentOutOfRangeException(nameof(offset));
        if(offset>0&&File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Symbolic link destination refused.");
        await using var f=new FileStream(path,offset==0?FileMode.CreateNew:FileMode.Open,FileAccess.Write,FileShare.None,131072,true);
        if(f.Length!=offset)throw new IOException("Partial file changed before resume.");f.Position=offset;
        // The caller owns staging cleanup, including interrupted writes.
        await Copy(source,f,progress,ct);await f.FlushAsync(ct);
    }
    internal static async Task Copy(Stream source,Stream dest,Action<long> progress,CancellationToken ct) { var b = new byte[131072]; int n; while((n=await source.ReadAsync(b,ct))>0) { await dest.WriteAsync(b.AsMemory(0,n),ct); progress(n); } }
    public Task SetMetadata(string path,Entry source,CancellationToken ct){
        ct.ThrowIfCancellationRequested();var attributes=File.GetAttributes(path);
        if(attributes.HasFlag(FileAttributes.ReparsePoint)||attributes.HasFlag(FileAttributes.Directory)!=source.Directory)throw new IOException("Metadata target changed type.");
        var time=DateTimeOffset.FromUnixTimeMilliseconds(source.Modified).UtcDateTime;
        if(source.Directory)Directory.SetLastWriteTimeUtc(path,time);else File.SetLastWriteTimeUtc(path,time);if(!OperatingSystem.IsWindows()&&source.Mode is int mode)File.SetUnixFileMode(path,(UnixFileMode)(mode&511));
        return Task.CompletedTask;
    }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
public sealed record CopyNode(Entry Entry, IReadOnlyList<CopyNode> Children, long Total);
public sealed record VerificationProgress(string FileName,long Bytes,long Total);
public static class FileOperations
{
    public static void ValidateName(string name) { if (string.IsNullOrWhiteSpace(name)||name is "." or ".."||name.Contains('/')||name.Contains('\0')) throw new ArgumentException("Enter a single valid file name."); }
    public static string SuggestCopyName(Entry entry,ISet<string> existing){
        // Names are remote or local basenames, not paths on the client OS.
        // A leading dot alone is not an extension; folders never have extensions.
        var name=entry.Name;var dot=entry.Directory?-1:name.LastIndexOf('.');
        var split=dot>0&&dot<name.Length-1?dot:name.Length;
        var stem=name[..split];var extension=name[split..];
        var candidate=stem+" copy"+extension;
        for(int i=2;existing.Contains(candidate);i++)
            candidate=stem+" copy "+i.ToString(System.Globalization.CultureInfo.InvariantCulture)+extension;
        return candidate;
    }
    public static async Task Delete(IFileSystem fs,Entry entry,CancellationToken ct) {
        ct.ThrowIfCancellationRequested();var live=(await fs.List(fs.Parent(entry.Path),ct)).FirstOrDefault(x=>x.Path==entry.Path);
        if(live==null)throw new IOException("Item no longer exists: "+entry.Path);
        if(live.Link!=entry.Link||live.Directory!=entry.Directory)throw new IOException("Item type changed; refusing deletion: "+entry.Path);
        if(live.Directory&&!live.Link)foreach(var child in await fs.List(live.Path,ct))await Delete(fs,child,ct);await fs.Remove(live,ct);
    }
    public static async Task<CopyNode> Snapshot(IFileSystem fs,Entry e,CancellationToken ct,int depth=0) { ct.ThrowIfCancellationRequested();if(depth>128)throw new IOException("Folder nesting limit exceeded.");if(e.Link)throw new IOException($"Symbolic link not copied: {e.Path}");ValidateName(e.Name);var children=new List<CopyNode>();long size=e.Directory?0:e.Size;if(e.Directory)foreach(var child in await fs.List(e.Path,ct)){var n=await Snapshot(fs,child,ct,depth+1);children.Add(n);size=checked(size+n.Total);}return new(e,children,size); }
    public static async Task<bool> Copy(IFileSystem src,CopyNode node,IFileSystem dst,string folder,string name,Action<long> progress,CancellationToken ct,bool verify=false,bool preserveMetadata=false,Guid? stageId=null,bool recover=false,Action<VerificationProgress>? verification=null)
    {
        ct.ThrowIfCancellationRequested();if(preserveMetadata&&dst is not IMetadataFileSystem)throw new NotSupportedException("Destination does not support metadata preservation.");ValidateName(name);var target=dst.Join(folder,name);var stagingName=StageName(stageId??Guid.NewGuid());var stage=dst.Join(folder,stagingName);bool created=false;
        var listing=await dst.List(folder,ct);if(listing.Any(e=>e.Name==name))throw new IOException($"Destination exists: {target}");
        var previous=listing.FirstOrDefault(e=>e.Name==stagingName);long initialOffset=0;
        if(recover){
            if(stageId==null||node.Entry.Directory||node.Entry.Link)throw new IOException("Only journaled regular files can be resumed.");
            var current=(await src.List(src.Parent(node.Entry.Path),ct)).FirstOrDefault(e=>e.Path==node.Entry.Path);
            if(current==null||current.Link||current.Directory||current.Size!=node.Entry.Size||current.Modified!=node.Entry.Modified)throw new IOException("Source changed since the transfer was recorded.");
            if(previous!=null){if(previous.Directory||previous.Link||previous.Size<0||previous.Size>node.Entry.Size)throw new IOException("Invalid recovery stage; refusing to modify it.");initialOffset=previous.Size;if(initialOffset==0)await dst.Remove(previous,ct);}
            verify=true;
        }else if(previous!=null)throw new IOException("Staging path already exists; refusing to overwrite it.");
        // Snapshot is complete before creating any destination, even through a second alias.
        try { bool verified=true;if(node.Entry.Directory){created=true;await dst.Mkdir(stage,ct);foreach(var child in node.Children)verified &= await CopyTree(src,child,dst,stage,child.Entry.Name,progress,ct,verify,preserveMetadata,verification);}else{created=true;verified=await CopyFile(src,node.Entry,dst,stage,progress,ct,verify,initialOffset,verification);} if(preserveMetadata)await ((IMetadataFileSystem)dst).SetMetadata(stage,node.Entry,ct);ct.ThrowIfCancellationRequested();if((await dst.List(folder,ct)).Any(e=>e.Name==name))throw new IOException($"Destination exists: {target}");await dst.Rename(stage,target,ct);created=false;return verified&&HasFile(node); }
        catch(Exception ex){if(created){try{using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(20));var found=(await dst.List(folder,cleanup.Token)).FirstOrDefault(e=>e.Name==stagingName);if(found!=null)await Delete(dst,found,cleanup.Token);}catch{throw new IOException($"Transfer interrupted; check temporary item {stage}. {ex.Message}",ex);}}throw;}
    }
    // Restart recovery of a journal-owned directory. Preflight never mutates an
    // unexpected tree. Existing complete files are verified; partial files resume
    // from their actual length and are fully hashed before final publication.
    public static async Task RecoverDirectory(IFileSystem src,CopyNode node,IFileSystem dst,string folder,string name,Guid id,Action<long> progress,CancellationToken ct,bool preserveMetadata,Action<VerificationProgress>? verification=null)
    {
        ValidateName(name);if(!node.Entry.Directory||node.Entry.Link||id==Guid.Empty)throw new IOException("Invalid directory recovery.");
        if(preserveMetadata&&dst is not IMetadataFileSystem)throw new IOException("Metadata not supported.");
        var final=dst.Join(folder,name);var stageName=StageName(id);var stage=dst.Join(folder,stageName);
        var top=await dst.List(folder,ct);if(top.Any(x=>x.Name==name))throw new IOException("Destination exists: "+final);
        var existing=top.FirstOrDefault(x=>x.Name==stageName);
        if(existing==null){await Copy(src,node,dst,folder,name,progress,ct,true,preserveMetadata,id,verification:verification);return;}
        async Task ValidateStage(CopyNode n,Entry e){
            ct.ThrowIfCancellationRequested();if(e.Link||e.Directory!=n.Entry.Directory||e.Size<0||(!e.Directory&&e.Size>n.Entry.Size))throw new IOException("Unexpected recovery entry: "+e.Path);
            if(!e.Directory){if(e.Size==n.Entry.Size&&!await HashesMatch(src,n.Entry,dst,e.Path,ct,verification))throw new IOException("Completed recovery file failed SHA-256: "+e.Path);return;}
            var expected=n.Children.ToDictionary(x=>x.Entry.Name,StringComparer.Ordinal);
            foreach(var child in await dst.List(e.Path,ct)){if(!expected.TryGetValue(child.Name,out var c)||child.Path!=dst.Join(e.Path,child.Name))throw new IOException("Unexpected recovery entry: "+child.Path);await ValidateStage(c,child);}
        }
        await ValidateStage(node,existing);
        async Task Fill(CopyNode n,string path,Entry? e){
            ct.ThrowIfCancellationRequested();if(e!=null&&(e.Link||e.Directory!=n.Entry.Directory))throw new IOException("Recovery entry changed type: "+path);
            if(n.Entry.Directory){
                if(e==null)await dst.Mkdir(path,ct);
                var children=(await dst.List(path,ct)).ToDictionary(x=>x.Name,StringComparer.Ordinal);
                if(children.Keys.Except(n.Children.Select(c=>c.Entry.Name),StringComparer.Ordinal).Any())throw new IOException("Unexpected recovery directory contents: "+path);
                foreach(var child in n.Children){children.TryGetValue(child.Entry.Name,out var found);await Fill(child,dst.Join(path,child.Entry.Name),found);}
            }else if(e!=null&&e.Size==n.Entry.Size){
                // Already verified during preflight; final tree check below verifies again.
                progress(n.Entry.Size);
            }else{
                long offset=e?.Size??0;if(offset<0||offset>n.Entry.Size)throw new IOException("Invalid recovery length: "+path);
                if(e!=null&&offset==0)await dst.Remove(e,ct);
                await CopyFile(src,n.Entry,dst,path,progress,ct,true,offset,verification);
            }
        }
        // Unlike an ordinary failed copy, keep the journal-owned stage on failure
        // or cancel. No recursive deletion of an unknown stage is performed here.
        await Fill(node,stage,existing);
        async Task VerifyFinal(CopyNode n,Entry e){
            if(e.Link||e.Directory!=n.Entry.Directory)throw new IOException("Recovery entry changed: "+e.Path);
            if(!e.Directory){if(e.Size!=n.Entry.Size||!await HashesMatch(src,n.Entry,dst,e.Path,ct,verification))throw new IOException("Recovery SHA-256 failed: "+e.Path);return;}
            var actual=(await dst.List(e.Path,ct)).ToDictionary(x=>x.Name,StringComparer.Ordinal);
            if(actual.Count!=n.Children.Count)throw new IOException("Recovery tree differs: "+e.Path);
            foreach(var child in n.Children){if(!actual.TryGetValue(child.Entry.Name,out var a))throw new IOException("Recovery item missing: "+child.Entry.Name);await VerifyFinal(child,a);}
        }
        var last=await dst.List(folder,ct);if(last.Any(x=>x.Name==name))throw new IOException("Destination exists: "+final);
        var staged=last.FirstOrDefault(x=>x.Name==stageName)??throw new IOException("Recovery stage missing.");await VerifyFinal(node,staged);
        var current=(await src.List(src.Parent(node.Entry.Path),ct)).FirstOrDefault(x=>x.Path==node.Entry.Path)??throw new IOException("Source disappeared.");
        if(!SameTree(node,await Snapshot(src,current,ct)))throw new IOException("Source tree changed during recovery.");
        if(preserveMetadata){async Task ApplyMetadata(CopyNode n,string path){foreach(var child in n.Children)await ApplyMetadata(child,dst.Join(path,child.Entry.Name));await ((IMetadataFileSystem)dst).SetMetadata(path,n.Entry,ct);}await ApplyMetadata(node,stage);}
        ct.ThrowIfCancellationRequested();await dst.Rename(stage,final,ct);
    }
    internal static bool SameTree(CopyNode a,CopyNode b)=>a.Entry==b.Entry&&a.Total==b.Total&&a.Children.Count==b.Children.Count&&a.Children.OrderBy(x=>x.Entry.Path,StringComparer.Ordinal).Zip(b.Children.OrderBy(x=>x.Entry.Path,StringComparer.Ordinal)).All(pair=>SameTree(pair.First,pair.Second));
    static bool HasFile(CopyNode node)=>!node.Entry.Directory||node.Children.Any(HasFile);
    static async Task<bool> CopyTree(IFileSystem src,CopyNode node,IFileSystem dst,string folder,string name,Action<long> progress,CancellationToken ct,bool verify,bool preserveMetadata,Action<VerificationProgress>? verification){var path=dst.Join(folder,name);bool verified=true;if(node.Entry.Directory){await dst.Mkdir(path,ct);foreach(var child in node.Children)verified &= await CopyTree(src,child,dst,path,child.Entry.Name,progress,ct,verify,preserveMetadata,verification);}else verified=await CopyFile(src,node.Entry,dst,path,progress,ct,verify,verification:verification);if(preserveMetadata)await ((IMetadataFileSystem)dst).SetMetadata(path,node.Entry,ct);return verified; }
    static async Task<bool> HashesMatch(IFileSystem src,Entry source,IFileSystem dst,string target,CancellationToken ct,Action<VerificationProgress>? verification){
        long done=0;long total=source.Size<=long.MaxValue/2?source.Size*2:long.MaxValue;
        void Report(long n){done=checked(done+n);verification?.Invoke(new(source.Name,done,total));}
        Report(0);
        var sourceHash=await HashFile(src,source.Path,ct,Report);
        var targetHash=await HashFile(dst,target,ct,Report);
        return CryptographicOperations.FixedTimeEquals(sourceHash,targetHash);
    }
    static async Task<byte[]> HashFile(IFileSystem fs,string path,CancellationToken ct,Action<long> progress){
        using var sha=SHA256.Create();
        await using var sink=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write,leaveOpen:true);
        await fs.Read(path,sink,progress,ct);await sink.FlushFinalBlockAsync(ct);
        return sha.Hash??throw new IOException("Hash unavailable.");
    }
    internal static string StageName(Guid id)=>".remote-explorer-"+id.ToString("N")+".partial";
    static async Task<bool> CopyFile(IFileSystem src,Entry entry,IFileSystem dst,string target,Action<long> progress,CancellationToken ct,bool verify,long initialOffset=0,Action<VerificationProgress>? verification=null)
    {
        long reported=0; bool resumed=initialOffset>0; long offset=initialOffset;
        void Report(long count){long bounded=Math.Min(entry.Size,count);if(bounded>reported){progress(bounded-reported);reported=bounded;}}
        Report(initialOffset);
        for(int attempt=0;;attempt++){
            ct.ThrowIfCancellationRequested();
            try{
                if(offset<entry.Size||offset==0){
                    long copied=offset;void Count(long n){copied=checked(copied+n);Report(copied);}
                    await using var bridge=new TransferBridge();using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    async Task Pump(){try{await src.ReadFrom(entry.Path,offset,bridge,_=>{},linked.Token);bridge.Finish();}catch(Exception ex){bridge.Finish(ex);linked.Cancel();throw;}}
                    async Task Drain(){try{await dst.WriteFrom(target,offset,bridge,Count,linked.Token);}catch{linked.Cancel();throw;}}
                    await Task.WhenAll(Pump(),Drain());
                    if(copied!=entry.Size)throw new IOException($"Source size changed: {entry.Path} (expected {entry.Size}, transferred {copied}).");
                }
                // Resume always requires a full source/destination comparison, even if the user disabled verification.
                if((verify||resumed)&&!await HashesMatch(src,entry,dst,target,ct,verification))throw new IOException("SHA-256 verification failed: "+entry.Path);
                Report(entry.Size);return verify||resumed;
            }catch(Exception ex) when(!ct.IsCancellationRequested&&attempt==0&&(ex is IOException or OperationCanceledException)){
                // One conservative reconnect/resume attempt. No external file is overwritten; only our unique stage.
                await Task.Delay(750,ct);
                var current=(await src.List(src.Parent(entry.Path),ct)).FirstOrDefault(e=>e.Path==entry.Path);
                if(current==null||current.Link||current.Directory||current.Size!=entry.Size)throw new IOException("Source changed before resume.",ex);
                var partial=(await dst.List(dst.Parent(target),ct)).FirstOrDefault(e=>e.Path==target);
                if(partial!=null&&(partial.Directory||partial.Link||partial.Size<0||partial.Size>entry.Size))throw new IOException("Invalid partial file; refusing resume.",ex);
                offset=partial?.Size??0;
                if(partial!=null&&offset==0)await dst.Remove(partial,ct); // exclusive create on retry
                resumed=true;
            }
        }
    }
}
// A bounded producer/consumer stream. Each chunk is owned by the channel, not the caller.
sealed class TransferBridge : Stream
{
    readonly System.Threading.Channels.Channel<byte[]> channel=System.Threading.Channels.Channel.CreateBounded<byte[]>(8);byte[]? current;int offset;
    public void Finish(Exception? ex=null)=>channel.Writer.TryComplete(ex);
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken cancellationToken=default)=>await channel.Writer.WriteAsync(buffer.ToArray(),cancellationToken);
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default){if(buffer.Length==0)return 0;while(current==null||offset==current.Length){if(!await channel.Reader.WaitToReadAsync(cancellationToken))return 0;if(!channel.Reader.TryRead(out current))continue;offset=0;}int count=Math.Min(buffer.Length,current.Length-offset);current.AsMemory(offset,count).CopyTo(buffer);offset+=count;return count;}
    public override bool CanRead=>true;public override bool CanWrite=>true;public override bool CanSeek=>false;public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}public override void Flush(){} public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override void Write(byte[] b,int o,int n)=>throw new NotSupportedException();
}
