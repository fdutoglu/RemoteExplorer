using Design = RemoteExplorer.Design;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Themes.Fluent;
using RemoteExplorer;
using System.Diagnostics;

internal static class Program
{
    static async Task CompareVideo(IFileSystem fs,Entry video,CancellationToken ct){
        var lane=new Thumbnails.Lane();
        try{
            var sw=Stopwatch.StartNew();using var thumb=await Thumbnails.Get(fs,video,64,ct,lane);sw.Stop();
            Check(thumb!=null&&thumb.PixelSize.Width==64&&thumb.PixelSize.Height==32,"video thumbnail via LibVLC ("+fs.Label+")");Console.WriteLine($"METRIC: cold LibVLC thumbnail {sw.Elapsed.TotalMilliseconds:F1} ms ({fs.Label})");
            sw.Restart();using var warm=await Thumbnails.Get(fs,video,96,ct,lane);sw.Stop();
            Check(warm!=null&&warm.PixelSize.Width==96&&warm.PixelSize.Height==48,"second uncached thumbnail via LibVLC ("+fs.Label+")");
            Console.WriteLine($"METRIC: second uncached LibVLC thumbnail {sw.Elapsed.TotalMilliseconds:F1} ms ({fs.Label})");
            Check(lane.Worker.Starts==1,"LibVLC native instance reused across two uncached requests ("+fs.Label+")");
        }finally{lane.Worker.Dispose();}
    }
    static async Task TestThumbnailIsolation(CancellationToken ct){
        var left=new Thumbnails.Lane();var right=new Thumbnails.Lane();
        await left.Slot(true).WaitAsync(ct);
        try{
            Check(left.Slot(false).Wait(0),"busy video lane does not block its own images");left.Slot(false).Release();
            Check(right.Slot(true).Wait(0),"busy left video lane does not block right videos");right.Slot(true).Release();
            Check(right.Slot(false).Wait(0),"busy left video lane does not block right images");right.Slot(false).Release();
            using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);cancel.CancelAfter(500);
            var watch=Stopwatch.StartNew();
            try{await ThumbnailWorker.Run(ThumbnailWorker.Self("--test-thumbnail-hang"),cancel.Token);throw new Exception("Hung worker completed unexpectedly");}
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){Check(watch.Elapsed<TimeSpan.FromSeconds(3),"hung native worker process terminated within deadline plus cleanup");}
            using var cleanup=CancellationTokenSource.CreateLinkedTokenSource(ct);cleanup.CancelAfter(5000);watch.Restart();
            await ThumbnailWorker.Run(ThumbnailWorker.Self("--test-thumbnail-cleanup-hang"),cleanup.Token,true);Check(watch.Elapsed<TimeSpan.FromSeconds(5),"completed frame survives hung native cleanup");
        }finally{left.Slot(true).Release();}
    }
    static async Task TestPersistentWorker(CancellationToken ct){
        using var worker=new ThumbnailWorker.Persistent("--test-thumbnail-persistent");
        var output=Path.Combine(Path.GetTempPath(),"rex-worker-protocol-test-unused");
        await worker.Decode("ok",false,64,output,ct);await worker.Decode("ok",false,64,output,ct);
        Check(worker.Starts==1,"persistent worker reused across requests");
        await worker.Decode("cleanup",false,64,output,ct);
        await worker.Decode("ok",false,64,output,ct);
        Check(worker.Starts==2,"persistent worker replaced after hung cleanup");
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            timeout.CancelAfter(700);
            try{await worker.Decode("hang",false,64,output,timeout.Token);throw new Exception("Hung persistent worker completed unexpectedly");}
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
        }
        await worker.Decode("ok",false,64,output,ct);
        Check(worker.Starts==3,"persistent worker replaced after request cancellation");
    }
    // Read existing user-selected large media in place; never copy, delete or modify it.
    static async Task CompareLarge(IFileSystem fs,string path,CancellationToken ct){
        var e=(await fs.List(fs.Parent(path),ct)).Single(x=>x.Path==path);
        Check(Thumbnails.IsVideo(e),"large fixture is a video");
        Console.WriteLine($"INFO: large fixture bytes={e.Size} ({fs.Label})");
        var lane=new Thumbnails.Lane();
        try{
            foreach(var size in new[]{192,224}){
                var sw=Stopwatch.StartNew();using var thumb=await Thumbnails.Get(fs,e,size,ct,lane);
                Console.WriteLine($"METRIC: large LibVLC {(size==192?"first":"second uncached")} thumbnail {sw.Elapsed.TotalMilliseconds:F1} ms result={(thumb==null?"unavailable":$"{thumb.PixelSize.Width}x{thumb.PixelSize.Height}")}");
                Check(sw.Elapsed<Thumbnails.VideoDeadline+TimeSpan.FromSeconds(4),"large video work bounded");
            }
            Console.WriteLine($"METRIC: large LibVLC worker starts={lane.Worker.Starts}");
        }finally{lane.Worker.Dispose();}
    }
    static async Task TestPlayback(string input,bool remote,CancellationToken ct){
        using var media=MediaEngine.Open(input,remote);media.AddOption(":no-video");media.AddOption(":aout=dummy");
        using var player=new LibVLCSharp.Shared.MediaPlayer(MediaEngine.Instance);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(20));var token=timeout.Token;
        async Task Until(Func<bool> condition){while(!condition()){if(player.State==LibVLCSharp.Shared.VLCState.Error)throw new IOException("Playback decoder failed");await Task.Delay(50,token);}}
        try{Check(player.Play(media),"LibVLC starts audio decoder");await Until(()=>player.IsSeekable&&player.Time>200);player.Time=5000;await Until(()=>player.Time>=4900);Check(true,"LibVLC audio playback and seek ("+(remote?"SFTP stream":"local")+")");}finally{player.Stop();}
    }
    static void BmpFixture(string path,int width,int height){
        int stride=(width*3+3)&~3;int bytes=stride*height;
        using var w=new BinaryWriter(File.Create(path));
        w.Write((ushort)0x4d42);w.Write(54+bytes);w.Write(0);w.Write(54);
        w.Write(40);w.Write(width);w.Write(height);w.Write((ushort)1);w.Write((ushort)24);
        w.Write(0);w.Write(bytes);w.Write(0);w.Write(0);w.Write(0);w.Write(0);
        var row=new byte[stride];for(int x=0;x<width;x++){row[x*3]=255;row[x*3+1]=64;}
        for(int y=0;y<height;y++)w.Write(row);
    }
    static void WaveFixture(string path){
        const int rate=16000, seconds=12, samples=rate*seconds;using var w=new BinaryWriter(File.Create(path));
        void Tag(string v)=>w.Write(System.Text.Encoding.ASCII.GetBytes(v));Tag("RIFF");w.Write(36+samples*2);Tag("WAVE");Tag("fmt ");w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);Tag("data");w.Write(samples*2);for(int i=0;i<samples;i++)w.Write((short)(Math.Sin(i*2*Math.PI*440/rate)*2000));
    }
    [STAThread] static int Main(string[] args){
        if(ThumbnailWorker.IsCommand(args))return ThumbnailWorker.Execute(args);
        if(args.Contains("--test-thumbnail-persistent")){
            while(Console.ReadLine() is string line){
                var r=System.Text.Json.JsonSerializer.Deserialize<ThumbnailWorker.Request>(line)!;
                if(r.Input=="hang")Thread.Sleep(Timeout.Infinite);
                Console.WriteLine("THUMB_READY");Console.Out.Flush();
                if(r.Input=="cleanup")Thread.Sleep(Timeout.Infinite);
                Console.WriteLine("THUMB_DONE");Console.Out.Flush();
            }return 0;
        }
        if(args.Contains("--test-thumbnail-hang")){Thread.Sleep(Timeout.Infinite);return 1;}
        if(args.Contains("--test-thumbnail-cleanup-hang")){Console.WriteLine("THUMB_READY");Console.Out.Flush();Thread.Sleep(Timeout.Infinite);return 1;}
        var root=Directory.CreateTempSubdirectory("rex-media-test-").FullName;
        Environment.SetEnvironmentVariable("REMOTE_EXPLORER_THUMB_CACHE",Path.Combine(root,"cache"));
        try{
            AppBuilder.Configure<Application>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
            Design.Install(Application.Current!);
            if(Environment.GetEnvironmentVariable("REMOTE_EXPLORER_MEDIA_ONLY")!="1"){
                TestChrome();
                TestDesign();
                TestPresentation();
                TestInteraction();
                TestVirtualGrid();
                TestModernScrollBar();
            }
            Task.Run(()=>Run(root)).GetAwaiter().GetResult();
        }finally{ThumbnailWorker.Shutdown();Directory.Delete(root,true);}
        return 0;
    }
    static void TestChrome(){
        foreach(var name in Chrome.IconNames){
            var button=Chrome.IconButton(name,"Action "+name,()=>Task.CompletedTask);
            Check(button.Width==30&&button.Height==30&&button.Content is Chrome.CenteredGlyph&&Avalonia.Automation.AutomationProperties.GetName(button)=="Action "+name,"chrome icon geometry and accessible button: "+name);
        }
        var icons=Chrome.Row(Chrome.IconButton("more","More",()=>Task.CompletedTask),Chrome.IconButton("transfer","Transfer",()=>Task.CompletedTask),Chrome.IconButton("close","Close",()=>Task.CompletedTask));
        var tabs=Chrome.Row(Chrome.Tab("Home",false,true,()=>Task.CompletedTask,()=>Task.CompletedTask),Chrome.Tab("Projects",true,true,()=>Task.CompletedTask,()=>Task.CompletedTask));
        var header=Chrome.PanelHeader(tabs,icons);var footerLabel=new TextBlock{Text="Status",VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center,FontSize=11};var footer=Chrome.Footer(footerLabel,true);var w=new Window{Width=600,Height=150,Content=new StackPanel{Children={header,footer}}};
        try{w.Show();w.UpdateLayout();Dispatcher.UIThread.RunJobs();w.UpdateLayout();
            foreach(var b in icons.Children.OfType<Button>()){var glyph=(Chrome.CenteredGlyph)b.Content!;var r=glyph.InkBounds(glyph.Bounds.Size);var pos=glyph.TranslatePoint(default,b);Check(pos.HasValue&&Math.Abs(pos.Value.X+glyph.Bounds.Width/2-b.Bounds.Width/2)<1&&Math.Abs(pos.Value.Y+glyph.Bounds.Height/2-b.Bounds.Height/2)<1&&Math.Abs(r.X+r.Width/2-glyph.Bounds.Width/2)<.01&&Math.Abs(r.Y+r.Height/2-glyph.Bounds.Height/2)<.01,"laid out icon and geometry centered: "+Avalonia.Automation.AutomationProperties.GetName(b));}
            foreach(var tab in tabs.Children.OfType<Chrome.WorkspaceTab>()){var label=tab.GetVisualDescendants().OfType<TextBlock>().First(x=>x.Text=="Home"||x.Text=="Projects");var pos=label.TranslatePoint(default,tab);Check(pos.HasValue&&Math.Abs(pos.Value.Y+label.Bounds.Height/2-tab.Bounds.Height/2)<1,"tab text centered: "+label.Text);Check(tab.GetVisualDescendants().OfType<Button>().Count()==2,"tab contains independent close button: "+label.Text);var close=tab.GetVisualDescendants().OfType<Button>().Single(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Close tab: "+label.Text);Check(close.IsVisible&&close.Opacity==1&&close.IsHitTestVisible,"active and inactive tabs show close: "+label.Text);}
            var fp=footerLabel.TranslatePoint(default,footer);Check(Math.Abs(footer.Bounds.Height-24)<.01&&fp.HasValue&&Math.Abs(fp.Value.Y+footerLabel.Bounds.Height/2-footer.Bounds.Height/2)<=1,"24 DIP footer text centered");
        }finally{w.Close();Dispatcher.UIThread.RunJobs();}
        Check(Chrome.SelectionSummary([new Entry("Folder","/folder",true,false,0)],145)=="1 folder selected · 145 items","folder selection does not show misleading zero bytes");
    }
    static void TestModernScrollBar(){
        var bar=new ScrollBar{Width=10,Height=180,Minimum=0,Maximum=100,ViewportSize=20,Value=35,Orientation=Avalonia.Layout.Orientation.Vertical};Design.StyleTerminalScrollBar(bar);
        var w=new Window{Width=200,Height=240,Content=bar};try{w.Show();w.UpdateLayout();Dispatcher.UIThread.RunJobs();w.UpdateLayout();var thumb=bar.GetVisualDescendants().OfType<Thumb>().Single();var track=bar.GetVisualDescendants().OfType<Track>().Single();Check(thumb.Bounds.Width<=6.1&&thumb.Bounds.Height>0&&track.Value==35&&bar.GetVisualDescendants().OfType<RepeatButton>().Count()==2,"modern scrollbar native track, visible thumb and no arrow buttons");bar.Value=75;w.UpdateLayout();Check(track.Value==75,"modern scrollbar preserves native value binding");}finally{w.Close();Dispatcher.UIThread.RunJobs();}
        Check(Design.ThemeCard("Light").Tag as string=="Light"&&Design.ThemeCard("Dark").Tag as string=="Dark"&&Design.ThemeCard("System").Tag as string=="System","theme cards expose explicit preferences");
        Check(VirtualFileGrid.LayoutFor(1000,256).Size>192,"thumbnail range extends to 256 DIP");
    }
    static void TestDesign(){
        var parts=Design.PathParts("/home/user/media",p=>p=="/"?p:p[..Math.Max(1,p.LastIndexOf('/'))]);
        Check(parts.Select(p=>p.Path).SequenceEqual(new[]{"/","/home","/home/user","/home/user/media"}),"breadcrumb preserves exact ancestor paths");
        var odd=Design.PathParts("/a b/日本語",p=>p=="/"?p:p[..Math.Max(1,p.LastIndexOf('/'))]);
        Check(odd.Last().Label=="日本語"&&odd[1].Path=="/a b","breadcrumb handles spaces and Unicode");
        var b=new Button();Design.Tab(b,true);Design.Current(b,false);Check(b.Classes.Contains("tab")&&!b.Classes.Contains("current"),"tab selected state clears independently");
        var w=new Window{Width=400,Height=300,RequestedThemeVariant=Avalonia.Styling.ThemeVariant.Light,Content=Design.Surface(new TextBlock{Text="Theme fixture"},new Thickness(8))};
        try{w.Show();w.UpdateLayout();Dispatcher.UIThread.RunJobs();var light=(w.Background as ISolidColorBrush)?.Color;w.RequestedThemeVariant=Avalonia.Styling.ThemeVariant.Dark;w.UpdateLayout();Dispatcher.UIThread.RunJobs();var dark=(w.Background as ISolidColorBrush)?.Color;Check(light==Color.Parse("#F4F5F9")&&dark==Color.Parse("#1B1C24"),"light and dark canvas tokens switch at runtime");}finally{w.Close();Dispatcher.UIThread.RunJobs();}
    }
    static void TestPresentation(){
        var folder=new Entry("Folder","/folder",true,false,0);
        var small=new Entry("b.wav","/b.wav",false,false,100,20);
        var large=new Entry("a.srt","/a.srt",false,false,200,10);
        Check(FileSort.Apply(new[]{small,folder,large},FileSortKey.Size,true).SequenceEqual(new[]{folder,large,small}),"file size sort keeps directories first");
        Check(FileSort.Apply(new[]{small,folder,large},FileSortKey.Modified,false).SequenceEqual(new[]{folder,large,small}),"file date sort ascending");
        Check(FileSort.Apply(new[]{small,folder,large},FileSortKey.Name,true).SequenceEqual(new[]{folder,small,large}),"file name sort descending");
        Check(FileEntryView.Glyph(small)=="audio"&&FileEntryView.Glyph(large)=="subtitle"&&FileEntryView.Glyph(folder)=="folder","media types use distinct file artwork");
        Check(FileEntryView.TileWidth(192)<192&&FileEntryView.TileHeight(192)<192,"compact grid geometry at largest thumbnail size");
        var preferred=FileEntryView.TileWidth(192);var edge=VirtualFileGrid.LayoutFor(preferred*2.90+18,192);
        Check(edge.Columns==3&&edge.Width<preferred&&edge.Width*3<=preferred*2.90&&edge.Size<=192,"adaptive grid fits a third column near width threshold");
        var wider=VirtualFileGrid.LayoutFor(preferred*3.20+18,192);Check(wider.Columns==3&&wider.Size==192,"adaptive grid uses spare width without enlarging thumbnail resolution");
        var more=AdwaitaIcons.Get("more");Check(more!=null&&more.Bounds.Height>0,"visible vector overflow icon");
        var columns=new FileColumns();var row=(Grid)FileEntryView.Create(small,false,96,null,columns);
        var job=new TransferRow("Transferring · a.bin");job.SetProgress(25,100);var card=TransferRow.Card(job);
        var host=new StackPanel{Children={row,card}};var w=new Window{Width=500,Height=300,Content=host};
        try{w.Show();w.UpdateLayout();Dispatcher.UIThread.RunJobs();columns.Set(2,128);columns.Set(3,160);job.SetProgress(75,100);w.UpdateLayout();Dispatcher.UIThread.RunJobs();
            Check(row.ColumnDefinitions[2].Width.Value==128&&row.ColumnDefinitions[3].Width.Value==160,"file column resize propagates to realized row");
            var bar=card.GetVisualDescendants().OfType<ProgressBar>().Single();Check(bar.Value==75,"transfer card updates per-job progress");job.Text="Complete · Verified (SHA-256) · a.bin";w.UpdateLayout();Dispatcher.UIThread.RunJobs();Check(bar.Value==100&&!job.Running,"transfer card reports verified completion");
        }finally{w.Close();Dispatcher.UIThread.RunJobs();}
    }
    static void TestInteraction(){
        var values=new System.Collections.ObjectModel.ObservableCollection<string>(new[]{"a","b","c"});int events=0;values.CollectionChanged+=(_,_)=>events++;
        InteractionPolicy.Update(values,new[]{"a","b","c"});Check(events==0,"unchanged refresh emits no collection events");
        InteractionPolicy.Update(values,new[]{"a","new","b","c"});Check(events==1&&values.SequenceEqual(new[]{"a","new","b","c"}),"incremental insert preserves unchanged neighbors");
        InteractionPolicy.Update(values,new[]{"a","b","c"});Check(events==2,"incremental remove preserves unchanged neighbors");
        Check(InteractionPolicy.HiddenCrumbs(new double[]{60,80,100},300)==0&&InteractionPolicy.HiddenCrumbs(new double[]{60,80,100},180)>0,"breadcrumb overflow depends on width");
        Check(InteractionPolicy.PathsOverlap("host-a","/a/b","host-b","/a")&&!InteractionPolicy.PathsOverlap("host-a","/a/b","host-a","/a/b2"),"transfer path reservations include ancestors and exclude siblings");
        Check(InteractionPolicy.Overlaps(InteractionPolicy.Box(new Point(30,30),new Point(2,2)),new Rect(10,10,4,4))&&!InteractionPolicy.Overlaps(new Rect(0,0,4,4),new Rect(4,4,2,2)),"marquee geometry normalizes reverse drags and excludes touching edges");
        var verification=new TransferRow("Transferring · a.bin");verification.SetProgress(100,100);verification.SetVerification(new("a.bin",40,200));Check(verification.Verifying&&verification.CanCancel&&verification.Percent==20&&verification.Summary.Contains("Verifying SHA-256"),"verification has separate byte progress and cancel state");verification.Text="Complete · Verified (SHA-256) · a.bin";Check(!verification.Verifying&&verification.Percent==100&&!verification.CanCancel,"verification completion exits active state");
        Check(QuickPreview.NextIndex(0,-1,3)==0&&QuickPreview.NextIndex(0,1,3)==1&&QuickPreview.NextIndex(2,1,3)==2,"Quick Look navigation clamps at sequence boundaries");
        var job=new TransferRow("Transferring · a.bin"){RetryAction=()=>Task.CompletedTask};job.Text="Cancelled · a.bin";Check(!job.Running&&!job.CanCancel&&job.CanRetry,"cancelled transfer exposes retry instead of active controls");
    }
    static void TestVirtualGrid(){
        // Exercise the same grid and real file-card layout as MainWindow, not a stand-in TextBlock.
        // Attach a no-op preview callback: the actual media placeholder is present, but no I/O runs.
        var decodeRequests=new List<int>();
        var grid=new VirtualFileGrid((e,size,decodeSize)=>FileEntryView.Tile(e,size,(_,_,_,requested)=>decodeRequests.Add(requested),decodeSize));
        var host=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*")};Grid.SetColumn(grid,1);host.Children.Add(grid);
        var window=new Window{Width=1200,Height=650,Content=host};
        try{
            window.Show();
            void Layout(){for(int i=0;i<5;i++){window.UpdateLayout();Dispatcher.UIThread.RunJobs();}}
            Layout();
            Entry[] Entries(int n)=>Enumerable.Range(0,n).Select(i=>new Entry(i%5==0?$"folder-{i:D5}":$"media-file-with-a-long-name-{i:D5}.{(i%2==0?"mp4":"png")}","/fixture/"+i,i%5==0,false,1234567)).ToArray();
            Border[] Tiles()=>grid.GetVisualDescendants().OfType<Border>().Where(b=>b.Tag is Entry).ToArray();
            Entry[] source=[];
            foreach(int n in new[]{1000,10000,50000}){
                source=Entries(n);long before=grid.TilesCreated;var clock=Stopwatch.StartNew();
                grid.SetEntries(source,96);Layout();clock.Stop();
                var realized=Tiles();long created=grid.TilesCreated-before;
                Console.WriteLine($"METRIC: real grid first layout n={n}, elapsed={clock.Elapsed.TotalMilliseconds:F1}ms, realized={realized.Length}, created={created}, columns={grid.Columns}");
                Check(grid.Columns>1&&realized.Length>0&&realized.Length<1000&&created<1500&&realized.Any(t=>Equals(t.Tag,source[0])), $"real virtual grid initial controls bounded for {n} entries");
                Check(clock.Elapsed<TimeSpan.FromSeconds(5),$"real virtual grid initial layout below 5s regression guard for {n} entries");
            }
            // Exercise a real hover and press in the same Fluent grid used by the app.
            var tile=Tiles()[0];var row=tile.GetVisualAncestors().OfType<ListBoxItem>().First();
            var presenter=row.GetVisualDescendants().OfType<ContentPresenter>().First(p=>p.Name=="PART_ContentPresenter");
            bool Transparent()=>presenter.Background is ISolidColorBrush brush&&brush.Color.A==0;
            var point=tile.TranslatePoint(new Point(tile.Bounds.Width/2,tile.Bounds.Height/2),window)??throw new Exception("Grid tile not attached");
            window.MouseMove(point);Layout();
            Check(row.IsPointerOver&&Transparent(),"grid structural row stays transparent on hover");
            window.MouseDown(point,MouseButton.Left);Layout();
            Check(Transparent(),"grid structural row stays transparent on press");
            window.MouseUp(point,MouseButton.Left);Layout();
            Check(grid.SelectedIndex==-1&&Transparent(),"grid structural row has no selection highlight");
            long jumpStart=grid.TilesCreated;var jump=Stopwatch.StartNew();grid.ScrollToEntry(25000);Layout();jump.Stop();
            var after=Tiles();Console.WriteLine($"METRIC: grid distant jump elapsed={jump.Elapsed.TotalMilliseconds:F1}ms, offset={grid.Scroll?.Offset.Y}, realized={after.Length}, created={grid.TilesCreated-jumpStart}");
            Check(after.Length>0&&after.Length<1000&&grid.TilesCreated-jumpStart<1500&&(grid.Scroll?.Offset.Y??0)>0&&after.Any(t=>Equals(t.Tag,source[25000])),"virtual grid scrolls to distant real file card with bounded controls");
            grid.ScrollToEntry(0);Layout();Check(Tiles().Any(t=>Equals(t.Tag,source[0])),"virtual grid returns to first entry");
            long beforeRefresh=grid.TilesCreated;grid.SetEntries(source.ToArray(),96,true);Layout();Check(grid.TilesCreated==beforeRefresh,"unchanged grid refresh does not recreate visible cards");
            // Stay in the same column/visual-size band, but change the cell width.
            var originalTile=Tiles().First(t=>Equals(t.Tag,source[0]));var originalWidth=grid.CellWidth;var originalColumns=grid.Columns;
            var originalHeight=grid.CellHeight;long beforeWidth=grid.TilesCreated;decodeRequests.Clear();
            window.Width+=12;Layout();
            Check(grid.Columns==originalColumns&&grid.CellHeight==originalHeight&&grid.CellWidth!=originalWidth,"width-only resize changes cell width without changing grid geometry");
            Check(grid.TilesCreated==beforeWidth&&Tiles().Contains(originalTile)&&decodeRequests.Count==0,"width-only resize preserves tiles and does not request thumbnails");
            Check(Math.Abs(originalTile.Width-(grid.CellWidth-4))<.01,"width-only resize updates existing tile width");
            int oldColumns=grid.Columns;decodeRequests.Clear();grid.SetEntries(source,192);Layout();Check(grid.Columns<oldColumns&&Tiles().Any(t=>Equals(t.Tag,source[0])),"virtual grid thumbnail resize reflows rows");
            Check(decodeRequests.Count>0&&decodeRequests.All(x=>x==192),"explicit thumbnail slider change requests new decode resolution");
            // Three columns remain three when the cards shrink adaptively.
            var adaptiveTile=Tiles().First(t=>Equals(t.Tag,source[0]));int adaptiveColumns=grid.Columns;decodeRequests.Clear();window.Width=940;Layout();
            Check(grid.Columns==adaptiveColumns&&VirtualFileGrid.LayoutFor(grid.Bounds.Width,192).Size<192,"adaptive grid shrinks visual cards without changing column count");
            Check(Tiles().Contains(adaptiveTile)&&decodeRequests.All(x=>x==192)&&((FileEntryView.GridTile)adaptiveTile).DisplaySize<192,"adaptive resize preserves existing thumbnail controls");
            decodeRequests.Clear();window.Width=1700;Layout();
            Check(decodeRequests.Count>0&&decodeRequests.All(x=>x==192),"column reflow preserves preferred thumbnail decode resolution");
            Check(grid.Columns>0&&Tiles().Length>0&&Tiles().Length<1000,"virtual grid window resize remains bounded");
            var small=Entries(12);grid.SetEntries(small,96);Layout();Check(Tiles().All(t=>small.Contains((Entry)t.Tag!))&&Tiles().Any(t=>Equals(t.Tag,small[0])),"virtual grid folder change clears stale tiles");
            grid.SetEntries([],96);Layout();Check(Tiles().Length==0,"virtual grid empty folder clears tiles");
        }finally{window.Close();Dispatcher.UIThread.RunJobs();}
    }
    static void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);}
    static async Task<Entry> Find(IFileSystem fs,string folder,string name,CancellationToken ct)=>(await fs.List(folder,ct)).Single(x=>x.Name==name);
    static async Task Run(string root){
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));var ct=timeout.Token;await using var local=new LocalFileSystem();var folder=Path.Combine(root,"files");Directory.CreateDirectory(folder);
        var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAKAAAABQCAIAAAARP+ljAAAA1UlEQVR4nO3RAQkAIQDAwPeDGNachjGFCOMuwWBjrv3R9b8O4C6D4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOMzjO4DiD4wyOO7osAhwMZ9blAAAAAElFTkSuQmCC");await File.WriteAllBytesAsync(Path.Combine(folder,"image.png"),png,ct);await File.WriteAllTextAsync(Path.Combine(folder,"bad.png"),"not an image",ct);
        await File.WriteAllTextAsync(Path.Combine(folder,"quick.txt"),"Quick Look ✓",ct);Check(await QuickPreview.ReadText(local,await Find(local,folder,"quick.txt",ct),ct)=="Quick Look ✓","bounded Quick Look text decode");
        var image=await Find(local,folder,"image.png",ct);Check(Thumbnails.IsImage(image)&&!Thumbnails.IsVideo(image),"image type detection");
        using(var b=await Thumbnails.Get(local,image,64,ct)){Check(b!=null&&b.PixelSize.Width==64&&b.PixelSize.Height==32,"local image decode to 64x32");}
        var cached=Directory.GetFiles(Path.Combine(root,"cache"),"*.png");Check(cached.Length==1,"thumbnail cache file created");
        using(var b=await Thumbnails.Get(local,image,112,ct)){Check(b!=null&&b.PixelSize.Width==112,"thumbnail size participates in cache key");}
        using(var bad=await Thumbnails.Get(local,await Find(local,folder,"bad.png",ct),64,ct)){Check(bad==null,"corrupt image fallback");}
        using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();try{using var b=await Thumbnails.Get(local,image,64,cancelled.Token);throw new Exception("FAIL: cancelled preview succeeded");}catch(OperationCanceledException){Check(true,"thumbnail cancellation");}}
        await TestThumbnailIsolation(ct);await TestPersistentWorker(ct);
        var busyLane=new Thumbnails.Lane();var otherLane=new Thumbnails.Lane();await busyLane.Slot(true).WaitAsync(ct);
        try{using var a=await Thumbnails.Get(local,image,88,ct,busyLane);using var b=await Thumbnails.Get(local,image,96,ct,otherLane);Check(a!=null&&b!=null,"real image decoding while another video lane is occupied");}finally{busyLane.Slot(true).Release();}
        WaveFixture(Path.Combine(folder,"tone.wav"));var audio=await Find(local,folder,"tone.wav",ct);Check(Thumbnails.IsAudio(audio),"audio type detection");await TestPlayback(audio.Path,false,ct);
        // Original synthetic 160x80 blue MPEG-4 fixture, generated once during development.
        // No external executable or network download is needed to run this test.
        await File.WriteAllBytesAsync(Path.Combine(folder,"clip.mp4"),Convert.FromBase64String("AAAAHGZ0eXBpc29tAAACAGlzb21pc28ybXA0MQAAA3xtb292AAAAbG12aGQAAAAAAAAAAAAAAAAAAAPoAAAD6AABAAABAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAACp3RyYWsAAABcdGtoZAAAAAMAAAAAAAAAAAAAAAEAAAAAAAAD6AAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAoAAAAFAAAAAAACRlZHRzAAAAHGVsc3QAAAAAAAAAAQAAA+gAAAAAAAEAAAAAAh9tZGlhAAAAIG1kaGQAAAAAAAAAAAAAAAAAACgAAAAoAFXEAAAAAAAtaGRscgAAAAAAAAAAdmlkZQAAAAAAAAAAAAAAAFZpZGVvSGFuZGxlcgAAAAHKbWluZgAAABR2bWhkAAAAAQAAAAAAAAAAAAAAJGRpbmYAAAAcZHJlZgAAAAAAAAABAAAADHVybCAAAAABAAABinN0YmwAAADqc3RzZAAAAAAAAAABAAAA2m1wNHYAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAoABQAEgAAABIAAAAAAAAAAETTGF2YzYxLjE5LjEwMSBtcGVnNAAAAAAAAAAAAAAAAAAY//8AAABgZXNkcwAAAAADgICATwABAASAgIBBIBEAAAAAAw1AAAAN8AWAgIAvAAABsAEAAAG1iRMAAAEAAAABIADEjYgAVQUEChRDAAABskxhdmM2MS4xOS4xMDEGgICAAQIAAAAQcGFzcAAAAAEAAAABAAAAFGJ0cnQAAAAAAAMNQAAADfAAAAAYc3R0cwAAAAAAAAABAAAACgAABAAAAAAUc3RzcwAAAAAAAAABAAAAAQAAABxzdHNjAAAAAAAAAAEAAAABAAAACgAAAAEAAAA8c3RzegAAAAAAAAAAAAAACgAAALkAAAAdAAAAHQAAAB0AAAAdAAAAHQAAAB0AAAAdAAAAHQAAAB0AAAAUc3RjbwAAAAAAAAABAAADqAAAAGF1ZHRhAAAAWW1ldGEAAAAAAAAAIWhkbHIAAAAAAAAAAG1kaXJhcHBsAAAAAAAAAAAAAAAALGlsc3QAAAAkqXRvbwAAABxkYXRhAAAAAQAAAABMYXZmNjEuNy4xMDMAAAAIZnJlZQAAAcZtZGF0AAABswAQBwAAAbYQwKMFQ2wPALY22/jbb+Ntv422/jbb+Ntv422/jbb+Ntv3AACUJGCobYHgFsbbfxtt/G238bbfxtt/G238bbfxtt/G234AAKgkYKhtgeAWxtt/G238bbfxtt/G238bbfxtt/G238bbfgAAvCRgqG2B4BbG238bbfxtt/G238bbfxtt/G238bbfxtt+AADQJGCobYHgFsbbfxtt/G238bbfxtt/G238bbfxtt/G234AAAG2UeBH/38AAJQn/gAAqCf+AAC8J/4AANAn/gAAAbZSwEf/fwAAlCf+AACoJ/4AALwn/gAA0Cf+AAABtlPgR/9/AACUJ/4AAKgn/gAAvCf+AADQJ/4AAAG2VMBH/38AAJQn/gAAqCf+AAC8J/4AANAn/gAAAbZV4Ef/fwAAlCf+AACoJ/4AALwn/gAA0Cf+AAABtlbAR/9/AACUJ/4AAKgn/gAAvCf+AADQJ/4AAAG2V+BH/38AAJQn/gAAqCf+AAC8J/4AANAn/gAAAbZYwEf/fwAAlCf+AACoJ/4AALwn/gAA0Cf+AAABtlngR/9/AACUJ/4AAKgn/gAAvCf+AADQJ/4="),ct);
        var video=await Find(local,folder,"clip.mp4",ct);Check(Thumbnails.IsVideo(video),"video type detection");await CompareVideo(local,video,ct);
        BmpFixture(Path.Combine(folder,"large.bmp"),4096,2048);
        BmpFixture(Path.Combine(folder,"portrait.bmp"),2048,4096);
        var largeImage=await Find(local,folder,"large.bmp",ct);var portrait=await Find(local,folder,"portrait.bmp",ct);
        Check(largeImage.Size>16*1024*1024,"large image fixture exercises former external-decoder path");
        using(var b=await Thumbnails.Get(local,largeImage,64,ct)){Check(b!=null&&b.PixelSize.Width==64&&b.PixelSize.Height==32,"large local image via Skia");}
        using(var b=await Thumbnails.Get(local,portrait,64,ct)){Check(b!=null&&b.PixelSize.Width==32&&b.PixelSize.Height==64,"large portrait image fits thumbnail bounds");}
        var oversized=Path.Combine(folder,"oversized.bmp");using(var f=File.Create(oversized))f.SetLength(17L*1024*1024);
        using(var b=await Thumbnails.Get(local,await Find(local,folder,"oversized.bmp",ct),64,ct)){Check(b==null,"invalid large image fallback");}
        var largeLocal=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_TEST_LARGE_LOCAL");if(!string.IsNullOrWhiteSpace(largeLocal))await CompareLarge(local,Path.GetFullPath(largeLocal),ct);
        var host=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_TEST_HOST");
        if(!string.IsNullOrWhiteSpace(host)){
            await using var remote=await SftpFileSystem.Connect(host,ct);var home=await remote.Home(ct);var name="remote-explorer-media-test-"+Guid.NewGuid().ToString("N");var remoteFolder=remote.Join(home,name);await remote.Mkdir(remoteFolder,ct);Console.WriteLine("INFO: isolated remote media fixture: "+remoteFolder);
            try{
                var largeRemote=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_TEST_LARGE_REMOTE");if(!string.IsNullOrWhiteSpace(largeRemote))await CompareLarge(remote,largeRemote,ct);
                await FileOperations.Copy(local,await FileOperations.Snapshot(local,image,ct),remote,remoteFolder,image.Name,_=>{},ct,true);
                await FileOperations.Copy(local,await FileOperations.Snapshot(local,audio,ct),remote,remoteFolder,audio.Name,_=>{},ct,true);var ra=await Find(remote,remoteFolder,audio.Name,ct);await remote.Preview(ra.Path,(url,t)=>TestPlayback(url,true,t),ct,true);
                var re=await Find(remote,remoteFolder,image.Name,ct);using(var b=await Thumbnails.Get(remote,re,64,ct)){Check(b!=null&&b.PixelSize.Width==64,"remote image thumbnail");}
                await FileOperations.Copy(local,await FileOperations.Snapshot(local,largeImage,ct),remote,remoteFolder,largeImage.Name,_=>{},ct,true);
                var largeRemoteImage=await Find(remote,remoteFolder,largeImage.Name,ct);
                using(var b=await Thumbnails.Get(remote,largeRemoteImage,64,ct)){Check(b!=null&&b.PixelSize.Width==64&&b.PixelSize.Height==32,"large remote image via Skia");}
                using(var b=await Thumbnails.Get(remote,largeRemoteImage with {Size=Thumbnails.MaxRemoteImageBytes+1},64,ct)){Check(b==null,"remote image byte limit fallback");}
                await FileOperations.Copy(local,await FileOperations.Snapshot(local,video,ct),remote,remoteFolder,video.Name,_=>{},ct,true);var rv=await Find(remote,remoteFolder,video.Name,ct);await CompareVideo(remote,rv,ct);await remote.Preview(rv.Path,async(url,t)=>{using var client=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler{UseProxy=false});using var req=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,url);req.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(0,31);using var result=await client.SendAsync(req,t);Check(result.StatusCode==System.Net.HttpStatusCode.PartialContent&&(await result.Content.ReadAsByteArrayAsync(t)).Length==32,"live streaming HTTP range");},ct,true);
            }finally{try{using var cleanup=new CancellationTokenSource(TimeSpan.FromMinutes(2));await FileOperations.Delete(remote,await Find(remote,home,name,cleanup.Token),cleanup.Token);Console.WriteLine("PASS: remote media fixture cleaned");}finally{await OpenSsh.CloseMasters();}}
        }else Console.WriteLine("SKIP: remote media thumbnail tests (no selected SSH host)");
        // Cache-hit test deliberately removes only our own fixture, proving no second source read is necessary.
        File.Delete(image.Path);using(var b=await Thumbnails.Get(local,image,64,ct)){Check(b!=null&&b.PixelSize.Width==64,"cache hit without source read");}
        Thumbnails.Clear();Check(!Directory.EnumerateFiles(Path.Combine(root,"cache"),"*.png").Any(),"isolated thumbnail cache clear");
        var cache=Thumbnails.CachePath;
        var old=Path.Combine(cache,new string('A',64)+".png");var fresh=Path.Combine(cache,new string('B',64)+".png");var newer=Path.Combine(cache,new string('C',64)+".png");var unrelated=Path.Combine(cache,"unrelated.png");
        File.WriteAllBytes(old,new byte[100]);File.SetLastWriteTimeUtc(old,DateTime.UtcNow.AddDays(-8));
        File.WriteAllBytes(fresh,new byte[700*1024]);File.SetLastWriteTimeUtc(fresh,DateTime.UtcNow.AddHours(-1));
        File.WriteAllBytes(newer,new byte[700*1024]);File.WriteAllBytes(unrelated,new byte[100]);
        Thumbnails.Configure(2,7);Check(!File.Exists(old)&&File.Exists(fresh)&&File.Exists(newer),"cache retention pruning on configure");
        Thumbnails.Configure(1,7);var usage=Thumbnails.Usage();Check(usage.Bytes==700*1024&&usage.Count==1&&File.Exists(newer)&&!File.Exists(fresh),"cache capacity and most recently used eviction");
        Thumbnails.Clear();Check(Thumbnails.Usage().Count==0&&File.Exists(unrelated),"cache clear preserves unrelated files");
    }
}
