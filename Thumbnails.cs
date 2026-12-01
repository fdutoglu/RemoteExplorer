using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using SkiaSharp;
namespace RemoteExplorer;

internal static class Thumbnails
{
    // A lane belongs to one pane. A slow movie cannot consume its image slot or the other pane's slots.
    internal sealed class Lane {
        readonly SemaphoreSlim images=new(1),videos=new(1);
        internal SemaphoreSlim Slot(bool video)=>video?videos:images;
        internal ThumbnailWorker.Persistent Worker {get;}=new();
    }
    static readonly Lane independent=new(); // tests and Quick Look, never shares a pane's slots
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,long> failures=new();
    static readonly TimeSpan retryDelay=TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan VideoDeadline=TimeSpan.FromSeconds(8);
    static readonly object cacheGate=new();
    static int maxMiB=256, maxDays=30;
    static long generation;
    internal static string CachePath {get;}=ResolveCachePath();
    static string ResolveCachePath(){
        var isolated=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_THUMB_CACHE");
        if(!string.IsNullOrWhiteSpace(isolated))return Path.GetFullPath(isolated);
        var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var xdg=Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var root=OperatingSystem.IsMacOS()?Path.Combine(home,"Library","Caches"):OperatingSystem.IsWindows()?Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData):(!string.IsNullOrWhiteSpace(xdg)&&Path.IsPathFullyQualified(xdg)?xdg:Path.Combine(home,".cache"));
        return Path.Combine(root,"RemoteExplorer","thumbs-v1");
    }
    static void EnsureCache(){Directory.CreateDirectory(CachePath);if(!OperatingSystem.IsWindows())File.SetUnixFileMode(CachePath,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);}
    static IEnumerable<FileInfo> CachedFiles()=>new DirectoryInfo(CachePath).EnumerateFiles("*.png").Where(f=>f.Name.Length==68&&f.Name.AsSpan(0,64).ToString().All(Uri.IsHexDigit)&&!f.Attributes.HasFlag(FileAttributes.ReparsePoint));
    internal static (long Bytes,int Count) Usage(){lock(cacheGate){if(!Directory.Exists(CachePath))return(0,0);var files=CachedFiles().ToArray();return(files.Sum(f=>f.Length),files.Length);}}
    internal static void Configure(int mib,int days){lock(cacheGate){maxMiB=Math.Clamp(mib,1,8192);maxDays=Math.Clamp(days,1,365);try{EnsureCache();PruneLocked();}catch(IOException){}catch(UnauthorizedAccessException){}}}
    static void PruneLocked(){var cutoff=DateTime.UtcNow.AddDays(-maxDays);long bytes=0;foreach(var f in CachedFiles().OrderByDescending(f=>f.LastWriteTimeUtc)){if(f.LastWriteTimeUtc<cutoff||f.Length>maxMiB*1048576L-bytes){try{f.Delete();}catch(IOException){}catch(UnauthorizedAccessException){}}else bytes+=f.Length;} }
    static readonly HashSet<string> images=new(StringComparer.OrdinalIgnoreCase){".jpg",".jpeg",".png",".webp",".bmp",".gif",".ico"};
    static readonly HashSet<string> videos=new(StringComparer.OrdinalIgnoreCase){".mp4",".mov",".mkv",".webm",".avi",".m4v",".mpeg",".mpg",".ts"};
    public static bool IsImage(Entry e)=>!e.Directory&&!e.Link&&images.Contains(Path.GetExtension(e.Name));
    static readonly HashSet<string> audio=new(StringComparer.OrdinalIgnoreCase){".mp3",".flac",".wav",".aac",".m4a",".ogg",".opus",".wma",".aiff"};
    public static bool IsAudio(Entry e)=>!e.Directory&&!e.Link&&audio.Contains(Path.GetExtension(e.Name));
    public static bool IsVideo(Entry e)=>!e.Directory&&!e.Link&&videos.Contains(Path.GetExtension(e.Name));
    public static async Task<Bitmap?> Get(IFileSystem fs,Entry e,int size,CancellationToken token,Lane? lane=null){
        token.ThrowIfCancellationRequested();
        bool video=IsVideo(e);
        if(!IsImage(e)&&!video)return null;
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new{fs.Label,e.Path,e.Size,e.Modified,size,VideoAlgorithm=video?3:0}))));var output=Path.Combine(CachePath,key+".png");
        Bitmap? Cached(){
            lock(cacheGate){EnsureCache();if(!File.Exists(output))return null;
                try{if(File.GetLastWriteTimeUtc(output)>=DateTime.UtcNow.AddDays(-maxDays)){var b=new Bitmap(output);try{File.SetLastWriteTimeUtc(output,DateTime.UtcNow);}catch(IOException){}catch(UnauthorizedAccessException){}return b;}File.Delete(output);}catch{try{File.Delete(output);}catch{}}return null;}
        }
        bool RecentlyFailed()=>failures.TryGetValue(key,out var until)&&until>Environment.TickCount64;
        var selectedLane=lane??independent;var slots=selectedLane.Slot(video);
        var queued=Stopwatch.StartNew();
        bool entered=false;
        try{
            var hit=Cached();if(hit!=null)return hit;
            if(RecentlyFailed())return null;
            await slots.WaitAsync(token);entered=true;
            token.ThrowIfCancellationRequested();
            hit=Cached();if(hit!=null)return hit;
            if(RecentlyFailed())return null;
            long stamp;lock(cacheGate)stamp=generation;
            var watch=Stopwatch.StartNew();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(video?VideoDeadline:TimeSpan.FromSeconds(15));var ct=timeout.Token;
            var tmp=Path.Combine(CachePath,Guid.NewGuid().ToString("N")+".tmp.png");
            try{
                if(IsImage(e)&&e.Size<=16*1024*1024){using var data=new BoundedImageStream();await fs.Read(e.Path,data,_=>{},ct);ct.ThrowIfCancellationRequested();data.Position=0;using var b=Bitmap.DecodeToWidth(data,size);b.Save(tmp);}
                else if(video){
                    if(fs is SftpFileSystem remote)await remote.Preview(e.Path,(input,t)=>selectedLane.Worker.Decode(input,true,size,tmp,t),ct);
                    else await selectedLane.Worker.Decode(e.Path,false,size,tmp,ct);
                }else if(fs is LocalFileSystem){
                    using var data=File.OpenRead(e.Path);DecodeLargeImage(data,size,tmp,ct);
                }else{
                    if(e.Size>MaxRemoteImageBytes)return null;
                    using var data=new BoundedImageStream(MaxRemoteImageBytes);await fs.Read(e.Path,data,_=>{},ct);
                    ct.ThrowIfCancellationRequested();data.Position=0;DecodeLargeImage(data,size,tmp,ct);
                }
                ct.ThrowIfCancellationRequested();failures.TryRemove(key,out _);lock(cacheGate){ct.ThrowIfCancellationRequested();var bitmap=new Bitmap(tmp);if(stamp==generation){try{File.Move(tmp,output,true);PruneLocked();}catch(IOException){}catch(UnauthorizedAccessException){}}return bitmap;}
            }finally{try{File.Delete(tmp);}catch{}if(video&&ThumbnailWorker.Profile)Console.Error.WriteLine($"THUMB total_ms={watch.ElapsedMilliseconds} queue_ms={queued.ElapsedMilliseconds-watch.ElapsedMilliseconds} bytes_on_disk={e.Size} backend=vlc");}
        }catch(Exception ex) when(!token.IsCancellationRequested){
            if(video){
                if(failures.Count>=4096){var now=Environment.TickCount64;foreach(var f in failures)if(f.Value<=now)failures.TryRemove(f.Key,out _);if(failures.Count>=4096)failures.Clear();}
                failures[key]=Environment.TickCount64+(long)retryDelay.TotalMilliseconds;
                if(ThumbnailWorker.Profile)Console.Error.WriteLine("THUMB failure="+ex.GetType().Name);
            }
            return null;
        }finally{if(entered)slots.Release();}
    }
    internal const long MaxRemoteImageBytes=64L*1024*1024;
    internal const long MaxImageDecodePixels=64L*1024*1024;
    // Skia is already used by Avalonia and the VLC frame pipeline. Use native sampled
    // decoding where supported, then resize to fit the square thumbnail without stretching.
    // Some codecs (e.g. BMP/PNG) need a full decoded frame: bound that allocation first.
    static void DecodeLargeImage(Stream data,int size,string output,CancellationToken ct){
        ct.ThrowIfCancellationRequested();size=Math.Clamp(size,1,1024);
        using var codec=SKCodec.Create(new SKManagedStream(data,false))??throw new IOException("Unsupported image format");
        var source=codec.Info;
        if(source.Width<=0||source.Height<=0)throw new IOException("Invalid image dimensions");
        var scale=Math.Min(1d,(double)size/Math.Max(source.Width,source.Height));
        var sampled=codec.GetScaledDimensions((float)scale);
        if(sampled.Width<=0||sampled.Height<=0||(long)sampled.Width*sampled.Height>MaxImageDecodePixels)
            throw new IOException("Image decode pixel limit exceeded");
        var alpha=source.AlphaType==SKAlphaType.Opaque?SKAlphaType.Opaque:SKAlphaType.Premul;
        using var decoded=new SKBitmap(new SKImageInfo(sampled.Width,sampled.Height,SKColorType.Bgra8888,alpha));
        if(decoded.GetPixels()==IntPtr.Zero||codec.GetPixels(decoded.Info,decoded.GetPixels())!=SKCodecResult.Success)
            throw new IOException("Image decode failed");
        ct.ThrowIfCancellationRequested();
        int width=Math.Max(1,(int)Math.Round(source.Width*scale)),height=Math.Max(1,(int)Math.Round(source.Height*scale));
        using var resized=new SKBitmap(new SKImageInfo(width,height,SKColorType.Bgra8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(resized)){canvas.Clear(SKColors.Transparent);canvas.DrawBitmap(decoded,new SKRect(0,0,width,height));}
        ct.ThrowIfCancellationRequested();using var png=resized.Encode(SKEncodedImageFormat.Png,100)??throw new IOException("Cannot encode image thumbnail");
        using var file=File.Create(output);png.SaveTo(file);
    }
    sealed class BoundedImageStream(long limit=16*1024*1024):MemoryStream {
        void Check(int count){if(count>limit-Position)throw new IOException("Image preview byte limit exceeded.");}
        public override void Write(byte[] buffer,int offset,int count){Check(count);base.Write(buffer,offset,count);}
        public override void Write(ReadOnlySpan<byte> buffer){Check(buffer.Length);base.Write(buffer);}
        public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken ct){Check(count);return base.WriteAsync(buffer,offset,count,ct);}
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken ct=default){Check(buffer.Length);return base.WriteAsync(buffer,ct);}
        public override void SetLength(long value){if(value>limit)throw new IOException("Image preview byte limit exceeded.");base.SetLength(value);}
    }
    public static void Clear(){failures.Clear();lock(cacheGate){generation++;if(Directory.Exists(CachePath))foreach(var f in CachedFiles())f.Delete();}}
}
