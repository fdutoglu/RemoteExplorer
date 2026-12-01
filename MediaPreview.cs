using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using LibVLCSharp.Avalonia;
namespace RemoteExplorer;
internal sealed class MediaPreview : IAsyncDisposable {
    readonly CancellationTokenSource lifetime=new();
    readonly MediaPlayer player;
    readonly VideoView? video;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(200)};
    readonly TextBlock status=new(){Text="Opening media…",TextWrapping=TextWrapping.Wrap};
    readonly TextBlock clock=new(){Text="0:00 / —",VerticalAlignment=VerticalAlignment.Center};
    readonly Slider seek=new(){Minimum=0,Maximum=1000,IsEnabled=false};
    readonly Slider volume=new(){Minimum=0,Maximum=100,Value=75,Width=100};
    readonly Button toggle=new(){Content="Pause",IsEnabled=false};
    readonly Button mute=new(){Content="Mute"};
    readonly TaskCompletionSource<string> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    Task? bridge;
    Media? media;
    bool updating,disposed;
    public Control View {get;}
    public MediaPreview(bool isVideo,string title){
        player=new MediaPlayer(MediaEngine.Instance);
        var layout=new Grid{RowDefinitions=new RowDefinitions("*,Auto,Auto,Auto"),RowSpacing=8,Margin=new Thickness(10)};
        if(isVideo){video=new VideoView{MediaPlayer=player,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};layout.Children.Add(video);}
        else layout.Children.Add(new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Spacing=12,Children={new TextBlock{Text="♫",FontSize=64,HorizontalAlignment=HorizontalAlignment.Center},new TextBlock{Text=title,FontSize=20,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center}}});
        Grid.SetRow(seek,1);layout.Children.Add(seek);
        var controls=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,Auto,*,Auto,Auto"),ColumnSpacing=8};controls.Children.Add(toggle);
        var restart=new Button{Content="↺ 10 s"};restart.Click+=(_,_)=>{if(!disposed&&player.IsSeekable)player.Time=Math.Max(0,player.Time-10000);};Grid.SetColumn(restart,1);controls.Children.Add(restart);
        Grid.SetColumn(clock,2);controls.Children.Add(clock);Grid.SetColumn(mute,3);controls.Children.Add(mute);Grid.SetColumn(volume,4);controls.Children.Add(volume);Grid.SetRow(controls,2);layout.Children.Add(controls);Grid.SetRow(status,3);layout.Children.Add(status);
        toggle.Click+=(_,_)=>{if(disposed)return;if(player.IsPlaying)player.SetPause(true);else if(player.State==VLCState.Ended&&media!=null)player.Play(media);else player.SetPause(false);};
        mute.Click+=(_,_)=>{if(disposed)return;player.Mute=!player.Mute;mute.Content=player.Mute?"Unmute":"Mute";};
        volume.PropertyChanged+=(_,e)=>{if(!disposed&&e.Property==RangeBaseValueProperty)player.Volume=(int)volume.Value;};
        seek.PropertyChanged+=(_,e)=>{if(!disposed&&!updating&&e.Property==RangeBaseValueProperty&&player.IsSeekable)player.Position=(float)(seek.Value/1000);};
        timer.Tick+=(_,_)=>Update();View=layout;
    }
    static AvaloniaProperty RangeBaseValueProperty=>Avalonia.Controls.Primitives.RangeBase.ValueProperty;
    static string Time(long ms)=>ms<0?"—":TimeSpan.FromMilliseconds(ms).ToString(ms>=3600000?@"h\:mm\:ss":@"m\:ss");
    void Update(){
        if(disposed)return;updating=true;try{
            var state=player.State;toggle.IsEnabled=state is VLCState.Playing or VLCState.Paused or VLCState.Ended;toggle.Content=player.IsPlaying?"Pause":"Play";
            seek.IsEnabled=player.IsSeekable&&player.Length>0;seek.Value=Math.Clamp(double.IsFinite(player.Position)?player.Position*1000:0,0,1000);clock.Text=Time(player.Time)+" / "+Time(player.Length);
            status.Text=state switch{VLCState.Opening=>"Opening media…",VLCState.Buffering=>"Buffering…",VLCState.Error=>"Playback failed.",VLCState.Ended=>"Playback ended.",VLCState.Playing=>"",VLCState.Paused=>"Paused",_=>"Waiting for media…"};
        }finally{updating=false;}
    }
    public async Task Start(IFileSystem fs,Entry entry,CancellationToken ct){
        using var startup=CancellationTokenSource.CreateLinkedTokenSource(ct,lifetime.Token);startup.CancelAfter(TimeSpan.FromSeconds(20));
        string input=entry.Path;bool remote=fs is SftpFileSystem;
        if(fs is SftpFileSystem sftp){
            bridge=Task.Run(async()=>{try{await sftp.Preview(entry.Path,async(url,t)=>{ready.TrySetResult(url);await Task.Delay(Timeout.Infinite,t);},lifetime.Token,true);}catch(OperationCanceledException) when(lifetime.IsCancellationRequested){ready.TrySetCanceled();}catch(Exception ex){ready.TrySetException(ex);Dispatcher.UIThread.Post(()=>{if(!disposed){timer.Stop();status.Text="Stream disconnected: "+ex.Message;}});}});
            input=await ready.Task.WaitAsync(startup.Token);
        }
        startup.Token.ThrowIfCancellationRequested();if(disposed)return;
        media=MediaEngine.Open(input,remote);if(video==null)media.AddOption(":no-video");
        if(!player.Play(media))throw new IOException("Cannot start playback");player.Volume=(int)volume.Value;timer.Start();
    }
    public async ValueTask DisposeAsync(){
        if(disposed)return;disposed=true;timer.Stop();if(video!=null)video.MediaPlayer=null;
        lifetime.Cancel();try{if(bridge!=null)await bridge;}finally{try{await Task.Run(()=>{try{player.Stop();}finally{player.Dispose();media?.Dispose();}});}finally{lifetime.Dispose();}}
    }
}
