using System.Text;
namespace RemoteExplorer;
internal static class QuickPreview {
    internal static int NextIndex(int index,int delta,int count)=>count<=0?-1:Math.Clamp(index+delta,0,count-1);
    internal const int MaxTextBytes=512*1024;
    internal static bool IsText(Entry e)=>!e.Directory&&!e.Link&&e.Size<=MaxTextBytes&&(Path.GetExtension(e.Name).ToLowerInvariant() is ".txt" or ".md" or ".log" or ".csv" or ".json" or ".xml" or ".yaml" or ".yml" or ".cs" or ".py" or ".sh" or ".go" or ".js" or ".ts" or ".html" or ".css" or ".srt" or ".vtt" or ".ini" or ".toml" or ".cfg");
    internal static async Task<string> ReadText(IFileSystem fs,Entry e,CancellationToken ct){
        if(!IsText(e))throw new IOException("Unsupported or oversized text preview.");using var buffer=new BoundedText();await fs.Read(e.Path,buffer,_=>{},ct);buffer.Position=0;
        using var reader=new StreamReader(buffer,new UTF8Encoding(false,true),true,1024,true);return await reader.ReadToEndAsync(ct);
    }
    sealed class BoundedText:MemoryStream {
        void Check(int n){if(Position+n>MaxTextBytes)throw new IOException("Text preview size limit exceeded.");}
        public override void Write(byte[] buffer,int offset,int count){Check(count);base.Write(buffer,offset,count);}
        public override void Write(ReadOnlySpan<byte> buffer){Check(buffer.Length);base.Write(buffer);}
        public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken ct){Check(count);return base.WriteAsync(buffer,offset,count,ct);}
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken ct=default){Check(buffer.Length);return base.WriteAsync(buffer,ct);}
    }
}
