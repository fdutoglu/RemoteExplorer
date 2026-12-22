using System.Diagnostics;
using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Iciclecreek.Terminal;

namespace RemoteExplorer;
public sealed class MainWindow : Window
{
    readonly Pane left,right; Pane active; 
    readonly HostSettings settings;
    readonly string? smokeRoot;
    readonly TransferJournal journal;
    readonly TextBlock status=new(){Text="",VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly ProgressBar progress=new(){Width=180,IsVisible=false,Minimum=0,Maximum=100};
    readonly Button cancel=new(){Content="Cancel all",IsEnabled=false,IsVisible=false};
    readonly StackPanel actions=new(){Orientation=Orientation.Horizontal,Spacing=2};
    readonly StackPanel terminalTabs=new(){Orientation=Orientation.Horizontal,Spacing=4};
    readonly Grid terminalViews=new();
    readonly TextBlock terminalHint=new(){Text="Open a terminal in the selected folder",Opacity=.7};
    readonly List<(TerminalControl View, Chrome.WorkspaceTab Tab, string Host)> terminals=[];
    TerminalControl? selectedTerminal;
    readonly HashSet<TerminalControl> exitedTerminals=[];
    readonly Dictionary<TerminalControl,ManagedShell> managedTerminals=[];
    Pane? followPane,browserFollowPane;
    readonly BrowserFolderFollow browserFollow=new();
    readonly CheckBox followBrowser=new(){Content="Follow browser folder"};
    bool directorySyncRunning;
    const int AutomaticTerminalLimit=12;
    
    readonly DispatcherTimer directoryTimer=new(){Interval=TimeSpan.FromMilliseconds(600)};
    readonly CheckBox followDirectory=new(){Content="Follow terminal folder"};
    string? observedDirectory; TerminalControl? observedTerminal;
    readonly ListBox jobs=new(),historyJobs=new(); readonly ObservableCollection<TransferRow> jobLines=[]; readonly Dictionary<int,CancellationTokenSource> jobCancellation=[];
    readonly ListBox devices=new(){MinHeight=70}; readonly ListBox favorites=new(){MinHeight=55};
    readonly Border sidebar; readonly Grid panes; readonly Grid shell;
    readonly Grid root, lower, body; readonly Grid queue; readonly Border queueSurface; readonly GridSplitter drawerSplitter;
    bool terminalShown,queueShown,sidebarShown=true; double drawerHeight=245;
    readonly TextBlock activeLabel=new(){FontSize=12,Opacity=.7,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};

    CancellationTokenSource? busy,transferBusy;
    sealed record TransferRequest(ClipboardSelection Selection,string Host,string Folder,int First,bool Verify,bool Preserve,int Parallel,QueuedTransferIntent[] Intents,FileStream[] Leases,bool Restored);
    readonly Queue<TransferRequest> pendingTransfers=new();
    TransferRequest? currentTransfer;
    bool transferPump;
    long bytes,total; readonly Stopwatch clock=new(); long lastUpdate;
    record ClipboardSelection(string Host,Entry[] Entries); ClipboardSelection? clipboard,dragSelection;
    public MainWindow(string? smokeRoot=null,Action<int>? smokeExit=null)
    {
        this.smokeRoot=smokeRoot;
        settings=smokeRoot==null?HostSettings.Load():new HostSettings{EnableThumbnails=false,RightGrid=true};
        journal=new TransferJournal(smokeRoot==null?null:System.IO.Path.Combine(smokeRoot,"journal"));
        Thumbnails.Configure(settings.ThumbnailCacheMiB,settings.ThumbnailCacheDays);
        Title="Remote Explorer";Width=1280;Height=830;MinWidth=960;MinHeight=600;
        if(smokeRoot==null){Width=Math.Clamp(settings.WindowWidth,960,2400);Height=Math.Clamp(settings.WindowHeight,600,1600);sidebarShown=settings.SidebarVisible;drawerHeight=Math.Clamp(settings.DrawerHeight,140,700);}
        left=new Pane(this,"Left");right=new Pane(this,"Right");active=right;
        root=new Grid{Margin=new Thickness(8,3,8,0),RowDefinitions=new RowDefinitions("Auto,*,0,0,24"),RowSpacing=2};
        var header=new Grid{Name="WorkspaceToolbar",ColumnDefinitions=new ColumnDefinitions("*,Auto,*"),ColumnSpacing=0,Height=36};
        actions.Children.Add(Chrome.IconButton("copyright","Copy left → right",()=>Copy(left,right)));
        actions.Children.Add(Chrome.IconButton("copyleft","Copy right → left",()=>Copy(right,left)));
        actions.Children.Add(Chrome.IconButton("folderplus","New folder in active pane",()=>NewFolder(active)));
        actions.Children.Add(Chrome.IconButton("star","Bookmark active folder",()=>Bookmark(active)));
        actions.Children.Add(Chrome.Menu("More file actions",Chrome.Item("Copy to clipboard",()=>{Remember(active);return Task.CompletedTask;},"copy"),Chrome.Item("Paste",()=>Paste(active),"paste"),Chrome.Item("Move to other pane",()=>Move(active,active==left?right:left),"transfer"),Chrome.Item("Rename",()=>Rename(active),"edit"),Chrome.Item("Delete permanently",()=>Delete(active),"trash"),Chrome.Item("Refresh",()=>RefreshPane(active),"refresh"),Chrome.Item("Recover interrupted transfers…",RecoverTransfers,"history")));
        var center=Chrome.Row(actions);center.HorizontalAlignment=HorizontalAlignment.Center;Grid.SetColumn(center,1);header.Children.Add(center);
        var utilities=Chrome.Row(Chrome.IconButton("sidebar","Show / hide sidebar",()=>{sidebarShown=!sidebarShown;UpdateSidebar();return Task.CompletedTask;}),Chrome.IconButton("terminal","Show / hide terminal (opens here if none)",ToggleTerminal),Chrome.IconButton("transfer","Show / hide transfers",()=>{queueShown=!queueShown;UpdateDrawer();return Task.CompletedTask;}),Chrome.IconButton("settings","Settings",SettingsDialog));utilities.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(utilities,2);header.Children.Add(utilities);root.Children.Add(header);
        body=new Grid{ColumnDefinitions=new ColumnDefinitions("224,*"),ColumnSpacing=8};
        var sideContent=new Grid{RowDefinitions=new RowDefinitions("Auto,Auto,Auto,*"),RowSpacing=8};
        var deviceHeader=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};deviceHeader.Children.Add(Chrome.Section("DEVICES"));var deviceTools=Chrome.Row(Chrome.IconButton("plus","Add SSH host",AddHost),Chrome.IconButton("discover","Discover SSH devices",Discover),Chrome.Menu("Device actions",Chrome.Item("Discovery ports…",EditPorts,"settings"),Chrome.Item("Rename device…",RenameDevice,"edit"),Chrome.Item("Forget saved host",ForgetHost,"trash")));Grid.SetColumn(deviceTools,1);deviceHeader.Children.Add(deviceTools);sideContent.Children.Add(deviceHeader);
        devices.MaxHeight=260;devices.Classes.Add("compact-files");devices.Classes.Add("sidebar-items");devices.Background=Brushes.Transparent;devices.BorderThickness=new Thickness(0);devices.ItemTemplate=new FuncDataTemplate<string>((h,_)=>{var label=Chrome.Label(settings.DisplayName(h??""),h==HostSettings.Local?"computer":"server");ToolTip.SetTip(label,h??"");return label;},false);Grid.SetRow(devices,1);sideContent.Children.Add(devices);
        var favHeader=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};favHeader.Children.Add(Chrome.Section("BOOKMARKS"));var favTools=Chrome.Menu("Bookmark actions",Chrome.Item("Bookmark active folder",()=>Bookmark(active),"star"),Chrome.Item("Remove selected bookmark",RemoveBookmark,"trash"));Grid.SetColumn(favTools,1);favHeader.Children.Add(favTools);Grid.SetRow(favHeader,2);sideContent.Children.Add(favHeader);
        favorites.Classes.Add("compact-files");favorites.Classes.Add("sidebar-items");favorites.Background=Brushes.Transparent;favorites.BorderThickness=new Thickness(0);favorites.ItemTemplate=new FuncDataTemplate<Favorite>((f,_)=>{if(f==null)return new TextBlock();var label=new TextBlock{Text=f.Path.TrimEnd('/','\\').Split('/','\\').LastOrDefault()??f.Path,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12};var hostLabel=new TextBlock{Text=settings.DisplayName(f.Host),Opacity=.65,FontSize=10,TextTrimming=TextTrimming.CharacterEllipsis};var g=new Grid{ColumnDefinitions=new ColumnDefinitions("20,*"),ColumnSpacing=5};g.Children.Add(Chrome.Icon("star",15));var st=new StackPanel{Spacing=1,Children={label,hostLabel}};Grid.SetColumn(st,1);g.Children.Add(st);ToolTip.SetTip(g,f.ToString());return g;},false);Grid.SetRow(favorites,3);sideContent.Children.Add(favorites);
        sidebar=Design.Inset(sideContent);sidebar.Padding=new Thickness(9);sidebar.BorderBrush=Chrome.Line;sidebar.BorderThickness=new Thickness(1);body.Children.Add(sidebar);
        panes=new Grid{ColumnDefinitions=new ColumnDefinitions("*,3,*"),ColumnSpacing=3};panes.Children.Add(left.View);var paneSplitter=new GridSplitter{Width=3,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext,Background=Chrome.Line};Grid.SetColumn(paneSplitter,1);panes.Children.Add(paneSplitter);Grid.SetColumn(right.View,2);panes.Children.Add(right.View);Grid.SetColumn(panes,1);body.Children.Add(panes);Grid.SetRow(body,1);root.Children.Add(body);
        devices.DoubleTapped+=async(_,_)=>{if(devices.SelectedItem is string h)await NavigatePane(active,(pane,ct)=>pane.Connect(h,null,ct));};favorites.DoubleTapped+=async(_,_)=>{if(favorites.SelectedItem is Favorite f)await NavigatePane(active,(pane,ct)=>pane.Connect(f.Host,f.Path,ct));};
        lower=new Grid{ColumnDefinitions=new ColumnDefinitions("2*,*"),ColumnSpacing=8};
        drawerSplitter=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext,Background=Chrome.Line,IsVisible=false};Grid.SetRow(drawerSplitter,2);root.Children.Add(drawerSplitter);
        shell=new Grid{RowDefinitions=new RowDefinitions("30,*"),RowSpacing=4};
        var terminalScroll=Chrome.TabStrip(terminalTabs,Chrome.IconButton("plus","Open terminal in active folder",()=>OpenTerminal(active)));
        var syncMenu=Chrome.MenuWithIcon("sync","Directory synchronization",Chrome.Item("Toggle terminal → browser",()=>{followDirectory.IsChecked=followDirectory.IsChecked!=true;return Task.CompletedTask;}),Chrome.Item("Toggle browser → terminal (Bash 5.1+)",()=>{followBrowser.IsChecked=followBrowser.IsChecked!=true;return Task.CompletedTask;}));
        void SyncLabel(){var enabled=followDirectory.IsChecked==true||followBrowser.IsChecked==true;syncMenu.Opacity=enabled?1:.65;syncMenu.Background=enabled?Design.Selection:Brushes.Transparent;ToolTip.SetTip(syncMenu,$"Terminal to files: {(followDirectory.IsChecked==true?"on":"off")} · Files to terminal: {(followBrowser.IsChecked==true?"on":"off")}. Enable browser following before opening a managed Bash terminal.");}followDirectory.IsCheckedChanged+=(_,_)=>SyncLabel();followBrowser.IsCheckedChanged+=(_,_)=>SyncLabel();SyncLabel();
        var terminalTools=Chrome.Row(syncMenu,Chrome.IconButton("link","Open external terminal",()=>OpenExternalTerminal(active)),Chrome.Menu("Terminal options",Chrome.Item("Browse terminal folder",BrowseTerminalFolder,"folder"),Chrome.Item("Copy cd command",CopyDirectoryCommand,"copy"),Chrome.Item("Synchronize terminal to current folder",FocusFolderTerminal,"folder"),Chrome.Item("Close selected terminal session",()=>selectedTerminal==null?Task.CompletedTask:RequestCloseTerminal(selectedTerminal),"close")),Chrome.IconButton("collapse","Hide terminal panel (keep sessions)",()=>{terminalShown=false;UpdateDrawer();return Task.CompletedTask;}));
        shell.Children.Add(Chrome.PanelHeader(terminalScroll,terminalTools));terminalHint.HorizontalAlignment=HorizontalAlignment.Center;terminalHint.VerticalAlignment=VerticalAlignment.Center;terminalViews.Children.Add(terminalHint);var terminalBorder=new Border{Classes={"terminal-surface"},CornerRadius=new CornerRadius(8),ClipToBounds=true,Background=Design.TerminalBackground,Padding=new Thickness(8),Child=terminalViews};terminalHint.Foreground=Design.TerminalForeground;Grid.SetRow(terminalBorder,1);shell.Children.Add(terminalBorder);lower.Children.Add(shell);
        var activeRows=new ObservableCollection<TransferRow>();var historyRows=new ObservableCollection<TransferRow>();var tracked=new HashSet<TransferRow>();
        void ConfigureJobs(ListBox box,ObservableCollection<TransferRow> rows){box.Background=Brushes.Transparent;box.BorderThickness=new Thickness(0);box.Padding=new Thickness(0);box.ItemsSource=rows;box.ItemTemplate=new FuncDataTemplate<TransferRow>((row,_)=>row==null?new TextBlock():TransferRow.Card(row),false);box.ItemContainerTheme=Design.PassiveRowTheme();}
        ConfigureJobs(jobs,activeRows);ConfigureJobs(historyJobs,historyRows);
        queue=new Grid{RowDefinitions=new RowDefinitions("Auto,*"),RowSpacing=7};var qTitle=new TextBlock{Text="Transfers",FontSize=15,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center};var qCount=new TextBlock{Classes={"muted"},FontSize=11,VerticalAlignment=VerticalAlignment.Center};
        var qTools=Chrome.Row(Chrome.IconButton("history","Recover transfers…",RecoverTransfers),Chrome.Menu("Transfer actions",Chrome.Item("Cancel all transfers",()=>{CancelTransfers();return Task.CompletedTask;},"stop"),Chrome.Item("Clear history",()=>{if(!transferPump&&busy==null)jobLines.Clear();return Task.CompletedTask;},"trash")),Chrome.IconButton("collapse","Hide transfers",()=>{queueShown=false;UpdateDrawer();return Task.CompletedTask;}));queue.Children.Add(Chrome.PanelHeader(Chrome.Row(qTitle,qCount),qTools));
        var sections=new Grid{RowDefinitions=new RowDefinitions("Auto,*,Auto,*"),RowSpacing=5};var activeHeading=Chrome.Section("ACTIVE");var historyHeading=Chrome.Section("HISTORY");sections.Children.Add(activeHeading);Grid.SetRow(jobs,1);sections.Children.Add(jobs);Grid.SetRow(historyHeading,2);sections.Children.Add(historyHeading);Grid.SetRow(historyJobs,3);sections.Children.Add(historyJobs);var noJobs=new TextBlock{Text="No transfers yet",Classes={"muted"},HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};Grid.SetRowSpan(noJobs,4);sections.Children.Add(noJobs);Grid.SetRow(sections,1);queue.Children.Add(sections);
        void UpdateSections(){InteractionPolicy.Update(activeRows,jobLines.Where(x=>x.CanCancel).ToArray());InteractionPolicy.Update(historyRows,jobLines.Where(x=>!x.CanCancel).Reverse().ToArray());activeHeading.IsVisible=jobs.IsVisible=activeRows.Count>0;historyHeading.IsVisible=historyJobs.IsVisible=historyRows.Count>0;sections.RowDefinitions[1].Height=activeRows.Count>0?new GridLength(historyRows.Count>0?1.4:1,GridUnitType.Star):new GridLength(0);sections.RowDefinitions[3].Height=historyRows.Count>0?new GridLength(1,GridUnitType.Star):new GridLength(0);qCount.Text=$"· {activeRows.Count} active · {historyRows.Count} finished";noJobs.IsVisible=jobLines.Count==0;}
        void JobChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e){if(e.PropertyName==nameof(TransferRow.CanCancel)&&sender is TransferRow row&&activeRows.Contains(row)!=row.CanCancel)UpdateSections();}
        jobLines.CollectionChanged+=(_,_)=>{foreach(var old in tracked.Where(x=>!jobLines.Contains(x)).ToArray()){old.PropertyChanged-=JobChanged;tracked.Remove(old);}foreach(var row in jobLines)if(tracked.Add(row))row.PropertyChanged+=JobChanged;UpdateSections();};UpdateSections();
        queueSurface=Design.Surface(queue,new Thickness(12,8));Grid.SetColumn(queueSurface,1);lower.Children.Add(queueSurface);Grid.SetRow(lower,3);root.Children.Add(lower);
        var footer=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto,Auto"),ColumnSpacing=8,Height=24,VerticalAlignment=VerticalAlignment.Center};progress.VerticalAlignment=VerticalAlignment.Center;cancel.VerticalAlignment=VerticalAlignment.Center;status.FontSize=11;status.VerticalAlignment=VerticalAlignment.Center;var footerStatus=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*"),ColumnSpacing=0,VerticalAlignment=VerticalAlignment.Center};activeLabel.IsVisible=false;footerStatus.Children.Add(activeLabel);Grid.SetColumn(status,1);footerStatus.Children.Add(status);footer.Children.Add(footerStatus);Grid.SetColumn(progress,1);footer.Children.Add(progress);Chrome.SetIcon(cancel,"stop","Cancel all running operations");cancel.Width=26;cancel.Height=22;cancel.MinWidth=0;cancel.MinHeight=0;cancel.Padding=new Thickness(0);cancel.Background=Brushes.Transparent;cancel.BorderThickness=new Thickness(0);cancel.HorizontalContentAlignment=HorizontalAlignment.Center;cancel.VerticalContentAlignment=VerticalAlignment.Center;Grid.SetColumn(cancel,2);footer.Children.Add(cancel);var statusBar=Chrome.Footer(footer);Grid.SetRow(statusBar,4);root.Children.Add(statusBar);Content=root;UpdateSidebar();UpdateDrawer();
        AddHandler(InputElement.PointerPressedEvent,(_,e)=>{if(e.Source is Visual source){left.DismissPathEditorOutside(source);right.DismissPathEditorOutside(source);}},Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var statusTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};string? transientStatus=null;
        status.PropertyChanged+=(_,e)=>{if(e.Property!=TextBlock.TextProperty)return;statusTimer.Stop();var message=status.Text;if(message=="Transfer cancelled"||message=="Transfer batch finished"||message=="Transfer(s) cancelled"||message=="Ready"){transientStatus=message;statusTimer.Start();}};
        statusTimer.Tick+=(_,_)=>{if(transferPump||busy!=null)return;statusTimer.Stop();if(status.Text==transientStatus)status.Text="";};Closed+=(_,_)=>statusTimer.Stop();
        cancel.Click+=(_,_)=>{if(transferPump)CancelTransfers();busy?.Cancel();};
        KeyDown+=async(_,e)=>{if(e.Source is TextBox||(e.Source is Visual v&&(v==terminalViews||v.GetVisualAncestors().Contains(terminalViews))))return;bool mod=e.KeyModifiers.HasFlag(KeyModifiers.Control)||e.KeyModifiers.HasFlag(KeyModifiers.Meta);if(mod&&e.Key==Key.C){Remember(active);e.Handled=true;}else if(mod&&e.Key==Key.V){e.Handled=true;await Paste(active);}else if(mod&&e.Key==Key.L){e.Handled=true;active.FocusPath();}else if(mod&&e.Key==Key.F){e.Handled=true;active.FocusFilter();}else if(mod&&e.Key==Key.T){e.Handled=true;await OpenTerminal(active);}else if(e.Key==Key.F2){e.Handled=true;await Rename(active);}else if(e.Key==Key.F5){e.Handled=true;await RefreshPane(active);}else if(e.Key==Key.Space&&e.Source is Visual focus&&active.IsFileVisual(focus)){e.Handled=true;await QuickLook(active);}else if(e.Key==Key.Delete){e.Handled=true;await Delete(active);}};
        ApplyTheme();ReloadDevices();Opened+=async(_,_)=>{
            if(smokeRoot!=null&&smokeExit!=null){await RunNativeSmoke(smokeRoot,smokeExit);return;}
            await Task.WhenAll(NavigatePane(left,(pane,ct)=>pane.Initialize(ct)),NavigatePane(right,(pane,ct)=>pane.Initialize(ct)));SetActive(right);
        };
        Closing+=(_,e)=>{if(busy!=null||transferPump||left.IsNavigating||right.IsNavigating){e.Cancel=true;busy?.Cancel();left.CancelNavigation();right.CancelNavigation();CancelTransfers();status.Text="Cancelling; close again after operations finish.";return;}if(smokeRoot==null){settings.WindowWidth=Width;settings.WindowHeight=Height;settings.SidebarVisible=sidebarShown;settings.DrawerHeight=lower.IsVisible?lower.Bounds.Height:drawerHeight;SaveSettings();}};
        followDirectory.IsCheckedChanged+=(_,_)=>{observedTerminal=null;observedDirectory=null;followPane=followDirectory.IsChecked==true?(browserFollowPane??active):null;followDirectory.Content=followPane==null?"Follow terminal folder":ReferenceEquals(followPane,left)?"Follow terminal → Left":"Follow terminal → Right";};
        ToolTip.SetTip(followDirectory,"Pin directory following to the currently active file pane. Requires OSC 7 from the selected terminal; never switches hosts automatically.");
        followBrowser.IsCheckedChanged+=(_,_)=>{
            browserFollowPane=followBrowser.IsChecked==true?(followPane??active):null;
            if(browserFollowPane!=null){browserFollow.Enable(browserFollowPane.Fs.Label);followBrowser.Content=ReferenceEquals(browserFollowPane,left)?"Follow browser ← Left":"Follow browser ← Right";}
            else{browserFollow.Disable();followBrowser.Content="Follow browser folder";}
        };
        ToolTip.SetTip(followBrowser,"Opt in to same-session synchronization on remote Bash 5.1+ (session-only prompt integration). Busy or unsupported shells use safe session routing. Never types into the terminal. Enable before opening a terminal. Stops at 12 tabs or a host change.");
        directoryTimer.Tick+=async(_,_)=>await SyncDirectories();directoryTimer.Start();
        Closed+=async(_,_)=>{directoryTimer.Stop();left.StopPreviews();right.StopPreviews();foreach(var t in terminals.ToArray())try{t.View.Kill();}catch{}await left.Fs.DisposeAsync();await right.Fs.DisposeAsync();await OpenSsh.CloseMasters();};
    }
    void UpdateSidebar(){sidebar.IsVisible=sidebarShown;body.ColumnDefinitions[0].Width=new GridLength(sidebarShown?224:0);body.ColumnSpacing=sidebarShown?8:0;}
    void UpdateDrawer(){
        bool wasVisible=lower.IsVisible&&root.RowDefinitions[3].Height.Value>0;
        if(wasVisible&&lower.Bounds.Height>100)drawerHeight=lower.Bounds.Height;
        shell.IsVisible=terminalShown;queue.IsVisible=queueShown;queueSurface.IsVisible=queueShown;lower.IsVisible=terminalShown||queueShown;drawerSplitter.IsVisible=lower.IsVisible;
        lower.ColumnDefinitions[0].Width=new GridLength(terminalShown?2:0,terminalShown?GridUnitType.Star:GridUnitType.Pixel);
        lower.ColumnDefinitions[1].Width=new GridLength(queueShown?1:0,queueShown?GridUnitType.Star:GridUnitType.Pixel);
        lower.ColumnSpacing=terminalShown&&queueShown?8:0;
        root.RowDefinitions[2].Height=new GridLength(lower.IsVisible?5:0);root.RowDefinitions[3].Height=new GridLength(lower.IsVisible?Math.Clamp(drawerHeight,140,Math.Max(140,Bounds.Height-260)):0);
    }
    async Task ToggleTerminal(){if(terminalShown){terminalShown=false;UpdateDrawer();return;}if(terminals.Count==0){await OpenTerminal(active);return;}terminalShown=true;UpdateDrawer();selectedTerminal?.Focus();}
    async Task SettingsDialog(){
        if(busy!=null)return;
        var general=new StackPanel{Spacing=8};var transfers=new StackPanel{Spacing=8};var advanced=new StackPanel{Spacing=8};var discovery=new StackPanel{Spacing=8};var terminalSettings=new StackPanel{Spacing=8};var shortcuts=new StackPanel{Spacing=8};
        void Heading(StackPanel panel,string title,string description){panel.Children.Add(new TextBlock{Text=title,FontSize=20,FontWeight=FontWeight.SemiBold});panel.Children.Add(new TextBlock{Text=description,Classes={"muted"},TextWrapping=TextWrapping.Wrap,FontSize=12});panel.Children.Add(Chrome.Rule());}
        void Toggle(StackPanel panel,string label,string description,bool value,Action<bool> change){var c=new ToggleSwitch{IsChecked=value,OnContent="",OffContent="",HorizontalAlignment=HorizontalAlignment.Right};c.IsCheckedChanged+=(_,_)=>{change(c.IsChecked==true);SaveSettings();};var copy=new StackPanel{Spacing=3,Children={new TextBlock{Text=label,FontWeight=FontWeight.Medium,TextWrapping=TextWrapping.Wrap},new TextBlock{Text=description,Classes={"muted"},FontSize=12,TextWrapping=TextWrapping.Wrap}}};var row=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=16};row.Children.Add(copy);Grid.SetColumn(c,1);row.Children.Add(c);panel.Children.Add(row);panel.Children.Add(Chrome.Rule());}
        Heading(general,"Appearance","Personalize your workspace and file previews.");
        var themeCards=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*,*"),ColumnSpacing=8};var themeButtons=new List<Button>();
        general.Children.Add(Chrome.Section("COLOR THEME"));general.Children.Add(themeCards);
        for(int i=0;i<3;i++){var name=new[]{"Light","Dark","System"}[i];var card=Design.ThemeCard(name);Grid.SetColumn(card,i);themeCards.Children.Add(card);themeButtons.Add(card);}
        void MarkTheme(){foreach(var b in themeButtons)b.BorderBrush=(string?)b.Tag==settings.Theme?Design.Accent:Design.Line;}
        MarkTheme();general.Children.Add(Chrome.Section("FILE BROWSER"));
        Toggle(general,"Show hidden files","Include dotfiles and hidden folders in both panes.",settings.ShowHidden,v=>{settings.ShowHidden=v;left.Render();right.Render();});
        Toggle(general,"Media previews","Load image and video thumbnails in the background.",settings.EnableThumbnails,v=>{settings.EnableThumbnails=v;left.Render();right.Render();});
        Heading(transfers,"Transfers","Control verification and file-copy behavior.");
        Toggle(transfers,"Verify completed transfers","Compare SHA-256 hashes. Recovered transfers are always verified.",settings.VerifyTransfers,v=>settings.VerifyTransfers=v);
        Toggle(transfers,"Preserve file metadata","Keep supported POSIX permissions and modification dates.",settings.PreserveMetadata,v=>settings.PreserveMetadata=v);
        transfers.Children.Add(new TextBlock{Text="Parallel transfers",FontWeight=FontWeight.Medium});var parallel=new ComboBox{ItemsSource=new[]{1,2,3,4},SelectedItem=Math.Clamp(settings.ParallelTransfers,1,4)};parallel.SelectionChanged+=(_,_)=>{settings.ParallelTransfers=parallel.SelectedItem is int n?n:2;SaveSettings();};transfers.Children.Add(parallel);
        Heading(advanced,"Storage","Manage local preview storage.");Heading(discovery,"Discovery","Manage SSH discovery endpoints.");
        Heading(terminalSettings,"Terminal","Directory synchronization and terminal behavior.");
        terminalSettings.Children.Add(new TextBlock{Text="Same-session directory changes are supported for opt-in Bash 5.1+. Windows terminals use PowerShell; other shells use session routing.",TextWrapping=TextWrapping.Wrap,Classes={"muted"}});
        Heading(shortcuts,"Shortcuts","Keyboard shortcuts for the active workspace.");
        foreach(var line in new[]{"Ctrl / Cmd + L   Edit path","Ctrl / Cmd + F   Filter folder","Ctrl / Cmd + T   Open terminal","Ctrl / Cmd + C / V   Copy / paste","Space   Quick Look","← / →   Navigate Quick Look","F2   Rename","F5   Refresh"})shortcuts.Children.Add(new TextBlock{Text=line});
        var settingsBody=new Grid{ColumnDefinitions=new ColumnDefinitions("176,*"),ColumnSpacing=12};
        var nav=new ListBox{ItemsSource=new[]{"Appearance","Transfers","Storage","Discovery","Terminal","Shortcuts"},SelectedIndex=0};nav.Classes.Add("compact-files");nav.Classes.Add("sidebar-items");nav.Background=Brushes.Transparent;nav.BorderThickness=new Thickness(0);
        nav.ItemTemplate=new FuncDataTemplate<string>((name,_)=>Chrome.Label(name??"",name switch{"Transfers"=>"transfer","Appearance"=>"settings","Discovery"=>"discover","Terminal"=>"terminal","Shortcuts"=>"list",_=>"server"}),false);var side=Design.Inset(nav);side.Padding=new Thickness(8);settingsBody.Children.Add(side);
        var pages=new ContentControl{Content=general};var content=new ScrollViewer{Content=new Border{Padding=new Thickness(10,4),Child=pages},VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};Grid.SetColumn(content,1);settingsBody.Children.Add(content);
        nav.SelectionChanged+=(_,_)=>pages.Content=nav.SelectedIndex switch{1=>transfers,2=>advanced,3=>discovery,4=>terminalSettings,5=>shortcuts,_=>general};
        var shell=new Grid{RowDefinitions=new RowDefinitions("*,Auto"),RowSpacing=12};shell.Children.Add(settingsBody);
        var w=new Window{Title="Settings",Width=700,Height=480,MinWidth=590,MinHeight=390,CanResize=true,RequestedThemeVariant=RequestedThemeVariant,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=Design.Surface(shell,new Thickness(16))};
        foreach(var b in themeButtons)b.Click+=(_,_)=>{settings.Theme=(string)b.Tag!;ApplyTheme();w.RequestedThemeVariant=RequestedThemeVariant;SaveSettings();MarkTheme();};
        advanced.Children.Add(Button("Preview cache…",()=>{w.Close("cache");return Task.CompletedTask;}));discovery.Children.Add(Button("Discovery ports…",()=>{w.Close("ports");return Task.CompletedTask;}));
        var footer=Chrome.Row(new TextBlock{Text="Changes are saved automatically",Classes={"muted"},FontSize=12,VerticalAlignment=VerticalAlignment.Center});footer.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetRow(footer,1);shell.Children.Add(footer);
        var result=await w.ShowDialog<string?>(this);if(result=="cache")await CacheSettings();else if(result=="ports")await EditPorts();
    }
    async Task ChooseDrive(Pane p){
        if(p.Fs is not SftpFileSystem fs||!TerminalLauncher.IsWindowsPath(p.Path)){await Message("Windows drives","Available when browsing a Windows SFTP drive.");return;}
        string[] drives;try{using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(20));drives=await fs.WindowsDrives(ct.Token);}catch(Exception ex){await Message("Drive discovery failed",ex.Message);return;}
        if(drives.Length==0){await Message("Windows drives","No ready drives were reported.");return;}
        var panel=new StackPanel{Spacing=4};var w=Dialog("Choose drive",panel);foreach(var drive in drives){var b=Design.Secondary(drive.Trim('/'));b.HorizontalAlignment=HorizontalAlignment.Stretch;b.Click+=(_,_)=>w.Close(drive);panel.Children.Add(b);}var choice=await w.ShowDialog<string?>(this);if(choice!=null&&ReferenceEquals(fs,p.Fs))await NavigatePane(p,(_,ct)=>p.Navigate(choice,ct));
    }
    async Task ChooseHost(Pane p){SetActive(p);var hosts=new[]{HostSettings.Local}.Concat(OpenSsh.Hosts()).Concat(settings.Hosts).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();var list=new ListBox{ItemsSource=hosts,SelectedItem=p.Fs.Label,MaxHeight=220};list.ItemTemplate=new FuncDataTemplate<string>((h,_)=>{var label=Chrome.Label(settings.DisplayName(h??""),h==HostSettings.Local?"computer":"server");ToolTip.SetTip(label,h??"");return label;},false);var input=new TextBox{Watermark="SSH alias, user@host or ssh://user@host:port"};var panel=new StackPanel{Spacing=10,Children={Chrome.Section("SAVED DEVICES"),list,Chrome.Section("OR ENTER A HOST"),input}};var dialog=Dialog("Connect to device",panel);string? Host()=>!string.IsNullOrWhiteSpace(input.Text)?input.Text.Trim():list.SelectedItem as string;panel.Children.Add(Button("Connect",()=>{dialog.Close(Host());return Task.CompletedTask;}));list.DoubleTapped+=(_,_)=>dialog.Close(list.SelectedItem as string);input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)dialog.Close(Host());};var h=await dialog.ShowDialog<string?>(this);if(!string.IsNullOrWhiteSpace(h))await NavigatePane(p,(pane,ct)=>pane.Connect(h,null,ct));}
    // Actual native Window startup and both real file panes, using only a private fixture.
    async Task RunNativeSmoke(string root,Action<int> exit){
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(100));var ct=timeout.Token;
            directoryTimer.Stop();
            var folder=System.IO.Path.Combine(root,"files");var child=System.IO.Path.Combine(folder,"child");
            Directory.CreateDirectory(child);folder=await new LocalFileSystem().Canonical(folder,ct);child=System.IO.Path.Combine(folder,"child");File.WriteAllText(System.IO.Path.Combine(child,"inside.txt"),"fixture");
            for(int i=0;i<512;i++)File.WriteAllText(System.IO.Path.Combine(folder,$"file-{i:D4}.txt"),"fixture");
            await left.Connect(HostSettings.Local,folder,ct);await right.Connect(HostSettings.Local,folder,ct);
            if(left.DisplayedCount!=513||right.DisplayedCount!=513)throw new IOException("Native file panes did not list the fixture.");
            for(int attempt=0;attempt<50&&right.RealizedGridTiles==0;attempt++){await Task.Delay(100,ct);UpdateLayout();}
            if(right.RealizedGridTiles<=0||right.RealizedGridTiles>=513)throw new IOException("Native grid did not realize a bounded set of visible cards.");
            await left.Navigate(child,ct);if(left.DisplayedCount!=1||right.DisplayedCount!=513)throw new IOException("Native pane navigation is not independent.");
            await right.Navigate(child,ct);
            for(int attempt=0;attempt<50;attempt++){await Task.Delay(100,ct);UpdateLayout();if(right.RealizedGridTiles==1)break;}
            if(right.DisplayedCount!=1||right.RealizedGridTiles!=1)throw new IOException("Native grid did not replace the previous folder.");
            Console.WriteLine("PASS: native application window, independent panes, bounded real grid and folder navigation");
            var pendingNavigation=NavigatePane(left,async (pane,token)=>{await Task.Delay(5000,token);await pane.Navigate(folder,token);});
            if(!left.IsNavigating||!left.View.IsEnabled||!right.View.IsEnabled||!sidebar.IsEnabled||!actions.IsEnabled||left.Path!=child)throw new IOException("Pending navigation disabled workspace or cleared current folder.");
            await NavigatePane(right,(pane,token)=>pane.Navigate(folder,token));
            await NavigatePane(left,(pane,token)=>pane.Navigate(child,token));await pendingNavigation;
            if(left.IsNavigating||right.IsNavigating||left.Path!=child||right.Path!=folder)throw new IOException("Independent navigation or superseding cancellation failed.");
            Console.WriteLine("PASS: native independent navigation stays enabled and supersedes stale requests");
            var held=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var foreground=Do(async token=>{await held.Task.WaitAsync(token);});
            try{if(!left.View.IsEnabled||!right.View.IsEnabled||!sidebar.IsEnabled||!actions.IsEnabled)throw new IOException("Exclusive writer disabled the workspace.");await NavigatePane(right,(pane,token)=>pane.Navigate(child,token));if(right.Path!=child)throw new IOException("Exclusive writer blocked navigation.");}
            finally{held.TrySetResult(true);await foreground;}
            Console.WriteLine("PASS: native serialized file operation leaves navigation enabled");
            await right.Navigate(child,ct);
            if(left.BreadcrumbControls==0||left.EditingPath||left.FilterVisible)throw new IOException("Native breadcrumb or collapsed search not initialized.");
            left.FocusPath();if(!left.EditingPath)throw new IOException("Absolute path editing did not open.");left.FocusFilter();if(left.EditingPath)throw new IOException("Path edit did not close on focus loss.");left.FocusPath();
            await left.Navigate(folder,ct);if(left.EditingPath||left.BreadcrumbControls==0||left.DisplayedCount!=513)throw new IOException("Path editor did not return to breadcrumb.");
            left.FocusFilter();if(!left.FilterVisible)throw new IOException("Search did not reveal its field.");
            Console.WriteLine("PASS: native breadcrumb, absolute path editing and collapsed filter");
            if(lower.IsVisible||terminalShown||queueShown)throw new IOException("Drawers must be collapsed at startup.");
            sidebarShown=false;UpdateSidebar();UpdateLayout();if(sidebar.IsVisible||body.ColumnDefinitions[0].Width.Value!=0)throw new IOException("Sidebar did not collapse.");
            sidebarShown=true;UpdateSidebar();queueShown=true;UpdateDrawer();UpdateLayout();if(!queue.IsVisible||shell.IsVisible||!lower.IsVisible)throw new IOException("Transfer-only drawer layout failed.");
            terminalShown=true;UpdateDrawer();UpdateLayout();if(!shell.IsVisible||!queue.IsVisible)throw new IOException("Combined drawer layout failed.");
            terminalShown=false;queueShown=false;UpdateDrawer();UpdateLayout();if(lower.IsVisible||this.root.RowDefinitions[3].Height.Value!=0)throw new IOException("Drawer did not collapse.");
            Console.WriteLine("PASS: native sidebar and independent workspace drawers");
            var beforeRowTest=left.Path;await left.TestListRowGap(ct);await left.Navigate(beforeRowTest,ct);Console.WriteLine("PASS: native list row selects and opens across its full width");
            await right.TestThumbnailSlider(ct);Console.WriteLine("PASS: native thumbnail slider updates and persists independent size");
            await left.TestWorkspaceTabs(ct);Console.WriteLine("PASS: native workspace tab close preserves other tabs and last tab");
            UpdateLayout();var toolbar=this.root.Children.OfType<Grid>().Single(x=>x.Name=="WorkspaceToolbar");var centerPoint=actions.TranslatePoint(default,toolbar);if(!centerPoint.HasValue||Math.Abs(centerPoint.Value.X+actions.Bounds.Width/2-toolbar.Bounds.Width/2)>1||Math.Abs(centerPoint.Value.Y+actions.Bounds.Height/2-toolbar.Bounds.Height/2)>1)throw new IOException("Toolbar action group is not centered.");Console.WriteLine("PASS: native workspace toolbar action group centered");
            // Refresh the actual realized grid without resetting its source.
            await right.Navigate(folder,ct);UpdateLayout();await Task.Delay(100,ct);UpdateLayout();
            var beforeRefresh=right.GridTilesCreated;await right.Refresh(ct);UpdateLayout();
            if(right.GridTilesCreated!=beforeRefresh)throw new IOException("Unchanged refresh recreated native grid cards.");
            Console.WriteLine("PASS: native unchanged refresh preserves realized grid cards");
            // Use the same native grid and actual history methods, with a private fixture.
            await right.Navigate(folder,ct);UpdateLayout();await Task.Delay(80,ct);
            var expectedScroll=right.ScrollForSmoke(300);UpdateLayout();await Task.Delay(80,ct);
            expectedScroll=right.ScrollForSmoke();if(expectedScroll<=0)throw new IOException("Navigation fixture could not scroll.");
            await right.Navigate(child,ct);await Task.Delay(80,ct);await right.BackForSmoke(ct);await Task.Delay(120,ct);UpdateLayout();
            if(Math.Abs(right.ScrollForSmoke()-expectedScroll)>2||!right.Selected.Any(e=>e.Path==child))throw new IOException("Back navigation did not restore scroll and parent-child selection.");
            await right.ForwardForSmoke(ct);await Task.Delay(80,ct);if(right.Path!=child)throw new IOException("Forward navigation failed.");
            await right.Navigate(folder,ct);await Task.Delay(100,ct);if(Math.Abs(right.ScrollForSmoke()-expectedScroll)>2)throw new IOException("Up navigation did not restore scroll.");
            Console.WriteLine("PASS: native back forward and parent navigation preserve scroll state");
            await QuickLook(right,right.PreviewEntries[0],true);Console.WriteLine("PASS: native Quick Look displays and navigates preview files");

            // Use only private local fixtures: enqueue two batches, then navigate away.
            var fixture=await left.Fs.List(folder,ct);var one=fixture.Single(e=>e.Name=="file-0000.txt");var two=fixture.Single(e=>e.Name=="file-0001.txt");
            await right.Navigate(child,ct);
            await EnqueueTransfer(new ClipboardSelection(HostSettings.Local,[one]),HostSettings.Local,child);
            await EnqueueTransfer(new ClipboardSelection(HostSettings.Local,[two]),HostSettings.Local,child);
            if(!left.View.IsEnabled||!right.View.IsEnabled||!sidebar.IsEnabled)throw new IOException("Background transfer disabled workspace.");
            await NavigatePane(right,(pane,token)=>pane.Navigate(folder,token));
            while(transferPump)await Task.Delay(40,ct);
            if(right.Path!=folder||!File.Exists(System.IO.Path.Combine(child,one.Name))||!File.Exists(System.IO.Path.Combine(child,two.Name))||jobLines.Count!=2||jobLines.Any(r=>!r.Finished))throw new IOException($"Background queue: expected={folder}, actual={right.Path}, firstExists={File.Exists(System.IO.Path.Combine(child,one.Name))}, secondExists={File.Exists(System.IO.Path.Combine(child,two.Name))}, jobs={string.Join("; ",jobLines.Select(r=>r.Text+" "+r.Error))}");
            queueShown=false;UpdateDrawer();
            Console.WriteLine("PASS: native background queue preserves navigation and captured destinations");
            var host=Environment.GetEnvironmentVariable("REMOTE_EXPLORER_NATIVE_TEST_HOST");
            if(!string.IsNullOrWhiteSpace(host))await RunNativeTerminalSmoke(host,ct);
            else Console.WriteLine("SKIP: native same-session terminal test (no test host supplied)");
            exit(0);
        }catch(Exception ex){Console.Error.WriteLine("FAIL: native application smoke: "+ex);exit(1);}
    }
    async Task RunNativeTerminalSmoke(string host,CancellationToken ct){
        var probe=new ManagedShell(host);
        if(!await probe.SupportsAsync(ct)){Console.WriteLine("SKIP: native same-session terminal test (remote login shell is not Bash 5.1+)");return;}
        await using var remote=await SftpFileSystem.Connect(host,ct);
        var home=await remote.Home(ct);var name="remote-explorer-native-test-"+Guid.NewGuid().ToString("N");var folder=remote.Join(home,name);var child=remote.Join(folder,"child");
        await remote.Mkdir(folder,ct);
        try{
            await remote.Mkdir(child,ct);await right.Connect(host,folder,ct);SetActive(right);
            followBrowser.IsChecked=true;followDirectory.IsChecked=true;
            await OpenTerminal(right,false);
            var view=selectedTerminal??throw new IOException("Native terminal not created.");
            if(!managedTerminals.TryGetValue(view,out var session))throw new IOException("Managed terminal not created.");
            async Task WaitDirectory(string path){
                for(int i=0;i<100;i++){
                    ct.ThrowIfCancellationRequested();UpdateLayout();
                    if(TerminalLauncher.MatchesFolder(host,path,host,view.CurrentDirectory,exitedTerminals.Contains(view)))return;
                    await Task.Delay(100,ct);
                }
                throw new IOException("Native terminal did not report directory: "+path);
            }
            await WaitDirectory(folder);await SyncDirectories();
            // Ensure the file pane, rather than the terminal, has keyboard focus.
            right.View.Focusable=true;right.View.Focus();
            await right.Navigate(child,ct);await SyncDirectories();await WaitDirectory(child);
            if(!ReferenceEquals(view,selectedTerminal)||terminals.Count!=1||right.Path!=child)throw new IOException("Browser created another terminal rather than synchronizing the existing shell.");
            await SyncDirectories();
            if(await session.RequestAsync(folder,ct)!="applied")throw new IOException("Native terminal reverse-sync setup failed.");
            await WaitDirectory(folder);await SyncDirectories();
            if(right.Path!=folder||!ReferenceEquals(view,selectedTerminal)||terminals.Count!=1)throw new IOException("Terminal-to-browser directory synchronization failed.");
            terminalShown=false;UpdateDrawer();UpdateLayout();await Task.Delay(150,ct);
            terminalShown=true;UpdateDrawer();UpdateLayout();await WaitDirectory(folder);
            if(!ReferenceEquals(view,selectedTerminal)||terminals.Count!=1||exitedTerminals.Contains(view))throw new IOException("Hiding terminal drawer lost its session.");
            Console.WriteLine("PASS: native terminal drawer preserves selected session");
            Console.WriteLine("PASS: packaged native terminal same-session bidirectional directory synchronization");
            await OpenTerminal(right,false);var other=selectedTerminal;if(other==null||ReferenceEquals(other,view)||terminals.Count!=2)throw new IOException("Second terminal tab was not created.");
            for(int i=0;i<100&&!TerminalLauncher.MatchesFolder(host,folder,host,other.CurrentDirectory,exitedTerminals.Contains(other));i++){UpdateLayout();await Task.Delay(100,ct);}if(!TerminalLauncher.MatchesFolder(host,folder,host,other.CurrentDirectory,exitedTerminals.Contains(other)))throw new IOException("Second terminal tab did not start.");
            SelectTerminal(view,false);CloseTerminal(other);if(!ReferenceEquals(selectedTerminal,view)||terminals.Count!=1||exitedTerminals.Contains(view))throw new IOException("Closing a background terminal tab changed the selected session.");
            Console.WriteLine("PASS: native individual terminal tab close preserves selected session");
        }finally{
            followBrowser.IsChecked=false;followDirectory.IsChecked=false;
            while(selectedTerminal!=null)CloseTerminal();
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await FileOperations.Delete(remote,(await remote.List(home,cleanup.Token)).Single(e=>e.Name==name),cleanup.Token);
        }
    }
    async Task CacheSettings(){
        try{
            var usage=Thumbnails.Usage();var panel=new StackPanel{Spacing=9};
            panel.Children.Add(new TextBlock{Text=$"Local cache · {Entry.FormatSize(usage.Bytes)} · {usage.Count} thumbnails",TextWrapping=TextWrapping.Wrap});
            panel.Children.Add(new TextBlock{Text=Thumbnails.CachePath,TextWrapping=TextWrapping.Wrap,Opacity=.7});
            panel.Children.Add(new TextBlock{Text="Maximum size (MiB, 1–8192)"});var mib=new TextBox{Text=settings.ThumbnailCacheMiB.ToString()};panel.Children.Add(mib);
            panel.Children.Add(new TextBlock{Text="Retention (days, 1–365)"});var days=new TextBox{Text=settings.ThumbnailCacheDays.ToString()};panel.Children.Add(days);
            var error=new TextBlock{TextWrapping=TextWrapping.Wrap};panel.Children.Add(error);
            var save=new Button{Content="Apply"};var clear=new Button{Content="Clear cache"};var close=new Button{Content="Close"};panel.Children.Add(new WrapPanel{Children={save,clear,close}});var w=Dialog("Preview cache",panel);
            save.Click+=(_,_)=>{if(!int.TryParse(mib.Text,out int m)||m<1||m>8192||!int.TryParse(days.Text,out int d)||d<1||d>365){error.Text="Enter values in the indicated ranges.";return;}settings.ThumbnailCacheMiB=m;settings.ThumbnailCacheDays=d;SaveSettings();Thumbnails.Configure(m,d);w.Close();};
            clear.Click+=(_,_)=>{try{left.StopPreviews();right.StopPreviews();Thumbnails.Clear();error.Text="Cache cleared. Visible previews may be regenerated after closing.";}catch(Exception ex){error.Text=ex.Message;}};
            close.Click+=(_,_)=>w.Close();await w.ShowDialog(this);left.Render();right.Render();
        }catch(Exception ex){await Message("Preview cache",ex.Message);}
    }
    void ApplyTheme(){RequestedThemeVariant=settings.Theme switch{"Dark"=>ThemeVariant.Dark,"Light"=>ThemeVariant.Light,_=>ThemeVariant.Default};}
    void SaveSettings(){try{if(smokeRoot==null)settings.Save();else settings.Save(System.IO.Path.Combine(smokeRoot,"settings.json"));}catch(Exception ex){status.Text="Settings not saved: "+ex.Message;}}
    void ReloadDevices(){devices.ItemsSource=new[]{HostSettings.Local}.Concat(OpenSsh.Hosts()).Concat(settings.Hosts).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();favorites.ItemsSource=settings.Favorites.ToArray();}
    async Task AddHost(){var h=await Prompt("Add SSH host","SSH config alias or user@hostname"," ");if(string.IsNullOrWhiteSpace(h))return;try{h=h.Trim();OpenSsh.ValidateHost(h);if(!settings.Hosts.Contains(h,StringComparer.OrdinalIgnoreCase))settings.Hosts.Add(h);SaveSettings();ReloadDevices();await NavigatePane(active,(pane,ct)=>pane.Connect(h,null,ct));}catch(Exception ex){await Message("Invalid host",ex.Message);}}
    async Task RenameDevice(){if(devices.SelectedItem is not string host)return;var name=await Prompt("Device name","Display name only. Leave empty to restore the SSH address.",settings.DisplayName(host));if(name==null)return;if(name.Length>100||name.Any(char.IsControl)){await Message("Device name","Use at most 100 printable characters.");return;}settings.SetDeviceName(host,name);SaveSettings();ReloadDevices();devices.SelectedItem=host;SetActive(active);}
    Task ForgetHost(){if(devices.SelectedItem is string host&&host!=HostSettings.Local){settings.Hosts.RemoveAll(h=>h.Equals(host,StringComparison.OrdinalIgnoreCase));settings.SetDeviceName(host,null);SaveSettings();ReloadDevices();}return Task.CompletedTask;}
    async Task EditPorts(){var text=await Prompt("Discovery ports","Comma-separated SSH ports (1–65535, maximum 32).",string.Join(", ",settings.DiscoveryPorts));if(text==null)return;var parts=text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);if(parts.Length==0||parts.Length>32||parts.Any(p=>!int.TryParse(p,out var n)||n<1||n>65535)){await Message("Invalid ports","Enter 1–32 valid port numbers separated by commas.");return;}settings.DiscoveryPorts=parts.Select(int.Parse).Distinct().ToList();SaveSettings();}
    async Task Discover(){if(!await Confirm("Discover SSH devices",$"Discover advertised SSH services and probe ports {string.Join(", ",settings.DiscoveryPorts)} on directly attached IPv4 /24 or smaller subnets? No login attempts are made. Use only on a network you are permitted to scan.","Scan"))return;await Do(async ct=>{var found=await HostSettings.Discover(settings.DiscoveryPorts,ct);if(found.Length==0){await Message("Discovery","No SSH endpoints detected. You can still add an alias manually.");return;}var panel=new StackPanel{Spacing=8};panel.Children.Add(new TextBlock{Text="Select an SSH endpoint and enter a username (optional)."});var endpoints=new ListBox{ItemsSource=found,SelectedIndex=0,MaxHeight=240};panel.Children.Add(endpoints);var user=new TextBox{Watermark="Username (blank uses SSH default)"};panel.Children.Add(user);var dialog=Dialog("Discovered devices",panel);panel.Children.Add(Button("Save selected",()=>{dialog.Close(true);return Task.CompletedTask;}));panel.Children.Add(Button("Cancel",()=>{dialog.Close(false);return Task.CompletedTask;}));if(!await dialog.ShowDialog<bool>(this)||endpoints.SelectedItem is not string endpoint)return;var name=user.Text?.Trim();if(!string.IsNullOrEmpty(name)&&(name.Any(char.IsWhiteSpace)||name.Any(char.IsControl)||name.Contains('@')||name.Contains('/')||name.Contains(':')))throw new IOException("Invalid username.");var host=string.IsNullOrEmpty(name)?endpoint:endpoint.StartsWith("ssh://")?"ssh://"+name+"@"+endpoint[6..]:name+"@"+endpoint;OpenSsh.ValidateHost(host);if(!settings.Hosts.Contains(host,StringComparer.OrdinalIgnoreCase))settings.Hosts.Add(host);SaveSettings();ReloadDevices();});}
    Task Bookmark(Pane p){if(p.Path.Length==0)return Task.CompletedTask;var f=new Favorite(p.Fs.Label,p.Path);if(!settings.Favorites.Contains(f)){settings.Favorites.Add(f);SaveSettings();ReloadDevices();}status.Text="Bookmark saved";return Task.CompletedTask;}
    Task RemoveBookmark(){if(favorites.SelectedItem is Favorite f){settings.Favorites.Remove(f);SaveSettings();ReloadDevices();}return Task.CompletedTask;}
    static Button Button(string text,Func<Task> handler){var b=new Button{Content=text};b.Click+=async(_,_)=>await handler();return b;}
    void SetActive(Pane p){active=p;left.Mark(p==left);right.Mark(p==right);activeLabel.Text=$"{(p==left?"Left":"Right")} active";}
    void UpdateCancel(){cancel.IsVisible=cancel.IsEnabled=busy!=null||transferPump;}
    async Task NavigatePane(Pane pane,Func<Pane,CancellationToken,Task> action){
        await pane.RunNavigation(ct=>action(pane,ct));
    }
    async Task Do(Func<CancellationToken,Task> f)
    {
        if(busy!=null){status.Text="Another file operation is running.";return;}using var c=new CancellationTokenSource();busy=c;UpdateCancel();
        if(!transferPump){progress.IsVisible=true;progress.IsIndeterminate=true;bytes=total=lastUpdate=0;clock.Restart();status.Text="Working…";}
        try{await f(c.Token);if(!transferPump&&status.Text?.Contains("transfer(s) cancelled")!=true)status.Text=bytes>0?$"Done · {Entry.FormatSize(bytes)} transferred":"";}
        catch(OperationCanceledException){if(!transferPump)status.Text="Operation cancelled";}
        catch(Exception ex){status.Text=ex.Message;await Message("Operation failed",ex.Message);}
        finally{busy=null;UpdateCancel();if(!transferPump)progress.IsVisible=false;left.RestartPreviews();right.RestartPreviews();SetActive(active);}
    }
    void Bytes(long n){var count=Interlocked.Add(ref bytes,n);var ms=clock.ElapsedMilliseconds;if(ms-Interlocked.Read(ref lastUpdate)<100)return;Interlocked.Exchange(ref lastUpdate,ms);var rate=count/Math.Max(clock.Elapsed.TotalSeconds,.1);var owner=transferBusy??busy;Dispatcher.UIThread.Post(()=>{if(owner==null||!ReferenceEquals(owner,transferBusy??busy))return;progress.IsIndeterminate=total<=0;progress.Value=total<=0?0:Math.Clamp(100d*count/total,0,100);status.Text=$"{Entry.FormatSize(count)} / {Entry.FormatSize(total)} · {Entry.FormatSize((long)rate)}/s";});}
    void CancelTransfers(){foreach(var c in jobCancellation.Values)c.Cancel();transferBusy?.Cancel();}
    // Reservations cover queued and active sources and destination folders. Remote aliases can
    // refer to the same machine, so compare remote paths conservatively across aliases.
    bool MutationAllowed(string host,params string[] paths){
        var requests=pendingTransfers.AsEnumerable();if(currentTransfer is {} running)requests=requests.Prepend(running);
        foreach(var r in requests)foreach(var path in paths){
            if(InteractionPolicy.PathsOverlap(host,path,r.Host,r.Folder)||r.Selection.Entries.Any(e=>InteractionPolicy.PathsOverlap(host,path,r.Selection.Host,e.Path))){status.Text="That path is reserved by an active or queued transfer.";return false;}
        }return true;
    }
    Task RefreshPane(Pane pane)=>string.IsNullOrEmpty(pane.Path)?Task.CompletedTask:NavigatePane(pane,(_,ct)=>pane.Refresh(ct));
    void Remember(Pane p){if(p.Selected.Length==0)return;clipboard=new(p.Fs.Label,p.Selected);status.Text=$"Copied {clipboard.Entries.Length} item(s) to application clipboard";}
    Task Paste(Pane dst)=>clipboard==null?Task.CompletedTask:Transfer(clipboard,dst);
    Task Copy(Pane src,Pane dst)=>src.IsNavigating||dst.IsNavigating||src.Selected.Length==0?Task.CompletedTask:Transfer(new(src.Fs.Label,src.Selected),dst);
    Task Transfer(ClipboardSelection selection,Pane dst)=>dst.IsNavigating?Task.CompletedTask:EnqueueTransfer(selection,dst.Fs.Label,dst.Path);
    Task EnqueueTransfer(ClipboardSelection selection,string host,string folder,QueuedTransferIntent? restored=null){
        if(busy!=null){status.Text="Wait for the current file operation before queuing a new transfer.";return Task.CompletedTask;}if(string.IsNullOrEmpty(folder)||selection.Entries.Length==0)return Task.CompletedTask;
        var intents=new List<QueuedTransferIntent>();var leases=new List<FileStream>();var fresh=new List<Guid>();
        try{
            if(restored!=null&&selection.Entries.Length!=1)throw new IOException("Recover one queued intent at a time.");
            foreach(var entry in selection.Entries){
                var intent=restored??new QueuedTransferIntent(Guid.NewGuid(),selection.Host,entry,host,folder,settings.VerifyTransfers,settings.PreserveMetadata,Math.Clamp(settings.ParallelTransfers,1,4));
                leases.Add(journal.Lock(intent.Id));
                if(restored!=null){if(journal.ReadIntent(intent.Id)!=intent)throw new IOException("Queued transfer changed.");}
                else{journal.SaveIntent(intent);fresh.Add(intent.Id);}
                intents.Add(intent);
            }
        }catch(Exception ex){foreach(var id in fresh)try{journal.RemoveIntent(id);}catch{}foreach(var lease in leases)lease.Dispose();return Message("Transfer queue",ex.Message);}
        var first=jobLines.Count;var request=new TransferRequest(selection,host,folder,first,restored!=null||settings.VerifyTransfers,restored?.PreserveMetadata??settings.PreserveMetadata,restored?.Parallel??Math.Clamp(settings.ParallelTransfers,1,4),intents.ToArray(),leases.ToArray(),restored!=null);
        for(int i=0;i<selection.Entries.Length;i++){
            var entry=selection.Entries[i];int index=first+i;var c=new CancellationTokenSource();jobCancellation[index]=c;
            var row=new TransferRow($"Queued · {entry.Name}"){Title=entry.Name,Route=$"{settings.DisplayName(selection.Host)} → {settings.DisplayName(host)}",CancelAction=()=>{if(jobCancellation.TryGetValue(index,out var token))token.Cancel();},RetryAction=()=>EnqueueTransfer(new ClipboardSelection(selection.Host,[entry]),host,folder)};
            jobLines.Add(row);
        }
        pendingTransfers.Enqueue(request);queueShown=true;UpdateDrawer();
        if(!transferPump){transferPump=true;UpdateCancel();_ = PumpTransfers();}
        return Task.CompletedTask;
    }
    async Task PumpTransfers(){
        try{while(pendingTransfers.TryDequeue(out var request)){
            currentTransfer=request;using var c=new CancellationTokenSource();transferBusy=c;
            bytes=total=lastUpdate=0;clock.Restart();progress.IsVisible=true;progress.IsIndeterminate=true;status.Text="Preparing transfer…";
            try{await RunTransfer(request,c.Token);}
            catch(OperationCanceledException){status.Text="Transfer cancelled";}
            catch(Exception ex){status.Text="Transfer failed: "+ex.Message;for(int i=request.First;i<request.First+request.Selection.Entries.Length;i++)if(jobLines[i].CanCancel&&!jobCancellation[i].IsCancellationRequested){jobLines[i].Error=ex.Message;jobLines[i].Text=$"Failed · {jobLines[i].Name}";}}
            finally{
                for(int i=request.First;i<request.First+request.Selection.Entries.Length;i++){
                    var row=jobLines[i];if(row.CanCancel)row.Text=$"{(jobCancellation[i].IsCancellationRequested||c.IsCancellationRequested?"Cancelled":"Not run")} · {row.Name}";
                    jobCancellation[i].Dispose();jobCancellation.Remove(i);
                    try{journal.RemoveIntent(request.Intents[i-request.First].Id);}catch(Exception ex){status.Text="Queue record cleanup failed: "+ex.Message;}finally{request.Leases[i-request.First].Dispose();}
                }
                transferBusy=null;currentTransfer=null;
                // Never redirect a pane that the user has navigated away from during the copy.
                _ = RefreshChanged(request.Host,request.Folder);
            }
        }}finally{transferPump=false;currentTransfer=null;transferBusy=null;progress.IsVisible=false;UpdateCancel();}
    }
    async Task RunTransfer(TransferRequest request,CancellationToken ct){
        var selection=request.Selection;var first=request.First;var targetPath=request.Folder;
        if(Enumerable.Range(first,selection.Entries.Length).All(i=>jobCancellation[i].IsCancellationRequested))return;
        await using var source=selection.Host==HostSettings.Local?(IFileSystem)new LocalFileSystem():await SftpFileSystem.Connect(selection.Host,ct);
        await using var dest=request.Host==HostSettings.Local?(IFileSystem)new LocalFileSystem():await SftpFileSystem.Connect(request.Host,ct);
        var plan=new List<(CopyNode Node,string Name,int Index,RecoveryJob Record)>();var saved=new List<RecoveryJob>();var started=new System.Collections.Concurrent.ConcurrentDictionary<Guid,byte>();bool dispatching=false;
        var existing=new HashSet<string>((await dest.List(targetPath,ct)).Select(e=>e.Name),dest is LocalFileSystem&&(OperatingSystem.IsWindows()||OperatingSystem.IsMacOS())?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
        var canonicalTarget=await dest.Canonical(targetPath,ct);if(request.Restored&&canonicalTarget!=targetPath)throw new IOException("Queued destination directory changed.");
        try{
            foreach(var (entry,index) in selection.Entries.Select((e,i)=>(e,i))){
                ct.ThrowIfCancellationRequested();var row=jobLines[first+index];var job=jobCancellation[first+index];if(job.IsCancellationRequested){row.Text=$"Cancelled · {entry.Name}";continue;}
                row.Text=$"Preparing · {entry.Name}";
                try{
                    if(selection.Host.Equals(dest.Label,StringComparison.OrdinalIgnoreCase)&&entry.Directory&&!entry.Link){var from=await source.Canonical(entry.Path,ct);var sep=source is LocalFileSystem?System.IO.Path.DirectorySeparatorChar:'/';var cmp=source is LocalFileSystem&&(OperatingSystem.IsWindows()||OperatingSystem.IsMacOS())?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;if(canonicalTarget.Equals(from,cmp)||canonicalTarget.StartsWith(from.TrimEnd(sep)+sep,cmp))throw new IOException("Cannot copy a directory into itself or its descendant.");}
                    var name=entry.Name;if(existing.Contains(name)){var chosen=await Prompt("Destination already exists",$"'{name}' already exists. Enter a different name or cancel to skip.",FileOperations.SuggestCopyName(entry,existing));if(chosen==null){row.Text=$"Skipped · {name}";continue;}FileOperations.ValidateName(chosen);name=chosen;if(existing.Contains(name))throw new IOException("The alternate name also exists.");}
                    using var prepare=CancellationTokenSource.CreateLinkedTokenSource(ct,job.Token);var current=(await source.List(source.Parent(entry.Path),prepare.Token)).FirstOrDefault(x=>x.Path==entry.Path)??throw new IOException("Source no longer exists: "+entry.Path);if(request.Restored&&(current.Directory!=entry.Directory||current.Link!=entry.Link||(!entry.Directory&&current.Size!=entry.Size)||(entry.Modified>0&&current.Modified!=entry.Modified)))throw new IOException("Queued source changed before preparation.");var node=await FileOperations.Snapshot(source,current,prepare.Token);
                    existing.Add(name);var record=new RecoveryJob(request.Intents[index].Id,source.Label,node.Entry,dest.Label,canonicalTarget,name,request.Preserve,node.Entry.Directory?node:null);plan.Add((node,name,first+index,record));total=checked(total+node.Total);row.SetProgress(0,node.Total);row.Text=$"Queued · {entry.Name}";
                }catch(OperationCanceledException) when(job.IsCancellationRequested&&!ct.IsCancellationRequested){row.Text=$"Cancelled · {entry.Name}";}
                catch(Exception ex) when(!ct.IsCancellationRequested){row.Error=ex.Message;row.Text=$"Failed · {entry.Name}";}
            }
            foreach(var item in plan){ct.ThrowIfCancellationRequested();journal.Save(item.Record);saved.Add(item.Record);journal.RemoveIntent(item.Record.Id);}
            dispatching=true;progress.IsIndeterminate=total<=0;clock.Restart();
            var failures=new System.Collections.Concurrent.ConcurrentBag<string>();int cancelled=0;
            var runningRows=plan.ToDictionary(item=>item.Index,item=>(Token:jobCancellation[item.Index],Row:jobLines[item.Index]));
            await Parallel.ForEachAsync(plan,new ParallelOptions{MaxDegreeOfParallelism=request.Parallel,CancellationToken=ct},async(item,token)=>{
                var running=runningRows[item.Index];var job=running.Token;using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,job.Token);var row=running.Row;
                try{linked.Token.ThrowIfCancellationRequested();started.TryAdd(item.Record.Id,0);await Dispatcher.UIThread.InvokeAsync(()=>row.Text=$"Transferring · {item.Node.Entry.Name}");long written=0;long last=0;var timer=Stopwatch.StartNew();
                    void Report(long n){Bytes(n);var current=Interlocked.Add(ref written,n);var ms=timer.ElapsedMilliseconds;if(ms-Interlocked.Read(ref last)<120)return;Interlocked.Exchange(ref last,ms);var speed=current/Math.Max(.1,timer.Elapsed.TotalSeconds);Dispatcher.UIThread.Post(()=>{if(row.Running)row.SetProgress(current,item.Node.Total,speed);});}
                    long lastVerify=-1000;string? verifyingFile=null;
                    void VerifyProgress(VerificationProgress v){var ms=timer.ElapsedMilliseconds;if(v.Bytes!=0&&v.Bytes<v.Total&&v.FileName==verifyingFile&&ms-lastVerify<100)return;lastVerify=ms;verifyingFile=v.FileName;Dispatcher.UIThread.Post(()=>{if(row.CanCancel)row.SetVerification(v);});}
                    var verified=await CopyRecorded(source,item.Node,dest,item.Record,linked.Token,Report,request.Verify,VerifyProgress);await Dispatcher.UIThread.InvokeAsync(()=>{row.SetProgress(item.Node.Total,item.Node.Total);row.Text=$"{(verified?"Complete · Verified (SHA-256)":"Complete · No full SHA-256")} · {item.Name}";});}
                catch(OperationCanceledException) when(linked.IsCancellationRequested){journal.Complete(item.Record.Id);Interlocked.Increment(ref cancelled);await Dispatcher.UIThread.InvokeAsync(()=>row.Text=$"Cancelled · {item.Name}");}
                catch(Exception ex){failures.Add(item.Name+": "+ex.Message);await Dispatcher.UIThread.InvokeAsync(()=>{row.Error=ex.Message;row.Text=$"Failed · {item.Name}";});}
            });
            ct.ThrowIfCancellationRequested();status.Text=!failures.IsEmpty?"Some transfers failed — see queue":cancelled>0?"Transfer(s) cancelled":"Transfer batch finished";
        }finally{if(!dispatching||ct.IsCancellationRequested)foreach(var record in saved)if(!started.ContainsKey(record.Id))journal.Complete(record.Id);}
    }
    async Task<bool> CopyRecorded(IFileSystem src,CopyNode node,IFileSystem dst,RecoveryJob record,CancellationToken ct,Action<long> report,bool verify,Action<VerificationProgress>? verification=null){
        var verified=await FileOperations.Copy(src,node,dst,record.Folder,record.Name,report,ct,verify,record.PreserveMetadata,record.Id,verification:verification);journal.Complete(record.Id);return verified;
    }
    async Task RecoverTransfers(){
        if(busy!=null||transferPump){status.Text="Wait for active transfers before recovering interrupted jobs.";return;}
        try{
            var pending=journal.Pending().Cast<object>().Concat(journal.PendingIntents()).ToArray();if(pending.Length==0){await Message("Recovery","No pending or interrupted transfers were recorded.");return;}
            var choices=new ListBox{ItemsSource=pending,SelectedIndex=0,MaxHeight=260};var panel=new StackPanel{Spacing=8,Children={new TextBlock{Text="Select a pending or interrupted transfer. Recovery verifies SHA-256 before committing. Valid interrupted directory stages resume after validation; conflicting or corrupt stages are preserved for inspection.",TextWrapping=TextWrapping.Wrap},choices}};
            var w=Dialog("Recover transfers",panel);var resume=new Button{Content="Resume selected"};var forget=new Button{Content="Forget record"};var close=new Button{Content="Close"};panel.Children.Add(new WrapPanel{Children={resume,forget,close}});resume.Click+=(_,_)=>w.Close(1);forget.Click+=(_,_)=>w.Close(2);close.Click+=(_,_)=>w.Close(0);
            var result=await w.ShowDialog<int>(this);if(result==0)return;
            if(choices.SelectedItem is QueuedTransferIntent intent){
                if(result==2){if(await Confirm("Forget queued transfer?","Only the waiting job record will be removed.","Forget")){using var lease=journal.Lock(intent.Id);journal.ReadIntent(intent.Id);journal.RemoveIntent(intent.Id);}return;}
                if(await Confirm("Resume waiting transfer?","The file or folder will be checked and prepared before transfer. Directory contents have not been snapshotted yet. SHA-256 will be required.","Resume"))await EnqueueTransfer(new ClipboardSelection(intent.SourceHost,[intent.Source]),intent.DestinationHost,intent.Folder,intent);return;
            }
            if(choices.SelectedItem is not RecoveryJob selected)return;
            if(result==2){if(!await Confirm("Forget recovery record?","This removes only the recovery record. Any remaining partial file is NOT deleted. Inspect it manually if necessary.","Forget"))return;using var lease=journal.Lock(selected.Id);journal.Complete(selected.Id);return;}
            if(!await Confirm("Resume transfer?",selected.ToString(),"Resume"))return;
            queueShown=true;UpdateDrawer();await Do(async ct=>{using var lease=journal.Lock(selected.Id);var job=journal.Read(selected.Id);await using var src=job.SourceHost==HostSettings.Local?(IFileSystem)new LocalFileSystem():await SftpFileSystem.Connect(job.SourceHost,ct);await using var dst=job.DestinationHost==HostSettings.Local?(IFileSystem)new LocalFileSystem():await SftpFileSystem.Connect(job.DestinationHost,ct);total=job.Total;progress.IsIndeterminate=total<=0;var row=new TransferRow($"Recovering · {job.Name}"){Title=job.Name,Route=$"{settings.DisplayName(job.SourceHost)} → {settings.DisplayName(job.DestinationHost)}",CancelAction=()=>busy?.Cancel()};jobLines.Add(row);row.SetProgress(0,job.Total);long recovered=0;var update=Stopwatch.StartNew();long last=-1000;
            try{await TransferJournal.Resume(job,src,dst,n=>{Bytes(n);recovered+=n;if(update.ElapsedMilliseconds-last>=100){last=update.ElapsedMilliseconds;var amount=recovered;Dispatcher.UIThread.Post(()=>{if(row.CanCancel)row.SetProgress(amount,job.Total);});}},ct,v=>{if(v.Bytes==0||v.Bytes>=v.Total||update.ElapsedMilliseconds-last>=100){last=update.ElapsedMilliseconds;Dispatcher.UIThread.Post(()=>{if(row.CanCancel)row.SetVerification(v);});}});journal.Complete(job.Id);row.SetProgress(job.Total,job.Total);row.Text=$"Complete · Verified recovery · {job.Name}";}catch(OperationCanceledException){row.Text=$"Cancelled · {job.Name}";throw;}catch(Exception ex){row.Error=ex.Message;row.Text=$"Failed · {job.Name}";throw;}await RefreshChanged(job.DestinationHost,job.Folder);});
        }catch(Exception ex){await Message("Recovery",ex.Message);}
    }
    async Task RefreshChanged(string host,string folder){
        using var c=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try{await Task.WhenAll(left.RefreshIfCurrent(host,folder,c.Token),right.RefreshIfCurrent(host,folder,c.Token));}catch{/* A manual refresh can retry an unavailable host. */}
    }
    static IFileSystem MutationFileSystem(string host)=>host==HostSettings.Local?new LocalFileSystem():SftpFileSystem.Browser(host);
    async Task Move(Pane src,Pane dst){
        if(busy!=null||src.IsNavigating||dst.IsNavigating||src.Selected.Length==0)return;
        var host=src.Fs.Label;var fromFolder=src.Path;var toFolder=dst.Path;var selected=src.Selected;
        if(!host.Equals(dst.Fs.Label,StringComparison.OrdinalIgnoreCase)){await Message("Move","Moving between different hosts is intentionally not destructive. Copy to the other host, verify the copy, then delete the original explicitly.");return;}
        if(fromFolder==toFolder)return;
        if(!await Confirm("Move items?",$"Move {selected.Length} item(s) to {toFolder} on {host}? Existing destinations will not be overwritten.","Move"))return;
        await Do(async ct=>{await using var fs=MutationFileSystem(host);var targetFolder=await fs.Canonical(toFolder,ct);
            if(!MutationAllowed(host,selected.Select(e=>e.Path).Concat(selected.Select(e=>fs.Join(targetFolder,e.Name))).ToArray()))return;
            foreach(var e in selected){
                if(e.Directory&&!e.Link){var from=await fs.Canonical(e.Path,ct);var sep=fs is LocalFileSystem?System.IO.Path.DirectorySeparatorChar:'/';var cmp=fs is LocalFileSystem&&(OperatingSystem.IsWindows()||OperatingSystem.IsMacOS())?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;if(targetFolder.Equals(from,cmp)||targetFolder.StartsWith(from.TrimEnd(sep)+sep,cmp))throw new IOException("Cannot move a directory into itself.");}
                if((await fs.List(targetFolder,ct)).Any(x=>x.Name==e.Name))throw new IOException("Destination exists: "+e.Name);
                await fs.Rename(e.Path,fs.Join(targetFolder,e.Name),ct);
            }
        });await RefreshChanged(host,fromFolder);await RefreshChanged(host,toFolder);
    }
    async Task NewFolder(Pane p){
        if(busy!=null||p.IsNavigating||p.Path.Length==0)return;var host=p.Fs.Label;var folder=p.Path;
        var n=await Prompt("New folder","Folder name","");if(n is null)return;
        await Do(async ct=>{await using var fs=MutationFileSystem(host);FileOperations.ValidateName(n);var target=fs.Join(folder,n);if(!MutationAllowed(host,target))return;await fs.Mkdir(target,ct);});await RefreshChanged(host,folder);
    }
    async Task Rename(Pane p){
        if(busy!=null||p.IsNavigating||p.Selected.Length!=1)return;var host=p.Fs.Label;var folder=p.Path;var e=p.Selected[0];var n=await Prompt("Rename","New name",e.Name);if(n is null||n==e.Name)return;
        await Do(async ct=>{await using var fs=MutationFileSystem(host);FileOperations.ValidateName(n);var target=fs.Join(folder,n);if(!MutationAllowed(host,e.Path,target))return;if((await fs.List(folder,ct)).Any(x=>x.Name==n))throw new IOException("Destination exists.");await fs.Rename(e.Path,target,ct);});await RefreshChanged(host,folder);
    }
    async Task Delete(Pane p){
        if(busy!=null||p.IsNavigating)return;var host=p.Fs.Label;var folder=p.Path;var selected=p.Selected;if(selected.Length==0)return;
        if(!await Confirm("Permanently delete?",$"Delete {selected.Length} selected item(s) on {host}? Folders and their contents will be permanently deleted. This cannot be undone.","Delete permanently"))return;
        await Do(async ct=>{await using var fs=MutationFileSystem(host);if(!MutationAllowed(host,selected.Select(e=>e.Path).ToArray()))return;foreach(var e in selected)await FileOperations.Delete(fs,e,ct);});await RefreshChanged(host,folder);
    }
    string TerminalTabTitle(string host,string folder){var name=folder.TrimEnd('/','\\').Split('/','\\').LastOrDefault();return settings.DisplayName(host)+(string.IsNullOrEmpty(name)?"":" · "+name);}
    async Task OpenExternalTerminal(Pane p){try{if(p.Path.Length>0)TerminalLauncher.Open(p.Fs.Label,p.Path);}catch(Exception ex){await Message("Terminal",ex.Message);}}
    async Task OpenTerminal(Pane p,bool focus=true)
    {
        if(p.Path.Length==0)return;
        try{
            var host=p.Fs.Label;var folder=p.Path;bool local=host==HostSettings.Local;
            if(!local)OpenSsh.ValidateHost(host);
            var executable=local?(OperatingSystem.IsWindows()?"cmd.exe":Environment.GetEnvironmentVariable("SHELL")??"/bin/sh"):OpenSsh.Executable;
            var managed=!local&&!TerminalLauncher.IsWindowsPath(folder)&&followBrowser.IsChecked==true&&ReferenceEquals(browserFollowPane,p)?new ManagedShell(host):null;
            var args=local?Array.Empty<string>():managed!=null?managed.Arguments(folder):TerminalLauncher.Arguments(host,folder);
            var cwd=local?folder:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var view=new TerminalControl{FontFamily=new FontFamily(OperatingSystem.IsMacOS()?"Menlo":OperatingSystem.IsWindows()?"Consolas":"DejaVu Sans Mono"),FontSize=13,BufferSize=5000,Background=Design.TerminalBackground,Foreground=Design.TerminalForeground,Process=executable,Args=args,StartingDirectory=cwd};
            void StyleTerminalBars()=>Dispatcher.UIThread.Post(()=>{foreach(var bar in view.GetVisualDescendants().OfType<ScrollBar>())Design.StyleTerminalScrollBar(bar);},DispatcherPriority.Loaded);
            view.TemplateApplied+=(_,_)=>StyleTerminalBars();view.AttachedToVisualTree+=(_,_)=>StyleTerminalBars();
            var tab=Chrome.Tab(TerminalTabTitle(host,folder),false,true,()=>{SelectTerminal(view);return Task.CompletedTask;},()=>RequestCloseTerminal(view));
            view.ProcessExited+=(_,e)=>Dispatcher.UIThread.Post(()=>{if(!terminals.Any(t=>ReferenceEquals(t.View,view)))return;exitedTerminals.Add(view);tab.SetTitle(settings.DisplayName(host)+" · exited ("+e.ExitCode+")");});
            terminals.Add((view,tab,host));if(managed!=null)managedTerminals[view]=managed;terminalTabs.Children.Add(tab);
            terminalShown=true;UpdateDrawer();terminalViews.Children.Add(view);SelectTerminal(view,focus);
            // The package starts the configured PTY when its control is loaded.
            if(focus)await Dispatcher.UIThread.InvokeAsync(()=>{view.Focus();},DispatcherPriority.Loaded);
        }catch(Exception ex){await Message("Terminal",ex.Message);}
    }
    async Task BrowseTerminalFolder(){
        if(selectedTerminal==null || exitedTerminals.Contains(selectedTerminal))return;
        var terminal=terminals.First(t=>ReferenceEquals(t.View,selectedTerminal));
        var path=TerminalLauncher.ReportedDirectory(terminal.Host,terminal.View.CurrentDirectory);
        if(path==null){await Message("Terminal directory","No valid OSC 7 directory was reported. Shell integration is optional; no remote installation is required.");return;}
        var pane=active;await NavigatePane(pane,async (_,ct)=>{if(pane.Fs.Label==terminal.Host)await pane.Navigate(path,ct);else await pane.Connect(terminal.Host,path,ct);if(ReferenceEquals(pane,browserFollowPane))browserFollow.AcknowledgeTerminalNavigation(pane.Fs.Label,pane.Path);});
    }
    async Task SyncDirectories(){
        if(directorySyncRunning||(!IsActive&&smokeRoot==null))return;
        directorySyncRunning=true;
        try{
            var pane=browserFollowPane;
            if(pane!=null){
                if(pane.IsNavigating)return;
                var action=browserFollow.Observe(pane.Fs.Label,pane.Path);
                if(action==FolderFollowAction.HostChanged){followBrowser.IsChecked=false;status.Text="Browser follow paused: host changed. Enable it again on the intended host.";return;}
                if(action==FolderFollowAction.Route){
                    // Do not feed an old terminal report back into the browser after routing.
                    await FocusFolderTerminal(pane,false,true);
                    observedTerminal=selectedTerminal;
                    observedDirectory=selectedTerminal==null?null:TerminalLauncher.ReportedDirectory(pane.Fs.Label,selectedTerminal.CurrentDirectory);
                    return;
                }
            }
            await FollowTerminalFolder();
        }finally{directorySyncRunning=false;}
    }
    async Task FollowTerminalFolder(){
        if(followDirectory.IsChecked!=true||selectedTerminal==null||(!IsActive&&smokeRoot==null)||followPane==null||exitedTerminals.Contains(selectedTerminal))return;
        var terminal=terminals.FirstOrDefault(t=>ReferenceEquals(t.View,selectedTerminal));
        var pane=followPane;
        if(terminal.View==null||terminal.Host!=pane.Fs.Label||pane.IsNavigating)return;
        var path=TerminalLauncher.ReportedDirectory(terminal.Host,terminal.View.CurrentDirectory);
        if(path==null||(ReferenceEquals(observedTerminal,terminal.View)&&observedDirectory==path))return;
        observedTerminal=terminal.View;observedDirectory=path;
        if(pane.Path==path)return;
        await NavigatePane(pane,async (_,ct)=>{try{await pane.Navigate(path,ct);if(ReferenceEquals(pane,browserFollowPane))browserFollow.AcknowledgeTerminalNavigation(pane.Fs.Label,pane.Path);}catch(Exception ex) when(!ct.IsCancellationRequested){status.Text="Terminal folder could not be followed: "+ex.Message;}});
    }
    // Prefer same-session shell-side directory change for opt-in managed Bash.
    // Never send input to the PTY; busy/unsupported shells retain safe routing.
    Task FocusFolderTerminal(){terminalShown=true;UpdateDrawer();return FocusFolderTerminal(active,true,false);}
    async Task FocusFolderTerminal(Pane pane,bool focus,bool automatic){
        if(pane.Path.Length==0)return;
        var selected=selectedTerminal;
        if(selected!=null&&!exitedTerminals.Contains(selected)&&managedTerminals.TryGetValue(selected,out var managed)&&managed.Host==pane.Fs.Label&&(!automatic||!selected.IsKeyboardFocusWithin)){
            if(TerminalLauncher.MatchesFolder(pane.Fs.Label,pane.Path,managed.Host,selected.CurrentDirectory,false)){if(focus)selected.Focus();return;}
            try{
                var target=pane.Path;
                var result=await managed.RequestAsync(target,CancellationToken.None);
                if(result=="applied"){var tab=terminals.FirstOrDefault(t=>ReferenceEquals(t.View,selected)).Tab;if(tab!=null)tab.SetTitle(TerminalTabTitle(managed.Host,target));status.Text="Terminal directory synchronized in the same shell.";if(focus)selected.Focus();return;}
                if(result is "failed" or "unconfirmed"){status.Text="Terminal directory change "+result+"; existing shell preserved.";if(automatic)followBrowser.IsChecked=false;return;}
            }catch(Exception ex){status.Text="Terminal directory change could not be confirmed: "+ex.Message;if(automatic)followBrowser.IsChecked=false;return;}
        }
        var existing=terminals.FirstOrDefault(t=>TerminalLauncher.MatchesFolder(pane.Fs.Label,pane.Path,t.Host,t.View.CurrentDirectory,exitedTerminals.Contains(t.View)));
        if(existing.View!=null){SelectTerminal(existing.View,focus);return;}
        if(automatic&&terminals.Count>=AutomaticTerminalLimit){followBrowser.IsChecked=false;status.Text="Browser follow paused: terminal tab limit reached. Close unused tabs and enable again.";return;}
        await OpenTerminal(pane,focus);
    }
    async Task CopyDirectoryCommand(){
        if(selectedTerminal==null||active.Path.Length==0||exitedTerminals.Contains(selectedTerminal))return;
        var terminal=terminals.First(t=>ReferenceEquals(t.View,selectedTerminal));
        if(terminal.Host!=active.Fs.Label){await Message("Terminal directory","Select a terminal connected to the same host first.");return;}
        if(Clipboard==null)return;
        try{await Clipboard.SetTextAsync(TerminalLauncher.DirectoryCommand(terminal.Host,active.Path));terminal.View.Focus();status.Text="Directory command copied. Paste at an idle shell prompt.";}
        catch(Exception ex){await Message("Terminal directory",ex.Message);}
    }
    void SelectTerminal(TerminalControl view,bool focus=true){selectedTerminal=view;if(focus&&!terminalShown){terminalShown=true;UpdateDrawer();}terminalHint.IsVisible=false;foreach(var t in terminals){t.View.IsVisible=ReferenceEquals(t.View,view);t.Tab.SetCurrent(t.View.IsVisible);}if(focus)view.Focus();}
    async Task RequestCloseTerminal(TerminalControl view){if(!terminals.Any(t=>ReferenceEquals(t.View,view)))return;if(!exitedTerminals.Contains(view)&&!await Confirm("Close terminal session?","The SSH or local shell will be terminated. Any running command may be interrupted.","Close session"))return;CloseTerminal(view);}
    void CloseTerminal()=>CloseTerminal(selectedTerminal);
    void CloseTerminal(TerminalControl? view){if(view==null)return;var index=terminals.FindIndex(x=>ReferenceEquals(x.View,view));if(index<0)return;var t=terminals[index];bool wasSelected=ReferenceEquals(selectedTerminal,view);try{t.View.Kill();}catch{}terminalViews.Children.Remove(t.View);terminalTabs.Children.Remove(t.Tab);terminals.RemoveAt(index);exitedTerminals.Remove(t.View);managedTerminals.Remove(t.View);if(!wasSelected)return;selectedTerminal=null;if(terminals.Count>0)SelectTerminal(terminals[Math.Min(index,terminals.Count-1)].View);else{terminalHint.IsVisible=true;}}
    async Task QuickLook(Pane pane,Entry? selected=null,bool smoke=false){
        var entry=selected??(pane.Selected.Length==1?pane.Selected[0]:null);if(entry==null||entry.Directory||entry.Link)return;
        var entries=pane.PreviewEntries;int index=Array.FindIndex(entries,e=>e.Path==entry.Path);if(index<0)return;
        var fs=pane.Fs;CancellationTokenSource? pending=null;int revision=0;bool closed=false;Bitmap? bitmap=null;MediaPreview? playback=null;Task mediaCleanup=Task.CompletedTask;
        async Task StopPlayback(){var old=playback;playback=null;var previous=mediaCleanup;mediaCleanup=Stop();await mediaCleanup;async Task Stop(){await previous;if(old!=null)await old.DisposeAsync();}}
        var label=new TextBlock{FontWeight=FontWeight.SemiBold,FontSize=16,TextWrapping=TextWrapping.Wrap};
        var info=new TextBlock{Classes={"muted"},TextWrapping=TextWrapping.Wrap};var count=new TextBlock{Classes={"muted"},VerticalAlignment=VerticalAlignment.Center};
        var surface=new Grid();var layout=new Grid{Margin=new Thickness(18),RowDefinitions=new RowDefinitions("Auto,*,Auto"),RowSpacing=12};
        var header=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=12};header.Children.Add(new StackPanel{Spacing=3,Children={label,info}});
        var dialog=new Window{Title="Quick Look",Width=850,Height=620,MinWidth=360,MinHeight=260,RequestedThemeVariant=RequestedThemeVariant,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=Design.Surface(layout,new Thickness(0))};
        var close=Chrome.IconButton("close","Close preview (Esc)",()=>{dialog.Close();return Task.CompletedTask;});Grid.SetColumn(close,1);header.Children.Add(close);layout.Children.Add(header);
        var frame=Design.Inset(surface);frame.ClipToBounds=true;Grid.SetRow(frame,1);layout.Children.Add(frame);
        Button? prev=null,next=null;
        async Task Load(){
            if(closed)return;int generation=++revision;pending?.Cancel();using var scope=new CancellationTokenSource(TimeSpan.FromSeconds(35));pending=scope;var current=entries[index];
            await StopPlayback();if(closed||generation!=revision){if(ReferenceEquals(pending,scope))pending=null;return;}surface.Children.Clear();bitmap?.Dispose();bitmap=null;label.Text=current.Name;info.Text=$"{settings.DisplayName(fs.Label)} · {Entry.FormatSize(current.Size)}";count.Text=$"{index+1} / {entries.Length}";if(prev!=null)prev.IsEnabled=index>0;if(next!=null)next.IsEnabled=index<entries.Length-1;
            var hint=new TextBlock{Text="Loading preview…",Margin=new Thickness(18),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};surface.Children.Add(hint);
            bool Current()=>!closed&&generation==revision;
            try{
                if(Thumbnails.IsVideo(current)||Thumbnails.IsAudio(current)){
                    var preview=new MediaPreview(Thumbnails.IsVideo(current),current.Name);playback=preview;surface.Children.Clear();surface.Children.Add(preview.View);
                    try{await preview.Start(fs,current,scope.Token);}catch{if(ReferenceEquals(playback,preview)){await StopPlayback();if(Current()){surface.Children.Clear();surface.Children.Add(hint);}}throw;}
                }else if(Thumbnails.IsImage(current)){
                    var decoded=await Task.Run(()=>Thumbnails.Get(fs,current,768,scope.Token),scope.Token);if(!Current()){decoded?.Dispose();return;}bitmap=decoded;
                    if(bitmap==null){hint.Text="Preview could not be decoded.";return;}
                    surface.Children.Clear();surface.Children.Add(new Image{Source=bitmap,Stretch=Stretch.Uniform});
                }else if(QuickPreview.IsText(current)){
                    var text=await QuickPreview.ReadText(fs,current,scope.Token);if(!Current())return;surface.Children.Clear();surface.Children.Add(new TextBox{Text=text,IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.NoWrap,FontFamily=new FontFamily(OperatingSystem.IsMacOS()?"Menlo":"monospace"),FontSize=12});
                }else hint.Text="No inline preview for this file type.";
            }catch(OperationCanceledException){if(Current())hint.Text="Preview timed out.";}catch(Exception ex){if(Current())hint.Text="Preview unavailable: "+ex.Message;}finally{if(ReferenceEquals(pending,scope))pending=null;}
        }
        async Task Step(int delta){int target=QuickPreview.NextIndex(index,delta,entries.Length);if(target==index)return;index=target;await Load();}
        prev=Chrome.IconButton("left","Previous file (←)",()=>Step(-1));next=Chrome.IconButton("right","Next file (→)",()=>Step(1));var footer=Chrome.Row(prev,count,next);footer.HorizontalAlignment=HorizontalAlignment.Center;Grid.SetRow(footer,2);layout.Children.Add(footer);
        dialog.Closed+=(_,_)=>{closed=true;revision++;pending?.Cancel();_ = StopPlayback();surface.Children.Clear();bitmap?.Dispose();bitmap=null;};
        dialog.AddHandler(InputElement.KeyDownEvent,async(_,e)=>{if(e.Key==Key.Escape||(e.Key==Key.Space&&playback==null)){e.Handled=true;dialog.Close();}else if(playback==null&&(e.Key==Key.Left||e.Key==Key.Right)){e.Handled=true;await Step(e.Key==Key.Left?-1:1);}},Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Exception? smokeError=null;
        dialog.Opened+=async(_,_)=>{if(smoke)await Task.Yield();await Load();if(smoke){try{var start=index;if(index+1>=entries.Length||surface.Children.OfType<TextBox>().SingleOrDefault()?.Text!="fixture")throw new IOException("Quick Look initial text was not displayed.");await Step(1);if(index!=start+1||label.Text!=entries[index].Name||surface.Children.OfType<TextBox>().SingleOrDefault()?.Text!="fixture")throw new IOException("Quick Look next file was not displayed.");await Step(-1);if(index!=start||label.Text!=entries[index].Name)throw new IOException("Quick Look previous file was not restored.");}catch(Exception ex){smokeError=ex;}finally{dialog.Close();}}};await dialog.ShowDialog(this);await mediaCleanup;if(smokeError!=null)throw smokeError;
    }
    internal async Task ShowAbout(){
        var version=typeof(MainWindow).Assembly.GetName().Version?.ToString(3);var close=new Button{Content="Close"};
        var panel=new StackPanel{Spacing=8,Children={new TextBlock{Text="Version "+version},new SelectableTextBlock{Text="Licensed under GPL-3.0\nhttps://github.com/fdutoglu/RemoteExplorer",TextWrapping=TextWrapping.Wrap},close}};
        var w=Dialog("Remote Explorer",panel);close.Click+=(_,_)=>w.Close();await w.ShowDialog(this);
    }
    Window Dialog(string title,Panel content){var header=new TextBlock{Text=title,FontSize=17,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap};var layout=new StackPanel{Spacing=12,Children={header,content}};var dialog=new Window{Title=title,Width=480,SizeToContent=SizeToContent.Height,CanResize=false,RequestedThemeVariant=RequestedThemeVariant,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=Design.Surface(layout,new Thickness(20))};dialog.KeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;dialog.Close();}};return dialog;}
    async Task<string?> Prompt(string title,string message,string value){var panel=new StackPanel{Spacing=12};panel.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap});var input=new TextBox{Text=value};panel.Children.Add(input);var ok=Design.Primary("OK");var no=Design.Secondary("Cancel");panel.Children.Add(Design.DialogActions(no,ok));var w=Dialog(title,panel);ok.Click+=(_,_)=>w.Close(input.Text);no.Click+=(_,_)=>w.Close(null);input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)w.Close(input.Text);};w.Opened+=(_,_)=>{input.Focus();input.SelectAll();};return await w.ShowDialog<string?>(this);}
    async Task<bool> Confirm(string title,string message,string label){var panel=new StackPanel{Spacing=12};panel.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap});var yes=Design.Primary(label,label.Contains("Delete",StringComparison.OrdinalIgnoreCase));var no=Design.Secondary("Cancel");panel.Children.Add(Design.DialogActions(no,yes));var w=Dialog(title,panel);yes.Click+=(_,_)=>w.Close(true);no.Click+=(_,_)=>w.Close(false);return await w.ShowDialog<bool>(this);}
    async Task Message(string title,string message){var panel=new StackPanel{Spacing=12};panel.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap});var ok=Design.Primary("OK");panel.Children.Add(Design.DialogActions(ok));var w=Dialog(title,panel);ok.Click+=(_,_)=>w.Close();await w.ShowDialog(this);}
    sealed class Pane
    {
        readonly MainWindow window;
        readonly SemaphoreSlim navigationGate=new(1,1);
        readonly HashSet<(string Host,string Folder)> deferredRefresh=[];
        CancellationTokenSource? navigationRequest;
        int navigationCount;
        readonly ContentControl hostGlyph=new(){Content=Chrome.Icon("computer",16),VerticalAlignment=VerticalAlignment.Center};
        string? glyphHost;
        readonly Border activeIndicator=new(){Height=2,Background=Design.Accent,CornerRadius=new CornerRadius(1),Opacity=0,IsHitTestVisible=false};
        readonly TextBlock loading=new(){Text="",FontSize=11,Classes={"muted"},VerticalAlignment=VerticalAlignment.Center,IsVisible=false};
        public bool IsNavigating=>navigationCount>0;
        public void CancelNavigation()=>navigationRequest?.Cancel();
        public async Task RunNavigation(Func<CancellationToken,Task> action){
            navigationRequest?.Cancel();using var c=new CancellationTokenSource();c.CancelAfter(TimeSpan.FromSeconds(75));navigationRequest=c;navigationCount++;
            StopPreviews();loading.Text="Loading…";bool entered=false;
            async Task Indicate(){try{await Task.Delay(120,c.Token);if(ReferenceEquals(navigationRequest,c))loading.IsVisible=true;}catch(OperationCanceledException){}}
            _=Indicate();
            try{await navigationGate.WaitAsync(c.Token);entered=true;c.Token.ThrowIfCancellationRequested();await action(c.Token);}
            catch(OperationCanceledException){if(ReferenceEquals(navigationRequest,c)&&!window.transferPump)window.status.Text="Navigation cancelled";}
            catch(Exception ex){if(ReferenceEquals(navigationRequest,c)&&!c.IsCancellationRequested){window.status.Text="Navigation failed: "+ex.Message;await window.Message("Navigation failed",ex.Message);}}
            finally{if(entered)navigationGate.Release();navigationCount--;if(ReferenceEquals(navigationRequest,c)){navigationRequest=null;loading.IsVisible=false;} if(!IsNavigating){bool dirty=deferredRefresh.Contains((Fs.Label,Path));deferredRefresh.Clear();if(dirty)_=window.RefreshChanged(Fs.Label,Path);}
                if(!IsNavigating)RestartPreviews(); }
        }
        readonly FileColumns columns=new(); FileSortKey sortKey=FileSortKey.Name; bool sortDescending; readonly Dictionary<FileSortKey,Button> sortHeaders=new(); readonly TextBlock title=new(){FontWeight=FontWeight.SemiBold};readonly TextBlock detail=new(){Opacity=.65,FontSize=12};readonly TextBlock empty=new(){Text="This folder is empty",Opacity=.65,FontSize=13,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,IsVisible=false,IsHitTestVisible=false};readonly TextBox location=new(){IsVisible=false};ScrollViewer? breadcrumbScroll;readonly Grid pathHost=new();readonly StackPanel crumbs=new(){Orientation=Orientation.Horizontal,Spacing=1,VerticalAlignment=VerticalAlignment.Center};readonly TextBox search=new(){Watermark="Filter files"};readonly ListBox list=new(){SelectionMode=SelectionMode.Multiple};readonly ObservableCollection<Entry> listEntries=[];readonly VirtualFileGrid gridView;readonly Slider thumbnailSlider;readonly Grid fileArea=new(){Background=Brushes.Transparent,ClipToBounds=true};
        readonly Border marquee=new(){Background=Design.Brush("#236366F1"),BorderBrush=Design.Accent,BorderThickness=new Thickness(1),IsVisible=false,IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
        Point? marqueeStart;Point marqueeEnd;HashSet<Entry> marqueeBase=[];bool marqueeToggle;
        // List row whose empty name area was pressed: a click acts on the row, a drag stays a marquee.
        Entry? marqueeRow;bool openMarqueeRow;
        readonly DispatcherTimer marqueeTimer=new(){Interval=TimeSpan.FromMilliseconds(45)};
        int renderedThumbSize;bool renderedGridMode;int crumbHidden=-1;readonly HashSet<Entry> gridSelection=[];Entry? gridAnchor,pressedTile;bool collapseOnRelease;event Action? GridSelectionChanged;Entry[] displayed=[];readonly StackPanel tabs=new(){Orientation=Orientation.Horizontal,Spacing=3};readonly List<Favorite> workspaces=[];readonly List<Guid> tabIds=[Guid.NewGuid()];Guid locationOwner;int navigationRevision;
        readonly Dictionary<(Guid Tab,string Host,string Path,bool Grid),(Vector Offset,string[] Selection)> locations=new();int tabIndex;readonly Stack<string> back=new(),forward=new();IReadOnlyList<Entry> items=[];Point? dragOrigin;Entry[] dragEntries=[];bool dragging;bool gridMode;int thumbSize;CancellationTokenSource previewScope=new();readonly Thumbnails.Lane previewLane=new();event Action? PreviewRestarted;
        public IFileSystem Fs{get;private set;}=new LocalFileSystem();public string Path{get;private set;}="";public Border View{get;}
        public void FocusPath(){window.SetActive(this);location.Text=Path;crumbs.IsVisible=false;location.IsVisible=true;location.Focus();location.SelectAll();}
        public void FocusFilter(){window.SetActive(this);if(location.IsVisible)ClosePathEdit();search.IsVisible=true;search.Focus();search.SelectAll();}
        public void DismissPathEditorOutside(Visual source){if(location.IsVisible&&!source.GetVisualAncestors().Prepend(source).Contains(location))ClosePathEdit();}
        internal double ScrollForSmoke(double? y=null){if(FileScroll() is not {} scroll)return 0;if(y is double value)scroll.Offset=new Vector(0,value);return scroll.Offset.Y;}
        internal Task BackForSmoke(CancellationToken ct)=>History(back,forward,ct);
        internal Task ForwardForSmoke(CancellationToken ct)=>History(forward,back,ct);
        public int DisplayedCount=>displayed.Length;
        public Entry[] PreviewEntries=>displayed.Where(e=>!e.Directory&&!e.Link).ToArray();
        internal int BreadcrumbControls=>crumbs.Children.Count;
        internal bool EditingPath=>location.IsVisible;
        internal bool FilterVisible=>search.IsVisible;
        public bool IsFileVisual(Visual v)=>ReferenceEquals(v,fileArea)||v.GetVisualAncestors().Contains(fileArea);
        public long GridTilesCreated=>gridView.TilesCreated;
        public int RealizedGridTiles=>gridView.GetVisualDescendants().OfType<Border>().Count(x=>x.Tag is Entry);
        public Entry[] Selected=>gridMode?gridSelection.ToArray():(list.SelectedItems?.OfType<Entry>().ToArray()??[]);
        public Pane(MainWindow w,string side)
        {
            window=w;gridView=new VirtualFileGrid(Tile);GridSelectionChanged+=UpdateDetail;gridMode=side=="Left"?w.settings.LeftGrid:w.settings.RightGrid;thumbSize=Math.Clamp(side=="Left"?w.settings.LeftThumbnailSize:w.settings.RightThumbnailSize,64,256);title.Text=side;
            var body=new Grid{RowDefinitions=new RowDefinitions("Auto,Auto,Auto,Auto,Auto,*,Auto"),RowSpacing=3};
            var heading=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};var titleRow=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto"),ColumnSpacing=6};titleRow.Children.Add(hostGlyph);Grid.SetColumn(title,1);titleRow.Children.Add(title);Grid.SetColumn(loading,2);titleRow.Children.Add(loading);heading.Children.Add(titleRow);title.VerticalAlignment=VerticalAlignment.Center;title.FontSize=13;title.TextTrimming=TextTrimming.CharacterEllipsis;var device=Chrome.IconButton("server","Choose device (local or SSH)",()=>w.ChooseHost(this));Grid.SetColumn(device,1);heading.Children.Add(device);body.Children.Add(heading);
            var tabScroll=Chrome.TabStrip(tabs,Chrome.IconButton("plus","New workspace tab",NewWorkspace));var tabSurface=Design.Inset(tabScroll);tabSurface.Padding=new Thickness(2,0);Grid.SetRow(tabSurface,1);body.Children.Add(tabSurface);
            var nav=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto"),ColumnSpacing=3};var arrows=Chrome.Row(Chrome.IconButton("left","Back",()=>w.NavigatePane(this,(_,ct)=>History(back,forward,ct))),Chrome.IconButton("right","Forward",()=>w.NavigatePane(this,(_,ct)=>History(forward,back,ct))),Chrome.IconButton("up","Parent folder",()=>Fs is SftpFileSystem&&TerminalLauncher.IsWindowsPath(Path)&&Fs.Parent(Path)==Path?w.ChooseDrive(this):w.NavigatePane(this,(_,ct)=>Navigate(Fs.Parent(Path),ct))));nav.Children.Add(arrows);location.FontSize=14;location.Height=30;location.VerticalContentAlignment=VerticalAlignment.Center;location.LostFocus+=(_,_)=>{if(location.IsVisible)ClosePathEdit();};var crumbScroll=Chrome.Horizontal(crumbs);breadcrumbScroll=crumbScroll;crumbScroll.SizeChanged+=(_,_)=>RenderBreadcrumb();crumbScroll.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden;var pathEdit=Chrome.IconButton("edit","Edit absolute path (Ctrl/Cmd+L)",()=>{FocusPath();return Task.CompletedTask;});var address=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};address.Children.Add(crumbScroll);Grid.SetColumn(pathEdit,1);address.Children.Add(pathEdit);var pathSurface=Design.Inset(address);pathHost.Children.Add(pathSurface);pathHost.Children.Add(location);location.PropertyChanged+=(_,a)=>{if(a.Property==Visual.IsVisibleProperty)pathSurface.IsVisible=!location.IsVisible;};Grid.SetColumn(pathHost,1);nav.Children.Add(pathHost);var refresh=Chrome.IconButton("refresh","Refresh folder",()=>w.RefreshPane(this));Grid.SetColumn(refresh,2);nav.Children.Add(refresh);location.KeyDown+=async(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;w.SetActive(this);var target=location.Text??Path;ClosePathEdit();await w.NavigatePane(this,(_,ct)=>Navigate(target,ct));}else if(e.Key==Key.Escape){e.Handled=true;ClosePathEdit();}};Grid.SetRow(nav,2);body.Children.Add(nav);
            var display=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=4};search.Watermark="Filter this folder";search.FontSize=14;search.IsVisible=false;display.Children.Add(search);display.IsVisible=false;search.PropertyChanged+=(_,a)=>{if(a.Property==Visual.IsVisibleProperty)display.IsVisible=search.IsVisible;};search.KeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;search.Text="";search.IsVisible=false;}};
            var viewMode=Chrome.IconButton(gridMode?"list":"grid",gridMode?"Switch to list":"Switch to grid",()=>{gridMode=!gridMode;if(side=="Left")w.settings.LeftGrid=gridMode;else w.settings.RightGrid=gridMode;w.SaveSettings();ApplyLayout();return Task.CompletedTask;});viewMode.Click+=(_,_)=>Chrome.SetIcon(viewMode,gridMode?"list":"grid",gridMode?"Switch to list":"Switch to grid");
            var sizeLabel=new TextBlock{Text=$"Thumbnail size · {thumbSize} DIP",FontSize=12,VerticalAlignment=VerticalAlignment.Center};
            var slider=thumbnailSlider=new Slider{Minimum=64,Maximum=256,Value=thumbSize,TickFrequency=8,IsSnapToTickEnabled=true,Width=220};
            Avalonia.Automation.AutomationProperties.SetName(slider,"Thumbnail size");
            var sizeTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
            void CommitSize(){sizeTimer.Stop();if(side=="Left")w.settings.LeftThumbnailSize=thumbSize;else w.settings.RightThumbnailSize=thumbSize;w.SaveSettings();if(gridMode)gridView.SetEntries(displayed,thumbSize,true);RestartPreviews();}
            sizeTimer.Tick+=(_,_)=>CommitSize();slider.ValueChanged+=(_,_)=>{thumbSize=(int)Math.Round(slider.Value);sizeLabel.Text=$"Thumbnail size · {thumbSize} DIP";sizeTimer.Stop();sizeTimer.Start();};
            var options=new StackPanel{Spacing=5,MinWidth=238,Children={sizeLabel,slider,Chrome.Rule()}};
            var flyout=new Flyout{Content=options,Placement=PlacementMode.Bottom};
            Button Option(string label,string icon,Func<Task> fn){var b=new Button{Content=Chrome.Label(label,icon),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(8,6)};b.Click+=async(_,_)=>{flyout.Hide();await fn();};options.Children.Add(b);return b;}
            var driveOption=Option("Choose Windows drive…","server",()=>w.ChooseDrive(this));Option("Open terminal here","terminal",()=>w.OpenTerminal(this));Option("Bookmark folder","star",()=>w.Bookmark(this));Option("New folder","folderplus",()=>w.NewFolder(this));
            flyout.Opening+=(_,_)=>driveOption.IsVisible=Fs is SftpFileSystem&&TerminalLauncher.IsWindowsPath(Path);
            var viewOptions=Chrome.IconButton("more","View and folder options",()=>Task.CompletedTask);viewOptions.Flyout=flyout;
            var filter=Chrome.IconButton("search","Filter folder (Ctrl/Cmd+F)",()=>{if(search.IsVisible){search.Text="";search.IsVisible=false;}else FocusFilter();return Task.CompletedTask;});heading.Children.Remove(device);var viewTools=Chrome.Row(filter,viewMode,viewOptions,device);Grid.SetColumn(viewTools,1);heading.Children.Add(viewTools);Grid.SetRow(display,3);body.Children.Add(display);search.TextChanged+=(_,_)=>Render();
            var columnHeader=new Grid{ColumnDefinitions=new ColumnDefinitions("22,*,84,116"),Margin=new Thickness(6,0,12,2),ColumnSpacing=6};columns.Bind(columnHeader);
            void Header(FileSortKey key,int col,string label){var b=Button(label,()=>{if(sortKey==key)sortDescending=!sortDescending;else{sortKey=key;sortDescending=false;}UpdateSortHeaders();Render();return Task.CompletedTask;});b.Classes.Add("column-header");sortHeaders[key]=b;Grid.SetColumn(b,col);columnHeader.Children.Add(b);}
            Header(FileSortKey.Name,1,"Name");Header(FileSortKey.Size,2,"Size");Header(FileSortKey.Modified,3,"Modified");UpdateSortHeaders();columnHeader.SizeChanged+=(_,_)=>columns.Constrain(columnHeader.Bounds.Width);
            // Drag the left edge of either metadata column. Only widths change; list stays virtualized.
            for(int col=2;col<=3;col++){int c=col;var grip=new Border{Width=7,Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Left,Cursor=new Cursor(StandardCursorType.SizeWestEast),ZIndex=2};ToolTip.SetTip(grip,"Drag to resize column");Grid.SetColumn(grip,c);columnHeader.Children.Add(grip);Point? origin=null;double start=0;grip.PointerPressed+=(_,e)=>{if(!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)return;origin=e.GetPosition(columnHeader);start=columns.Get(c);e.Pointer.Capture(grip);e.Handled=true;};grip.PointerMoved+=(_,e)=>{if(origin is Point p&&e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)columns.Set(c,Math.Min(start+p.X-e.GetPosition(columnHeader).X,Math.Max(60,columnHeader.Bounds.Width-132-columns.Get(c==2?3:2))));};grip.PointerReleased+=(_,e)=>{origin=null;e.Pointer.Capture(null);};grip.PointerCaptureLost+=(_,_)=>origin=null;}
            Grid.SetRow(columnHeader,4);body.Children.Add(columnHeader);columnHeader.IsVisible=!gridMode;viewMode.Click+=(_,_)=>columnHeader.IsVisible=!gridMode;
            fileArea.Children.Add(list);fileArea.Children.Add(gridView);fileArea.Children.Add(empty);fileArea.Children.Add(marquee);marqueeTimer.Tick+=(_,_)=>UpdateMarquee(true);fileArea.DetachedFromVisualTree+=(_,_)=>EndMarquee();ApplyLayout();
            list.DoubleTapped+=async(_,args)=>{w.SetActive(this);if(args.Source is Visual v&&v.GetVisualAncestors().Prepend(v).OfType<ListBoxItem>().Select(x=>x.Content).OfType<Entry>().FirstOrDefault() is Entry e){args.Handled=true;await OpenEntry(e);}};list.SelectionChanged+=(_,_)=>{if(list.SelectedItem!=null)w.SetActive(this);UpdateDetail();};list.Classes.Add("compact-files");list.BorderThickness=new Thickness(0);list.Background=Brushes.Transparent;Grid.SetRow(fileArea,5);body.Children.Add(fileArea);var paneFooter=Chrome.Footer(detail,true);Grid.SetRow(paneFooter,6);body.Children.Add(paneFooter);
            var menu=new ContextMenu();void Menu(string name,Func<Task> fn,string icon){menu.Items.Add(Chrome.Item(name,async()=>{w.SetActive(this);await fn();},icon));}Menu("Copy to other pane",()=>w.Copy(this,this==w.left?w.right:w.left),"transfer");Menu("Copy",()=>{w.Remember(this);return Task.CompletedTask;},"copy");Menu("Paste",()=>w.Paste(this),"paste");Menu("Move to other pane",()=>w.Move(this,this==w.left?w.right:w.left),"transfer");menu.Items.Add(new Separator());Menu("New folder",()=>w.NewFolder(this),"folderplus");Menu("Rename",()=>w.Rename(this),"edit");Menu("Delete permanently",()=>w.Delete(this),"trash");menu.Items.Add(new Separator());Menu("Quick Look (Space)",()=>w.QuickLook(this),"search");Menu("Open terminal here",()=>w.OpenTerminal(this),"terminal");Menu("Bookmark folder",()=>w.Bookmark(this),"star");fileArea.ContextMenu=menu;
            DragDrop.SetAllowDrop(fileArea,true);fileArea.AddHandler(DragDrop.DragOverEvent,(_,e)=>{e.DragEffects=w.dragSelection!=null||e.DataTransfer.Contains(DataFormat.File)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;});
            fileArea.AddHandler(DragDrop.DropEvent,async(_,e)=>{e.Handled=true;var sel=w.dragSelection;if(sel==null){var paths=e.DataTransfer.TryGetFiles()?.Select(f=>f.Path.IsFile?f.Path.LocalPath:null).Where(p=>p!=null).Cast<string>().ToArray()??[];var entries=new List<Entry>();foreach(var p in paths){try{var a=File.GetAttributes(p);entries.Add(new(System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(p)),p,a.HasFlag(FileAttributes.Directory),a.HasFlag(FileAttributes.ReparsePoint),a.HasFlag(FileAttributes.Directory)||a.HasFlag(FileAttributes.ReparsePoint)?0:new FileInfo(p).Length));}catch{}}sel=new(HostSettings.Local,entries.ToArray());}if(sel.Entries.Length>0)await w.Transfer(sel,this);});
            fileArea.AddHandler(InputElement.PointerPressedEvent,(_,e)=>{
                if(location.IsVisible)ClosePathEdit();
                dragOrigin=null;dragEntries=[];pressedTile=null;collapseOnRelease=false;
                if(e.Source is not Visual v)return;
                var point=e.GetCurrentPoint(fileArea);bool primary=point.Properties.IsLeftButtonPressed;
                var entry=gridMode?v.GetVisualAncestors().Prepend(v).OfType<Border>().Select(x=>x.Tag).OfType<Entry>().FirstOrDefault():v.GetVisualAncestors().Prepend(v).OfType<ListBoxItem>().Select(x=>x.Content).OfType<Entry>().FirstOrDefault();
                Entry? rowGap=null;
                if(!gridMode&&entry!=null&&primary&&v.GetVisualAncestors().Prepend(v).OfType<ListBoxItem>().FirstOrDefault() is {} container){
                    var row=container.GetVisualDescendants().OfType<Grid>().FirstOrDefault(g=>g.ColumnDefinitions.Count==4);
                    if(row!=null&&row.Children.OfType<TextBlock>().FirstOrDefault(t=>Grid.GetColumn(t)==1) is {} name&&name.TranslatePoint(default,fileArea) is Point pos){var pt=e.GetPosition(fileArea);var measure=new TextBlock{Text=entry.Name,FontFamily=name.FontFamily,FontSize=name.FontSize,FontWeight=name.FontWeight};measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));var textWidth=measure.DesiredSize.Width;double end=pos.X+Math.Min(name.Bounds.Width,textWidth)+8;if(pt.X>end&&pt.X<pos.X+name.Bounds.Width){rowGap=entry;entry=null;}}
                }
                if(entry==null){if(primary&&!v.GetVisualAncestors().Prepend(v).Any(x=>x is Avalonia.Controls.Primitives.ScrollBar)){w.SetActive(this);BeginMarquee(e,rowGap);e.Handled=true;}return;}
                w.SetActive(this);
                if(gridMode){
                    if(primary){gridView.Focus();pressedTile=entry;var mod=e.KeyModifiers.HasFlag(KeyModifiers.Control)||e.KeyModifiers.HasFlag(KeyModifiers.Meta);var shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);if(!mod&&!shift&&gridSelection.Contains(entry))collapseOnRelease=true;else SelectGrid(entry,mod,shift);}
                    else if(point.Properties.IsRightButtonPressed&&!gridSelection.Contains(entry))SelectGrid(entry,false,false);
                }
                if(!primary)return;dragOrigin=e.GetPosition(fileArea);var selected=Selected;dragEntries=selected.Contains(entry)?selected:[entry];
            },Avalonia.Interactivity.RoutingStrategies.Tunnel);
            fileArea.AddHandler(InputElement.PointerReleasedEvent,(_,e)=>{if(marqueeStart!=null){var open=openMarqueeRow&&!marquee.IsVisible?marqueeRow:null;EndMarquee();e.Pointer.Capture(null);e.Handled=true;if(open!=null)_=OpenEntry(open);return;}if(gridMode&&!dragging&&collapseOnRelease&&pressedTile!=null)SelectGrid(pressedTile,false,false);dragOrigin=null;dragEntries=[];pressedTile=null;collapseOnRelease=false;},Avalonia.Interactivity.RoutingStrategies.Tunnel);
            fileArea.PointerCaptureLost+=(_,_)=>EndMarquee();
            fileArea.AddHandler(InputElement.PointerMovedEvent,(_,e)=>{if(marqueeStart!=null){marqueeEnd=e.GetPosition(fileArea);UpdateMarquee(false);e.Handled=true;}},Avalonia.Interactivity.RoutingStrategies.Tunnel);
            fileArea.PointerMoved+=async(_,e)=>{if(marqueeStart!=null||dragging||dragOrigin is not Point origin||!e.GetCurrentPoint(fileArea).Properties.IsLeftButtonPressed||dragEntries.Length==0||IsNavigating)return;var pt=e.GetPosition(fileArea);if(Math.Abs(pt.X-origin.X)+Math.Abs(pt.Y-origin.Y)<9)return;dragOrigin=null;collapseOnRelease=false;dragging=true;var snapshot=dragEntries;dragEntries=[];w.dragSelection=new(Fs.Label,snapshot);try{if(!gridMode)foreach(var entry in snapshot)if(list.SelectedItems is { } selected&&!selected.Contains(entry))selected.Add(entry);var data=new DataTransfer();data.Add(DataTransferItem.CreateText("Remote Explorer selection"));await DragDrop.DoDragDropAsync(e,data,DragDropEffects.Copy);}finally{dragging=false;w.dragSelection=null;}};
            gridView.DoubleTapped+=async(_,e)=>{if(e.Source is Visual v&&v.GetVisualAncestors().Prepend(v).OfType<Border>().Select(x=>x.Tag).OfType<Entry>().FirstOrDefault() is Entry item){e.Handled=true;await OpenEntry(item);}};
            gridView.AddHandler(InputElement.KeyDownEvent,async(_,e)=>{if(!gridMode||displayed.Length==0)return;bool mod=e.KeyModifiers.HasFlag(KeyModifiers.Control)||e.KeyModifiers.HasFlag(KeyModifiers.Meta);bool shift=e.KeyModifiers.HasFlag(KeyModifiers.Shift);if(mod&&e.Key==Key.A){gridSelection.UnionWith(displayed);GridSelectionChanged?.Invoke();e.Handled=true;return;}if(e.Key==Key.Escape){gridSelection.Clear();gridAnchor=null;GridSelectionChanged?.Invoke();e.Handled=true;return;}if(e.Key==Key.Enter&&Selected.Length==1&&Selected[0] is Entry item&&(item.Directory||item.Link)){e.Handled=true;await w.NavigatePane(this,(_,ct)=>Navigate(item.Path,ct));return;}int columns=gridView.Columns;int delta=e.Key switch{Key.Left=>-1,Key.Right=>1,Key.Up=>-columns,Key.Down=>columns,_=>0};if(delta!=0){int old=gridAnchor==null?-1:Array.IndexOf(displayed,gridAnchor);int index=Math.Clamp(old<0?0:old+delta,0,displayed.Length-1);SelectGrid(displayed[index],mod,shift);gridView.ScrollToEntry(index);e.Handled=true;}},Avalonia.Interactivity.RoutingStrategies.Tunnel);
            detail.FontSize=11;detail.VerticalAlignment=VerticalAlignment.Center;var paneFrame=new Grid{RowDefinitions=new RowDefinitions("2,*"),RowSpacing=2};paneFrame.Children.Add(activeIndicator);Grid.SetRow(body,1);paneFrame.Children.Add(body);View=Design.Surface(paneFrame,new Thickness(7));View.BorderThickness=new Thickness(1);View.BorderBrush=Chrome.Line;View.PointerPressed+=(_,_)=>w.SetActive(this);
        }
        ScrollViewer? FileScroll()=> (gridMode?(Control)gridView:list).GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        async Task OpenEntry(Entry e){if(e.Directory||e.Link)await window.NavigatePane(this,(_,ct)=>Navigate(e.Path,ct));else await window.QuickLook(this,e);}
        void BeginMarquee(PointerPressedEventArgs e,Entry? row=null){
            var scroll=FileScroll();var offset=scroll?.Offset??default;marqueeEnd=e.GetPosition(fileArea);marqueeStart=new Point(marqueeEnd.X,marqueeEnd.Y+offset.Y);
            marqueeToggle=e.KeyModifiers.HasFlag(KeyModifiers.Control)||e.KeyModifiers.HasFlag(KeyModifiers.Meta);marqueeBase=marqueeToggle||e.KeyModifiers.HasFlag(KeyModifiers.Shift)?Selected.ToHashSet():[];
            marqueeRow=row;openMarqueeRow=row!=null&&e.ClickCount==2&&e.KeyModifiers==KeyModifiers.None;
            // Shift-click extends from the first selected row, as it does on the file name.
            if(row!=null&&e.KeyModifiers.HasFlag(KeyModifiers.Shift)&&list.SelectedIndex is >=0 and var anchor&&Array.IndexOf(displayed,row) is >=0 and var target)for(int i=Math.Min(anchor,target);i<=Math.Max(anchor,target);i++)marqueeBase.Add(displayed[i]);
            if(gridMode)gridView.Focus();else list.Focus();e.Pointer.Capture(fileArea);marqueeTimer.Start();UpdateMarquee(false);
        }
        // Raises real pointer events over the empty part of a list row's name column.
        internal async Task TestListRowGap(CancellationToken ct){
            window.UpdateLayout();await Task.Delay(80,ct);window.UpdateLayout();
            var item=list.GetVisualDescendants().OfType<ListBoxItem>().First(x=>x.Content is Entry{Directory:true});var entry=(Entry)item.Content!;
            var name=item.GetVisualDescendants().OfType<TextBlock>().First(t=>t.Text==entry.Name);
            var point=name.TranslatePoint(new Point(name.Bounds.Width-6,name.Bounds.Height/2),window)??throw new IOException("List row is not realized.");
            var pointer=new Pointer(Pointer.GetNextFreeId(),PointerType.Mouse,true);
            void Click(int count){
                name.RaiseEvent(new PointerPressedEventArgs(name,pointer,window,point,0,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,count));
                name.RaiseEvent(new PointerReleasedEventArgs(name,pointer,window,point,0,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            }
            Click(1);if(Selected.Length!=1||Selected[0]!=entry)throw new IOException("Click on the empty part of a list row did not select it.");
            Click(2);for(int i=0;i<100&&(Path!=entry.Path||IsNavigating);i++)await Task.Delay(30,ct);
            if(Path!=entry.Path)throw new IOException("Double-click on the empty part of a list row did not open it.");
        }
        void EndMarquee(){marqueeStart=null;marqueeRow=null;openMarqueeRow=false;marqueeTimer.Stop();marquee.IsVisible=false;}
        void UpdateMarquee(bool autoScroll){
            if(marqueeStart is not Point start)return;var scroll=FileScroll();double height=fileArea.Bounds.Height,width=fileArea.Bounds.Width;
            if(autoScroll&&scroll!=null){double step=marqueeEnd.Y<24?-22:marqueeEnd.Y>height-24?22:0;if(step!=0)scroll.Offset=new Vector(scroll.Offset.X,Math.Clamp(scroll.Offset.Y+step,0,Math.Max(0,scroll.Extent.Height-scroll.Viewport.Height)));}
            double offset=scroll?.Offset.Y??0;var end=new Point(Math.Clamp(marqueeEnd.X,0,width),Math.Clamp(marqueeEnd.Y,0,height)+offset);
            var contentRect=InteractionPolicy.Box(start,end);var screen=InteractionPolicy.Box(new Point(start.X,Math.Clamp(start.Y-offset,0,height)),new Point(end.X,end.Y-offset));
            marquee.Margin=new Thickness(screen.X,screen.Y,0,0);marquee.Width=screen.Width;marquee.Height=screen.Height;marquee.IsVisible=screen.Width>2||screen.Height>2;
            var hits=new HashSet<Entry>();
            if(gridMode){int cols=gridView.Columns;double tw=gridView.CellWidth,th=gridView.CellHeight;int first=Math.Max(0,(int)(contentRect.Y/th))*cols,last=Math.Min(displayed.Length,((int)(contentRect.Bottom/th)+1)*cols);for(int i=first;i<last;i++)if(InteractionPolicy.Overlaps(contentRect,new Rect(i%cols*tw+2,i/cols*th+2,tw-4,th-4)))hits.Add(displayed[i]);}
            else{
                // Native list rows have uniform height. Derive actual pitch and origin from a realized row.
                var row=list.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault(x=>x.Content is Entry&&x.Bounds.Height>0);
                if(row?.Content is Entry entry&&row.TranslatePoint(default,fileArea) is Point pos){int index=Array.IndexOf(displayed,entry);double pitch=row.Bounds.Height;double origin=pos.Y+offset-index*pitch;int first=Math.Max(0,(int)Math.Floor((contentRect.Y-origin)/pitch));int last=Math.Min(displayed.Length,(int)Math.Ceiling((contentRect.Bottom-origin)/pitch));for(int i=first;i<last;i++)if(InteractionPolicy.Overlaps(contentRect,new Rect(pos.X,origin+i*pitch,row.Bounds.Width,pitch)))hits.Add(displayed[i]);}
            }
            if(marqueeRow!=null&&!marquee.IsVisible)hits.Add(marqueeRow);
            var desired=new HashSet<Entry>(marqueeBase);if(marqueeToggle)desired.SymmetricExceptWith(hits);else desired.UnionWith(hits);
            if(gridMode){gridSelection.Clear();gridSelection.UnionWith(desired);GridSelectionChanged?.Invoke();}
            else if(list.SelectedItems is {} selection){foreach(var old in selection.OfType<Entry>().Where(e=>!desired.Contains(e)).ToArray())selection.Remove(old);foreach(var entry in desired)if(!selection.Contains(entry))selection.Add(entry);}
        }
        void SelectGrid(Entry entry,bool toggle,bool range){if(range&&gridAnchor!=null){int first=Array.IndexOf(displayed,gridAnchor),last=Array.IndexOf(displayed,entry);if(first>=0&&last>=0){if(!toggle)gridSelection.Clear();for(int i=Math.Min(first,last);i<=Math.Max(first,last);i++)gridSelection.Add(displayed[i]);}}else{if(!toggle)gridSelection.Clear();if(toggle&&!gridSelection.Add(entry))gridSelection.Remove(entry);else gridSelection.Add(entry);gridAnchor=entry;}GridSelectionChanged?.Invoke();}
        FileEntryView.GridTile Tile(Entry entry,int size,int decodeSize){var tile=FileEntryView.Tile(entry,size,(frame,icon,image,decodeWidth)=>AttachPreview(entry,frame,icon,image,decodeWidth),decodeSize);
            void Mark()=>tile.Background=gridSelection.Contains(entry)?Design.Selection:tile.IsPointerOver?Design.Hover:Brushes.Transparent;
            tile.PointerEntered+=(_,_)=>Mark();tile.PointerExited+=(_,_)=>Mark();
            Mark();tile.AttachedToVisualTree+=(_,_)=>{GridSelectionChanged+=Mark;Mark();};tile.DetachedFromVisualTree+=(_,_)=>GridSelectionChanged-=Mark;return tile;}
        void ApplyLayout(){list.IsVisible=!gridMode;gridView.IsVisible=gridMode;list.ItemsPanel=new FuncTemplate<Panel?>(()=>new VirtualizingStackPanel());ScrollViewer.SetHorizontalScrollBarVisibility(list,Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);ScrollViewer.SetVerticalScrollBarVisibility(list,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);ScrollViewer.SetAllowAutoHide(list,false);list.ItemTemplate=new FuncDataTemplate<Entry>((entry,_)=>entry==null?new TextBlock():EntryView(entry,false,thumbSize),false);Render();}
        Control EntryView(Entry e,bool isGrid,int thumbnailSize)=>FileEntryView.Create(e,isGrid,thumbnailSize,(frame,icon,image,decodeWidth)=>AttachPreview(e,frame,icon,image,decodeWidth),columns);
        void AttachPreview(Entry e,Grid frame,TextBlock icon,Image image,int decodeWidth){
            Bitmap? bitmap=null;CancellationTokenSource? request=null;bool attempted=false;
                bool visible=false,attached=false;
                async void StartPreview(){if(!attached||!visible||attempted||request!=null||window.busy!=null||IsNavigating||!window.settings.EnableThumbnails)return;attempted=true;var c=CancellationTokenSource.CreateLinkedTokenSource(previewScope.Token);request=c;var filesystem=Fs;var decodeSize=decodeWidth;try{var b=await Task.Run(()=>Thumbnails.Get(filesystem,e,decodeSize,c.Token,previewLane),c.Token);if(c.IsCancellationRequested){b?.Dispose();attempted=false;return;}if(b!=null){bitmap=b;image.Source=b;image.IsVisible=true;icon.IsVisible=false;}}catch(OperationCanceledException){attempted=false;}catch{ /* Leave the type icon visible. */ }finally{if(ReferenceEquals(request,c))request=null;c.Dispose();if(!attempted&&attached&&visible&&window.busy==null)Dispatcher.UIThread.Post(StartPreview);}}
                frame.AttachedToVisualTree+=(_,_)=>{attached=true;PreviewRestarted+=StartPreview;};
                frame.EffectiveViewportChanged+=(_,args)=>{var viewport=args.EffectiveViewport.Intersect(new Rect(frame.Bounds.Size));visible=viewport.Width>0&&viewport.Height>0;if(!visible){request?.Cancel();if(bitmap!=null){image.Source=null;image.IsVisible=false;icon.IsVisible=true;bitmap.Dispose();bitmap=null;attempted=false;}return;}StartPreview();};
                frame.DetachedFromVisualTree+=(_,_)=>{attached=false;visible=false;PreviewRestarted-=StartPreview;request?.Cancel();image.Source=null;image.IsVisible=false;icon.IsVisible=true;bitmap?.Dispose();bitmap=null;attempted=false;};
        }
        public void Mark(bool on){View.BorderBrush=Chrome.Line;activeIndicator.Opacity=on?1:0;View.BorderThickness=new Thickness(1);if(glyphHost!=Fs.Label){glyphHost=Fs.Label;hostGlyph.Content=Chrome.Icon(Fs.Label==HostSettings.Local?"computer":"server",16);}title.Text=window.settings.DisplayName(Fs.Label);ToolTip.SetTip(title,Fs.Label);title.FontWeight=on?FontWeight.SemiBold:FontWeight.Medium;}
        public async Task Initialize(CancellationToken ct){await Connect(HostSettings.Local,null,ct);}
        public async Task EnsureConnected(CancellationToken ct){if(Fs is SftpFileSystem old&&old.IsBroken){var fresh=await SftpFileSystem.Connect(old.Label,ct);await old.DisposeAsync();Fs=fresh;}}
        void RememberLocation(){if(Path.Length==0||locationOwner==Guid.Empty)return;var key=(locationOwner,Fs.Label,Path,gridMode);locations[key]=(FileScroll()?.Offset??default,Selected.Select(e=>e.Path).ToArray());if(locations.Count>512)locations.Remove(locations.Keys.First());}
        void RestoreLocation(string? returnedChild=null){
            var owner=tabIds[tabIndex];locationOwner=owner;int revision=++navigationRevision;var key=(Tab:owner,Host:Fs.Label,Path:Path,Grid:gridMode);bool saved=locations.TryGetValue(key,out var state);
            var paths=returnedChild!=null?new[]{returnedChild}:saved?state.Selection:Array.Empty<string>();var chosen=displayed.Where(e=>paths.Contains(e.Path,StringComparer.Ordinal)).ToArray();
            if(gridMode){gridSelection.Clear();gridSelection.UnionWith(chosen);gridAnchor=chosen.FirstOrDefault();GridSelectionChanged?.Invoke();}else if(list.SelectedItems is {} selection){selection.Clear();foreach(var e in chosen)selection.Add(e);}
            Dispatcher.UIThread.Post(()=>{if(revision!=navigationRevision||locationOwner!=owner||Path!=key.Path||Fs.Label!=key.Host||gridMode!=key.Grid)return;window.UpdateLayout();if(saved&&FileScroll() is {} scroll)scroll.Offset=new Vector(Math.Clamp(state.Offset.X,0,Math.Max(0,scroll.Extent.Width-scroll.Viewport.Width)),Math.Clamp(state.Offset.Y,0,Math.Max(0,scroll.Extent.Height-scroll.Viewport.Height)));else if(chosen.Length>0){int i=Array.IndexOf(displayed,chosen[0]);if(gridMode)gridView.ScrollToEntry(i);else list.ScrollIntoView(i);}else if(FileScroll() is {} emptyScroll)emptyScroll.Offset=new Vector(0,0);},DispatcherPriority.Loaded);
        }
        static async Task<(string Path,IReadOnlyList<Entry> Entries)> ReadFolder(IFileSystem fs,string? path,CancellationToken ct){
            if(fs is SftpFileSystem remote){var result=await remote.Browse(path??".",ct);return(result.Path,result.Entries);}
            var canonical=await fs.Canonical(path??await fs.Home(ct),ct);return(canonical,await fs.List(canonical,ct));
        }
        public async Task Connect(string h,string? path,CancellationToken ct){IFileSystem fs=h==HostSettings.Local?new LocalFileSystem():SftpFileSystem.Browser(h);try{var (canonical,found)=await ReadFolder(fs,path,ct);ct.ThrowIfCancellationRequested();RememberLocation();await Fs.DisposeAsync();Fs=fs;Path=canonical;back.Clear();forward.Clear();Apply(found);RestoreLocation();if(h!=HostSettings.Local&&!window.settings.Hosts.Contains(h,StringComparer.OrdinalIgnoreCase)){window.settings.Hosts.Add(h);window.SaveSettings();window.ReloadDevices();}}catch{if(!ReferenceEquals(Fs,fs))await fs.DisposeAsync();throw;}}
        public async Task Navigate(string path,CancellationToken ct,bool record=true){await EnsureConnected(ct);if(Fs is LocalFileSystem)path=System.IO.Path.GetFullPath(path,string.IsNullOrEmpty(Path)?Environment.CurrentDirectory:Path);else{path=TerminalLauncher.NormalizeRemotePath(path);if(!path.StartsWith('/'))throw new IOException("Enter an absolute remote path.");}var (canonical,found)=await ReadFolder(Fs,path,ct);ct.ThrowIfCancellationRequested();if(canonical==Path){ClosePathEdit();items=found;Render(true);return;}var old=Path;RememberLocation();if(record&&Path.Length>0){back.Push(Path);forward.Clear();}Path=canonical;Apply(found);RestoreLocation(old.Length>0&&Fs.Parent(old)==canonical?old:null);}
        async Task History(Stack<string> from,Stack<string> to,CancellationToken ct){if(from.Count==0)return;var previous=Path;var target=from.Peek();await Navigate(target,ct,false);from.Pop();to.Push(previous);}
        public async Task Refresh(CancellationToken ct){if(Path.Length==0)return;await EnsureConnected(ct);var found=await Fs.List(Path,ct);ct.ThrowIfCancellationRequested();items=found;Render(true);}
        public async Task RefreshIfCurrent(string host,string folder,CancellationToken ct){
            if(IsNavigating){deferredRefresh.Add((host,folder));return;}
            if(Fs.Label!=host||Path!=folder)return;
            var fs=Fs;var previous=items;var found=await fs.List(folder,ct);ct.ThrowIfCancellationRequested();
            if(IsNavigating){deferredRefresh.Add((host,folder));return;}
            if(ReferenceEquals(fs,Fs)&&Path==folder&&ReferenceEquals(previous,items)){items=found;Render(true);}
        }
        void Apply(IReadOnlyList<Entry> found){items=found;crumbHidden=-1;ClosePathEdit();RenderBreadcrumb();if(workspaces.Count==0)workspaces.Add(new(Fs.Label,Path));else workspaces[tabIndex]=new(Fs.Label,Path);RenderTabs();Render();window.SetActive(window.active);}
        void ClosePathEdit(){location.Text=Path;location.IsVisible=false;crumbs.IsVisible=true;}
        void RenderBreadcrumb(){
            if(Path.Length==0)return;var parts=Design.PathParts(Path,Fs.Parent);
            var available=breadcrumbScroll?.Bounds.Width??0;
            int hidden=InteractionPolicy.HiddenCrumbs(parts.Select(part=>Math.Min(164,Math.Max(34,part.Label.Length*7.5+22))+14).ToArray(),available);
            if(hidden==crumbHidden&&crumbs.Children.Count>0)return;crumbHidden=hidden;crumbs.Children.Clear();
            if(hidden>0){
                var older=parts.Take(hidden).Select(part=>(Control)Chrome.Item(part.Label,()=>window.NavigatePane(this,(_,ct)=>Navigate(part.Path,ct)),"folder")).ToArray();
                crumbs.Children.Add(Chrome.Menu("Parent folders",older));crumbs.Children.Add(Chrome.Icon("chevron",11));
            }
            foreach(var part in parts.Skip(hidden)){
                var target=part.Path;bool current=target==Path;
                var b=Button(part.Label,()=>{window.SetActive(this);return Fs is SftpFileSystem&&TerminalLauncher.IsWindowsPath(target)&&Fs.Parent(target)==target&&current?window.ChooseDrive(this):window.NavigatePane(this,(_,ct)=>Navigate(target,ct));});Design.Tab(b,current);b.Classes.Add("breadcrumb-part");b.MaxWidth=164;
                b.VerticalAlignment=VerticalAlignment.Center;b.VerticalContentAlignment=VerticalAlignment.Center;b.HorizontalContentAlignment=HorizontalAlignment.Center;b.Content=new TextBlock{Text=part.Label,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12,VerticalAlignment=VerticalAlignment.Center};
                ToolTip.SetTip(b,target);Avalonia.Automation.AutomationProperties.SetName(b,"Navigate to "+target);crumbs.Children.Add(b);
                if(!current)crumbs.Children.Add(Chrome.Icon("chevron",11));
            }
            Dispatcher.UIThread.Post(()=>{if(breadcrumbScroll!=null)breadcrumbScroll.Offset=new Vector(Math.Max(0,breadcrumbScroll.Extent.Width-breadcrumbScroll.Viewport.Width),0);},DispatcherPriority.Background);
        }
        public void RestartPreviews()=>PreviewRestarted?.Invoke();
        public void StopPreviews(){previewScope.Cancel();previewScope.Dispose();previewScope=new();}
        public void Render(bool preserve=false){
            var q=search.Text??"";var desired=FileSort.Apply(items.Where(e=>(window.settings.ShowHidden||!e.Name.StartsWith('.'))&&e.Name.Contains(q,StringComparison.OrdinalIgnoreCase)),sortKey,sortDescending);
            var selected=preserve?Selected.Select(e=>e.Path).ToHashSet(StringComparer.Ordinal):new HashSet<string>();
            if(preserve&&renderedGridMode==gridMode&&renderedThumbSize==thumbSize&&displayed.SequenceEqual(desired)){UpdateDetail();return;}
            if(!preserve){StopPreviews();gridSelection.Clear();gridAnchor=null;}
            displayed=desired;renderedGridMode=gridMode;renderedThumbSize=thumbSize;
            if(gridMode){list.ItemsSource=null;listEntries.Clear();gridView.SetEntries(displayed,thumbSize,preserve);gridSelection.Clear();gridSelection.UnionWith(displayed.Where(e=>selected.Contains(e.Path)));if(gridAnchor!=null)gridAnchor=displayed.FirstOrDefault(e=>e.Path==gridAnchor.Path);}
            else{
                gridView.SetEntries(Array.Empty<Entry>(),thumbSize,preserve);
                if(!preserve||!ReferenceEquals(list.ItemsSource,listEntries)){list.ItemsSource=null;listEntries.Clear();foreach(var e in displayed)listEntries.Add(e);list.ItemsSource=listEntries;}
                else InteractionPolicy.Update(listEntries,displayed);
                if(list.SelectedItems is {} selection){var matches=displayed.Where(e=>selected.Contains(e.Path)).ToHashSet();foreach(var old in selection.OfType<Entry>().Where(e=>!matches.Contains(e)).ToArray())selection.Remove(old);foreach(var e in matches)if(!selection.Contains(e))selection.Add(e);}
            }
            GridSelectionChanged?.Invoke();empty.IsVisible=displayed.Length==0;empty.Text=string.IsNullOrEmpty(q)?"This folder is empty":"No matching files";UpdateDetail();
        }
        void UpdateSortHeaders(){foreach(var pair in sortHeaders)pair.Value.Content=pair.Key.ToString()+(sortKey==pair.Key?(sortDescending?" ↓":" ↑"):"");}
        void UpdateDetail(){detail.Text=Chrome.SelectionSummary(Selected,displayed.Length);}
        internal async Task TestThumbnailSlider(CancellationToken ct){
            var old=thumbSize;int other=ReferenceEquals(this,window.left)?window.settings.RightThumbnailSize:window.settings.LeftThumbnailSize;
            thumbnailSlider.Value=224;await Task.Delay(250,ct);window.UpdateLayout();
            if(thumbSize!=224||(ReferenceEquals(this,window.left)?window.settings.LeftThumbnailSize:window.settings.RightThumbnailSize)!=224||(ReferenceEquals(this,window.left)?window.settings.RightThumbnailSize:window.settings.LeftThumbnailSize)!=other)throw new IOException("Thumbnail slider did not persist an independent size.");
            thumbnailSlider.Value=old;await Task.Delay(250,ct);window.UpdateLayout();
        }
        internal async Task TestWorkspaceTabs(CancellationToken ct){
            if(workspaces.Count!=1)throw new IOException("Expected one initial workspace tab.");
            var original=tabIds[0];await NewWorkspace();
            var activeId=tabIds[1];await CloseWorkspace(original);if(workspaces.Count!=1||tabIds[0]!=activeId||tabIndex!=0)throw new IOException("Closing inactive workspace changed active identity.");
            await CloseWorkspace(activeId);if(workspaces.Count!=1)throw new IOException("Last workspace tab was closed.");await NewWorkspace();await CloseWorkspace(tabIds[1]);if(workspaces.Count!=1||tabIndex!=0||tabIds[0]!=activeId)throw new IOException("Closing active workspace did not restore the previous tab.");ct.ThrowIfCancellationRequested();
        }
        void RemoveWorkspace(int index){workspaces.RemoveAt(index);var removed=tabIds[index];tabIds.RemoveAt(index);foreach(var key in locations.Keys.Where(k=>k.Tab==removed).ToArray())locations.Remove(key);if(tabIndex>index)tabIndex--;}
        async Task CloseWorkspace(Guid id){if(IsNavigating||workspaces.Count<=1)return;var index=tabIds.IndexOf(id);if(index<0||index>=workspaces.Count)return;if(index!=tabIndex){RemoveWorkspace(index);RenderTabs();return;}var next=index==0?1:index-1;var f=workspaces[next];await window.NavigatePane(this,async (_,ct)=>{var old=tabIndex;tabIndex=next;try{await Connect(f.Host,f.Path,ct);RemoveWorkspace(index);RenderTabs();}catch{tabIndex=old;throw;}});}
        Task NewWorkspace(){if(IsNavigating)return Task.CompletedTask;RememberLocation();workspaces.Add(new(Fs.Label,Path));tabIds.Add(Guid.NewGuid());tabIndex=workspaces.Count-1;locationOwner=tabIds[tabIndex];RenderTabs();return Task.CompletedTask;}
        void RenderTabs(){tabs.Children.Clear();for(int i=0;i<workspaces.Count;i++){var id=tabIds[i];var f=workspaces[i];var name=f.Path.TrimEnd('/','\\').Split('/','\\').LastOrDefault();var tab=Chrome.Tab(string.IsNullOrEmpty(name)?window.settings.DisplayName(f.Host):name,i==tabIndex,workspaces.Count>1,async()=>{var index=tabIds.IndexOf(id);if(index<0||index==tabIndex||IsNavigating)return;await window.NavigatePane(this,async (_,ct)=>{var old=tabIndex;tabIndex=index;try{await Connect(f.Host,f.Path,ct);}catch{tabIndex=old;throw;}});},()=>CloseWorkspace(id));ToolTip.SetTip(tab,f.ToString());tabs.Children.Add(tab);}}
    }
}
