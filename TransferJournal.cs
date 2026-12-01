using System.Text.Json;
namespace RemoteExplorer;

// A job record contains paths and metadata, never credentials. One process owns a
// record at a time. Atomic replacement avoids partially written JSON on process exit.
public sealed record RecoveryJob(Guid Id,string SourceHost,Entry Source,string DestinationHost,string Folder,string Name,bool PreserveMetadata, CopyNode? Tree=null)
{
    public long Total=>Tree?.Total??Source.Size;
    public override string ToString()=> $"{SourceHost}: {Source.Path} → {DestinationHost}: {Folder}/{Name}";
    public void Validate(){if(Id==Guid.Empty||Source.Link||Source.Size<0||(Source.Directory&&(Tree==null||Tree.Entry!=Source))||(!Source.Directory&&Tree!=null))throw new IOException("Invalid recovery record.");FileOperations.ValidateName(Name);if(SourceHost!=HostSettings.Local)OpenSsh.ValidateHost(SourceHost);if(DestinationHost!=HostSettings.Local)OpenSsh.ValidateHost(DestinationHost);if(SourceHost==HostSettings.Local?!Path.IsPathFullyQualified(Source.Path):!Source.Path.StartsWith('/'))throw new IOException("Invalid recovery source path.");if(DestinationHost==HostSettings.Local?!Path.IsPathFullyQualified(Folder):!Folder.StartsWith('/'))throw new IOException("Invalid recovery destination path.");}
}
// Durable enqueue intent. The same ID is promoted to the existing snapshot journal
// before any destination bytes are written. Until planning, a directory has no tree snapshot.
public sealed record QueuedTransferIntent(Guid Id,string SourceHost,Entry Source,string DestinationHost,string Folder,bool Verify,bool PreserveMetadata,int Parallel){
    public override string ToString()=>$"Waiting to prepare · {SourceHost}: {Source.Path} → {DestinationHost}: {Folder}/{Source.Name}";
    public void Validate(){if(Id==Guid.Empty||Source.Size<0||Parallel<1||Parallel>4)throw new IOException("Invalid queued transfer.");FileOperations.ValidateName(Source.Name);if(SourceHost!=HostSettings.Local)OpenSsh.ValidateHost(SourceHost);if(DestinationHost!=HostSettings.Local)OpenSsh.ValidateHost(DestinationHost);if(SourceHost==HostSettings.Local?!Path.IsPathFullyQualified(Source.Path):!Source.Path.StartsWith('/'))throw new IOException("Invalid source path.");if(DestinationHost==HostSettings.Local?!Path.IsPathFullyQualified(Folder):!Folder.StartsWith('/'))throw new IOException("Invalid destination path.");}
}
public sealed class TransferJournal
{
    readonly string root;
    static readonly JsonSerializerOptions JsonOptions=new(){MaxDepth=512};
    public TransferJournal(string? root=null){this.root=root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RemoteExplorer","recovery-v1");}
    string Record(Guid id)=>Path.Combine(root,id.ToString("N")+".json");
    string Intent(Guid id)=>Path.Combine(root,id.ToString("N")+".queued");
    public void SaveIntent(QueuedTransferIntent intent){intent.Validate();Directory.CreateDirectory(root);var file=Intent(intent.Id);var tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";try{using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){JsonSerializer.Serialize(f,intent,JsonOptions);f.Flush(true);}File.Move(tmp,file,false);}finally{if(File.Exists(tmp))File.Delete(tmp);}}
    public QueuedTransferIntent ReadIntent(Guid id){if(File.Exists(Record(id)))throw new IOException("Transfer already has a prepared recovery record.");var intent=JsonSerializer.Deserialize<QueuedTransferIntent>(File.ReadAllText(Intent(id)),JsonOptions)??throw new IOException("Invalid queued record.");if(intent.Id!=id)throw new IOException("Queued record ID mismatch.");intent.Validate();return intent;}
    public QueuedTransferIntent[] PendingIntents(){if(!Directory.Exists(root))return [];var list=new List<QueuedTransferIntent>();foreach(var file in Directory.EnumerateFiles(root,"*.queued")){if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out var id))continue;try{list.Add(ReadIntent(id));}catch(IOException){}catch(JsonException){}catch(ArgumentException){}}return list.ToArray();}
    public void RemoveIntent(Guid id)=>File.Delete(Intent(id));
    public FileStream Lock(Guid id){Directory.CreateDirectory(root);return new FileStream(Path.Combine(root,id.ToString("N")+".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
    public void Save(RecoveryJob job){job.Validate();Directory.CreateDirectory(root);var file=Record(job.Id);var tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";try{using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){JsonSerializer.Serialize(f,job,JsonOptions);f.Flush(true);}File.Move(tmp,file,false);}finally{if(File.Exists(tmp))File.Delete(tmp);}}
    public RecoveryJob Read(Guid id){var job=JsonSerializer.Deserialize<RecoveryJob>(File.ReadAllText(Record(id)),JsonOptions)??throw new IOException("Invalid recovery record.");if(job.Id!=id)throw new IOException("Recovery record ID mismatch.");job.Validate();return job;}
    public RecoveryJob[] Pending(){if(!Directory.Exists(root))return [];var list=new List<RecoveryJob>();foreach(var file in Directory.EnumerateFiles(root,"*.json")){if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out var id))continue;try{list.Add(Read(id));}catch(IOException){}catch(JsonException){}catch(ArgumentException){}}return list.ToArray();}
    public void Complete(Guid id){RemoveIntent(id);File.Delete(Record(id));}
    public static async Task Resume(RecoveryJob job,IFileSystem src,IFileSystem dst,Action<long> progress,CancellationToken ct,Action<VerificationProgress>? verification=null){job.Validate();if(src.Label!=job.SourceHost||dst.Label!=job.DestinationHost)throw new IOException("Recovery host mismatch.");if(await dst.Canonical(job.Folder,ct)!=job.Folder)throw new IOException("Recovery destination directory changed.");if(!job.Source.Directory){await FileOperations.Copy(src,new CopyNode(job.Source,[],job.Source.Size),dst,job.Folder,job.Name,progress,ct,true,job.PreserveMetadata,job.Id,true,verification);return;}
        var current=(await src.List(src.Parent(job.Source.Path),ct)).FirstOrDefault(e=>e.Path==job.Source.Path);
        if(current==null||current.Link||!current.Directory)throw new IOException("Recorded directory is missing or changed type.");
        var live=await FileOperations.Snapshot(src,current,ct);
        if(!FileOperations.SameTree(job.Tree!,live))throw new IOException("Source directory changed since the transfer was recorded.");
        await FileOperations.RecoverDirectory(src,live,dst,job.Folder,job.Name,job.Id,progress,ct,job.PreserveMetadata,verification);
    }
}
