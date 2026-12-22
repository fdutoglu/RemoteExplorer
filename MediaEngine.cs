using LibVLCSharp.Shared;
using System.Runtime.InteropServices;
using System.Diagnostics;
using SkiaSharp;
namespace RemoteExplorer;
internal static class MediaEngine {
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint="setenv", SetLastError=true)]
    static extern int MacSetEnv([MarshalAs(UnmanagedType.LPUTF8Str)] string name,[MarshalAs(UnmanagedType.LPUTF8Str)] string value,int overwrite);
    [DllImport("libc", EntryPoint="setenv", SetLastError=true)]
    static extern int UnixSetEnv([MarshalAs(UnmanagedType.LPUTF8Str)] string name,[MarshalAs(UnmanagedType.LPUTF8Str)] string value,int overwrite);
    // Linux runtime packages ship only versioned sonames (libvlc.so.5); the unversioned
    // names LibVLCSharp imports exist only in -dev packages. Used as a fallback only.
    static IntPtr ResolveVersioned(System.Reflection.Assembly _,string name){
        var file=name switch{"libvlc"=>"libvlc.so.5","libvlccore"=>"libvlccore.so.9","libX11"=>"libX11.so.6",_=>null};
        return file!=null&&NativeLibrary.TryLoad(file,out var handle)?handle:IntPtr.Zero;
    }
    static readonly Lazy<bool> initialized=new(()=>{
        if(OperatingSystem.IsLinux())System.Runtime.Loader.AssemblyLoadContext.Default.ResolvingUnmanagedDll+=ResolveVersioned;
        var root=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_VLC_ROOT");
        if(string.IsNullOrWhiteSpace(root))root=Path.Combine(AppContext.BaseDirectory,"vlc");
        if(Directory.Exists(Path.Combine(root,"lib"))){
            var plugins=Path.Combine(root,"plugins");
            Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH",plugins);
            if(OperatingSystem.IsMacOS()&&MacSetEnv("VLC_PLUGIN_PATH",plugins,1)!=0)throw new IOException("Cannot configure native VLC plugin path");
            if(OperatingSystem.IsLinux()&&UnixSetEnv("VLC_PLUGIN_PATH",plugins,1)!=0)throw new IOException("Cannot configure native VLC plugin path");
            Core.Initialize(Path.Combine(root,"lib"));
        }else Core.Initialize();
        return true;
    });
    static LibVLC Create(bool thumbnail){
        _=initialized.Value;
        return new LibVLC("--no-video-title-show","--no-metadata-network-access","--no-lua","--no-sub-autodetect-file",thumbnail?"--network-caching=150":"--network-caching=1000");
    }
    static readonly Lazy<LibVLC> engine=new(()=>Create(false));
    static readonly Lazy<LibVLC> thumbnailEngine=new(()=>Create(true));
    internal static LibVLC Instance=>engine.Value;
    internal static Media Open(string input,bool remote)=>new Media(Instance,input,remote?FromType.FromLocation:FromType.FromPath);
    // One offscreen decoder. Copy the completed frame before returning to VLC.
    // No native callback calls Stop/Dispose (which would deadlock).
    internal static async Task Thumbnail(string input,bool remote,int size,string output,CancellationToken ct){
        size=Math.Clamp(size,16,1024);
        var watch=Stopwatch.StartNew();
        void Stage(string name){if(ThumbnailWorker.Profile)Console.Error.WriteLine($"THUMB stage={name} ms={watch.ElapsedMilliseconds}");}
        var vlc=thumbnailEngine.Value;Stage("init");
        using var media=new Media(vlc,input,remote?FromType.FromLocation:FromType.FromPath);
        media.AddOption(":no-audio");media.AddOption(":avcodec-hw=none");media.AddOption(":no-spu");media.AddOption(":file-caching=100");media.AddOption(":prefetch-buffer-size=1024");
        // Do not preparse the file: opening it twice is expensive over SFTP.
        // Track geometry is available after Play, and we correct the small captured frame then.
        var player=new MediaPlayer(vlc);
        var done=new TaskCompletionSource<(byte[] Data,int Width,int Height,int Pitch)>(TaskCreationOptions.RunContinuationsAsynchronously);
        int w=0,h=0,pitch=0;
        int maxPitch=(size*4+31)&~31;int maxLines=(size+31)&~31;
        var allocation=Marshal.AllocHGlobal(maxPitch*maxLines+31);
        var buffer=new IntPtr((allocation.ToInt64()+31)&~31L);
        try{
        player.SetVideoFormatCallbacks((ref IntPtr opaque,IntPtr chroma,ref uint width,ref uint height,ref uint pitches,ref uint lines)=>{
            if(width==0||height==0)return 0;
            double scale=(double)size/Math.Max(width,height);w=Math.Clamp((int)Math.Round(width*scale),1,size);h=Math.Clamp((int)Math.Round(height*scale),1,size);pitch=(w*4+31)&~31;
            width=(uint)w;height=(uint)h;pitches=(uint)pitch;lines=(uint)((h+31)&~31);
            Marshal.Copy(new byte[]{(byte)'R',(byte)'V',(byte)'3',(byte)'2'},0,chroma,4);return 1;
        },null);
        player.SetVideoCallbacks((_,planes)=>{Marshal.WriteIntPtr(planes,buffer);return IntPtr.Zero;},(_,_,_)=>{
            if(done.Task.IsCompleted||w<=0||h<=0)return;
            try{var bytes=new byte[pitch*h];Marshal.Copy(buffer,bytes,0,bytes.Length);for(int y=0;y<h;y++)for(int x=0;x<w;x++)bytes[y*pitch+x*4+3]=255;done.TrySetResult((bytes,w,h,pitch));}catch(Exception ex){done.TrySetException(ex);}
        },null);
        player.EncounteredError+=(_,_)=>done.TrySetException(new IOException("LibVLC thumbnail decode failed"));
            ct.ThrowIfCancellationRequested();if(!player.Play(media))throw new IOException("Cannot start LibVLC thumbnail decoder");Stage("play");
            var f=await done.Task.WaitAsync(ct);Stage("frame");
            using var bitmap=new SKBitmap(new SKImageInfo(f.Width,f.Height,SKColorType.Bgra8888,SKAlphaType.Opaque));
            for(int y=0;y<f.Height;y++)Marshal.Copy(f.Data,y*f.Pitch,IntPtr.Add(bitmap.GetPixels(),y*bitmap.RowBytes),f.Width*4);
            int finalW=f.Width,finalH=f.Height;
            // The callback receives coded dimensions (e.g. 160x96 for visible 160x80).
            // Read track metadata off the VLC callback thread, without opening the file again.
            var track=media.Tracks.FirstOrDefault(t=>t.TrackType==TrackType.Video);
            var video=track.Data.Video;
            if(track.TrackType==TrackType.Video&&video.Width>0&&video.Height>0){
                double sw=video.Width,sh=video.Height;
                if(video.SarNum>0&&video.SarDen>0)sw*=(double)video.SarNum/video.SarDen;
                double scale=(double)size/Math.Max(sw,sh);
                finalW=Math.Clamp((int)Math.Round(sw*scale),1,size);finalH=Math.Clamp((int)Math.Round(sh*scale),1,size);
            }
            else {uint vw=0,vh=0;if(player.Size(0,ref vw,ref vh)&&vw>0&&vh>0){double scale=(double)size/Math.Max(vw,vh);finalW=Math.Clamp((int)Math.Round(vw*scale),1,size);finalH=Math.Clamp((int)Math.Round(vh*scale),1,size);}}
            using var corrected=new SKBitmap(new SKImageInfo(finalW,finalH,SKColorType.Bgra8888,SKAlphaType.Opaque));
            using(var canvas=new SKCanvas(corrected))canvas.DrawBitmap(bitmap,new SKRect(0,0,finalW,finalH));
            Stage("geometry");
            using var png=corrected.Encode(SKEncodedImageFormat.Png,100)??throw new IOException("Cannot encode thumbnail");
            using(var file=File.Create(output))png.SaveTo(file);
            Stage("png");
            // The PNG is closed. A hung cleanup need not discard this completed frame.
            Console.WriteLine("THUMB_READY");Console.Out.Flush();
        }finally{try{player.Stop();}finally{player.Dispose();Marshal.FreeHGlobal(allocation);Stage("cleanup");}}
    }
}

// Native decoding is isolated: a hung libvlc Stop cannot occupy an application thread forever.
internal static class ThumbnailWorker {
    internal sealed record Request(string Input,bool Remote,int Size,string Output);
    internal static bool IsCommand(string[] args)=>args.Length>0&&(args[0]=="--thumbnail-worker"||args[0]=="--thumbnail-worker-persistent");
    static void DecodeRequest(Request request){
        if(request.Size<16||request.Size>1024||!Path.IsPathFullyQualified(request.Output))throw new ArgumentException("Invalid thumbnail request");
        if(request.Remote){
            if(!Uri.TryCreate(request.Input,UriKind.Absolute,out var uri)||uri.Scheme!="http"||uri.Host!="127.0.0.1")throw new ArgumentException("Only loopback media is accepted");
        }else if(!Path.IsPathFullyQualified(request.Input))throw new ArgumentException("Invalid local media path");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(7));
        MediaEngine.Thumbnail(request.Input,request.Remote,request.Size,request.Output,timeout.Token).GetAwaiter().GetResult();
    }
    internal static int Execute(string[] args){
        try{
            if(args[0]=="--thumbnail-worker-persistent"){
                // stdin is the lifetime of the parent-owned worker. No state is carried
                // across jobs except the initialized LibVLC instance and native caches.
                while(Console.ReadLine() is string line){
                    var request=System.Text.Json.JsonSerializer.Deserialize<Request>(line)??throw new ArgumentException("Empty thumbnail request");
                    DecodeRequest(request);
                    Console.WriteLine("THUMB_DONE");Console.Out.Flush();
                }
                return 0;
            }
            if(args.Length!=5||!int.TryParse(args[3],out int size)||(args[1]!="remote"&&args[1]!="local"))throw new ArgumentException("Invalid thumbnail worker arguments");
            DecodeRequest(new Request(args[2],args[1]=="remote",size,args[4]));return 0;
        }catch(Exception ex){Console.Error.WriteLine("THUMB error="+ex.GetType().Name+": "+ex.Message);Console.WriteLine("THUMB_ERROR");Console.Out.Flush();return 1;}
    }
    internal static ProcessStartInfo Self(params string[] args){
        var executable=Environment.ProcessPath??throw new IOException("Cannot locate thumbnail worker executable");
        var psi=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        if(Path.GetFileNameWithoutExtension(executable).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            psi.ArgumentList.Add(System.Reflection.Assembly.GetEntryAssembly()?.Location??throw new IOException("Cannot locate worker assembly"));
        foreach(var arg in args)psi.ArgumentList.Add(arg);
        psi.Environment["no_proxy"]="127.0.0.1,localhost";psi.Environment["NO_PROXY"]="127.0.0.1,localhost";
        return psi;
    }
    internal static bool Profile=>Environment.GetEnvironmentVariable("REMOTE_EXPLORER_THUMB_PROFILE")=="1";
    internal static async Task Run(ProcessStartInfo psi,CancellationToken ct,bool acceptFrame=false){
        ct.ThrowIfCancellationRequested();
        using var p=Process.Start(psi)??throw new IOException("Cannot launch thumbnail worker");
        var err=p.StandardError.ReadToEndAsync();
        async Task<bool> Ready(){while(await p.StandardOutput.ReadLineAsync(ct) is string line)if(line=="THUMB_READY")return true;return false;}
        var ready=Ready();var exit=p.WaitForExitAsync(ct);
        void Kill(){try{if(!p.HasExited)p.Kill(true);}catch{}}
        try{
            if(acceptFrame&&await Task.WhenAny(ready,exit)==ready&&await ready){
                // Let libvlc Stop/Dispose complete normally if fast. This worker has no
                // state to preserve after the frame; the OS can reclaim it if Stop hangs.
                if(await Task.WhenAny(exit,Task.Delay(400,ct))!=exit){
                    ct.ThrowIfCancellationRequested();Kill();
                    if(Profile)Console.Error.WriteLine("THUMB cleanup_forced=true");
                    return;
                }
            }
            await exit;bool frame=await ready;
            if(p.ExitCode!=0&&!(acceptFrame&&frame))throw new IOException("Thumbnail worker failed: "+p.ExitCode);
            if(acceptFrame&&!frame)throw new IOException("Thumbnail worker exited without a frame");
        }finally{
            Kill();
            try{await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1));}catch{}
            try{await ready.WaitAsync(TimeSpan.FromMilliseconds(200));}catch{}
            if(Profile){try{Console.Error.WriteLine(await err.WaitAsync(TimeSpan.FromMilliseconds(200)));}catch{}}
        }
    }
    static readonly object workersGate=new();
    static readonly HashSet<Process> workers=new();
    static bool shuttingDown;
    static void Kill(Process p){try{if(!p.HasExited)p.Kill(true);}catch{}}
    internal static void Shutdown(){
        lock(workersGate){shuttingDown=true;foreach(var p in workers)Kill(p);}
    }
    // One persistent child per lane; no shared native state between the two panes.
    // The request deadline also covers stdin writes, response reads and native cleanup.
    internal sealed class Persistent : IDisposable {
        readonly SemaphoreSlim gate=new(1);
        readonly string command;
        Process? process;
        Task? stderrPump;
        internal int Starts {get;private set;}
        internal Persistent(string command="--thumbnail-worker-persistent")=>this.command=command;
        static async Task PumpErrors(Process p){
            try{while(await p.StandardError.ReadLineAsync() is string line){if(Profile)Console.Error.WriteLine(line);}}catch(IOException){}catch(ObjectDisposedException){}catch(InvalidOperationException){}
        }
        async Task Reset(){
            var p=process;var pump=stderrPump;process=null;stderrPump=null;
            if(p==null)return;
            Kill(p);
            try{await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(500));}catch{}
            if(pump!=null)try{await pump.WaitAsync(TimeSpan.FromMilliseconds(100));}catch{}
            lock(workersGate)workers.Remove(p);
            p.Dispose();
        }
        async Task<Process> GetProcess(CancellationToken ct){
            ct.ThrowIfCancellationRequested();
            if(process is { } existing&&!existing.HasExited){if(Profile)Console.Error.WriteLine($"THUMB worker_reused pid={existing.Id}");return existing;}
            await Reset();ct.ThrowIfCancellationRequested();
            var psi=Self(command);psi.RedirectStandardInput=true;
            lock(workersGate){
                if(shuttingDown)throw new OperationCanceledException("Application is shutting down");
                process=Process.Start(psi)??throw new IOException("Cannot start persistent thumbnail worker");
                workers.Add(process);
            }
            var p=process!;Starts++;stderrPump=PumpErrors(p);
            if(Profile)Console.Error.WriteLine($"THUMB worker_started pid={p.Id}");return p;
        }
        static async Task<string> ReadMarker(Process p,CancellationToken ct){
            while(await p.StandardOutput.ReadLineAsync(ct).AsTask().WaitAsync(ct) is string line)
                if(line is "THUMB_READY" or "THUMB_DONE" or "THUMB_ERROR")return line;
            throw new IOException("Thumbnail worker closed its response stream");
        }
        internal async Task Decode(string input,bool remote,int size,string output,CancellationToken ct){
            await gate.WaitAsync(ct);
            try{
                var p=await GetProcess(ct);
                var json=System.Text.Json.JsonSerializer.Serialize(new Request(input,remote,size,output));
                await p.StandardInput.WriteLineAsync(json.AsMemory(),ct).WaitAsync(ct);await p.StandardInput.FlushAsync(ct).WaitAsync(ct);
                if(await ReadMarker(p,ct)!="THUMB_READY")throw new IOException("Thumbnail worker failed before producing a frame");
                // A completed image is safe to return even if this child's native
                // teardown hangs; only a healthy THUMB_DONE permits process reuse.
                using var cleanup=CancellationTokenSource.CreateLinkedTokenSource(ct);
                cleanup.CancelAfter(500);
                try{if(await ReadMarker(p,cleanup.Token)!="THUMB_DONE")throw new IOException("Thumbnail cleanup failed");}
                catch(Exception) when(!ct.IsCancellationRequested){
                    if(Profile)Console.Error.WriteLine("THUMB cleanup_forced=true");await Reset();
                }
                ct.ThrowIfCancellationRequested();
            }catch{await Reset();throw;}finally{gate.Release();}
        }
        public void Dispose(){Reset().GetAwaiter().GetResult();gate.Dispose();}
    }
}
