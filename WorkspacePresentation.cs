using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using System.ComponentModel;
namespace RemoteExplorer;

internal enum FileSortKey { Name, Size, Modified }
internal static class FileSort {
    public static Entry[] Apply(IEnumerable<Entry> entries,FileSortKey key,bool descending){
        var folders=entries.OrderByDescending(e=>e.Directory&&!e.Link);
        var sorted=key switch {
            FileSortKey.Size=>descending?folders.ThenByDescending(e=>e.Size):folders.ThenBy(e=>e.Size),
            FileSortKey.Modified=>descending?folders.ThenByDescending(e=>e.Modified):folders.ThenBy(e=>e.Modified),
            _=>descending?folders.ThenByDescending(e=>e.Name,StringComparer.OrdinalIgnoreCase):folders.ThenBy(e=>e.Name,StringComparer.OrdinalIgnoreCase)
        };
        return sorted.ThenBy(e=>e.Name,StringComparer.OrdinalIgnoreCase).ThenBy(e=>e.Path,StringComparer.Ordinal).ToArray();
    }
}
internal sealed class FileColumns : INotifyPropertyChanged {
    public event PropertyChangedEventHandler? PropertyChanged;
    public GridLength SizeWidth {get;private set;}=new(84);
    public GridLength ModifiedWidth {get;private set;}=new(116);
    public double Get(int column)=>column==2?SizeWidth.Value:ModifiedWidth.Value;
    public void Set(int column,double value){var width=new GridLength(Math.Clamp(value,60,240));if(Get(column)==width.Value)return;if(column==2){SizeWidth=width;PropertyChanged?.Invoke(this,new(nameof(SizeWidth)));}else{ModifiedWidth=width;PropertyChanged?.Invoke(this,new(nameof(ModifiedWidth)));}}
    public void Constrain(double available){if(available<=0)return;var budget=Math.Max(120,available-132);var excess=SizeWidth.Value+ModifiedWidth.Value-budget;if(excess>0){var reduced=Math.Min(excess,Math.Max(0,ModifiedWidth.Value-60));Set(3,ModifiedWidth.Value-reduced);excess-=reduced;if(excess>0)Set(2,SizeWidth.Value-excess);}}
    public void Bind(Grid grid){grid.ColumnDefinitions[2].Bind(ColumnDefinition.WidthProperty,new Binding(nameof(SizeWidth)){Source=this});grid.ColumnDefinitions[3].Bind(ColumnDefinition.WidthProperty,new Binding(nameof(ModifiedWidth)){Source=this});}
}
// An observable presentation-only model. All updates to UI-facing properties are dispatched on the UI thread.
internal sealed class TransferRow : INotifyPropertyChanged {
    public event PropertyChangedEventHandler? PropertyChanged;
    string text; long bytes,total; double rate; VerificationProgress? verification;
    public TransferRow(string text){this.text=text;}
    public string? Title {get;init;}
    public string Route {get;init;}="";
    public string Error {get;set;}="";
    public Action? CancelAction {get;init;}
    public Func<Task>? RetryAction {get;init;}
    public string Text {get=>text;set{text=value;verification=null;Notify();}}
    public string Name=>Title??Text.Split('·').Last().Trim();
    public string State=>Text.Contains('·')?Text[..Text.LastIndexOf('·')].Trim():Text;
    public bool Verifying=>verification!=null;
    public bool Running=>Verifying||Text.StartsWith("Transferring",StringComparison.Ordinal)||Text.StartsWith("Recovering",StringComparison.Ordinal);
    public bool Finished=>Text.StartsWith("Complete",StringComparison.Ordinal);
    public bool Cancelled=>Text.StartsWith("Cancelled",StringComparison.Ordinal);
    public bool Failed=>Text.StartsWith("Failed",StringComparison.Ordinal)||Text.StartsWith("Interrupted",StringComparison.Ordinal);
    public bool CanCancel=>Running||Text.StartsWith("Queued",StringComparison.Ordinal)||Text.StartsWith("Preparing",StringComparison.Ordinal);
    public bool CanRetry=>Cancelled&&RetryAction!=null;
    public double Percent=>Finished?100:verification is {} v?(v.Total>0?Math.Clamp(100d*v.Bytes/v.Total,0,100):100):total>0?Math.Clamp(100d*bytes/total,0,100):0;
    public bool Indeterminate=>Running&&!Verifying&&total<=0;
    public string Amount=>verification is {} v?$"{Entry.FormatSize(v.Bytes)} / {Entry.FormatSize(v.Total)} read · {Percent:F0}%":total>0?$"{Entry.FormatSize(Math.Clamp(bytes,0,total))} / {Entry.FormatSize(total)} · {Percent:F0}%":Running?"Preparing / verifying":"";
    public string Speed=>Running&&!Verifying&&rate>0?$"{Entry.FormatSize((long)rate)}/s · {Math.Max(0,(total-bytes)/rate):F0}s left":"";
    public string Summary=>string.Join(" · ",new[]{Route,Verifying?"Verifying SHA-256 · "+verification!.FileName:State,Running?Speed:Amount,Error}.Where(x=>!string.IsNullOrEmpty(x)));
    public void SetProgress(long done,long length,double speed=0){verification=null;bytes=Math.Max(0,done);total=Math.Max(0,length);rate=speed;Notify();}
    public void SetVerification(VerificationProgress value){verification=value;Notify();}
    void Notify(){foreach(var p in new[]{nameof(Text),nameof(Name),nameof(State),nameof(Running),nameof(Verifying),nameof(Finished),nameof(Percent),nameof(Indeterminate),nameof(Amount),nameof(Summary),nameof(CanCancel),nameof(CanRetry),nameof(Cancelled),nameof(Failed)})PropertyChanged?.Invoke(this,new(p));}
    public static Control Card(TransferRow model){
        var text=new TextBlock{FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeight.Medium};text.Bind(TextBlock.TextProperty,new Binding(nameof(Name)){Source=model});
        var state=new TextBlock{FontSize=11,Classes={"muted"},TextTrimming=TextTrimming.CharacterEllipsis};state.Bind(TextBlock.TextProperty,new Binding(nameof(Summary)){Source=model});ToolTip.SetTip(state,model.Route);
        var amount=new TextBlock{FontSize=11,Classes={"muted"},TextTrimming=TextTrimming.CharacterEllipsis};amount.Bind(TextBlock.TextProperty,new Binding(nameof(Amount)){Source=model});amount.Bind(Visual.IsVisibleProperty,new Binding(nameof(Running)){Source=model});
        var progress=new ProgressBar{Height=4,Minimum=0,Maximum=100,HorizontalAlignment=HorizontalAlignment.Stretch};progress.Bind(ProgressBar.ValueProperty,new Binding(nameof(Percent)){Source=model});progress.Bind(ProgressBar.IsIndeterminateProperty,new Binding(nameof(Indeterminate)){Source=model});progress.Bind(Visual.IsVisibleProperty,new Binding(nameof(Running)){Source=model});
        var cancel=Chrome.IconButton("stop","Cancel this transfer",()=>{model.CancelAction?.Invoke();return Task.CompletedTask;});cancel.Bind(Visual.IsVisibleProperty,new Binding(nameof(CanCancel)){Source=model});
        var retry=Chrome.IconButton("refresh","Retry cancelled transfer from source",()=>model.RetryAction?.Invoke()??Task.CompletedTask);retry.Bind(Visual.IsVisibleProperty,new Binding(nameof(CanRetry)){Source=model});
        var marker=new TextBlock{FontSize=18,Width=28,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        void Mark(){marker.Text=model.Finished?"✓":model.Cancelled?"–":model.Failed?"!":model.Verifying?"◇":"→";marker.Foreground=model.Finished?Design.Brush("#22A06B"):model.Failed?Design.Brush("#C24141"):Design.Brush("#78839A");}
        Mark();PropertyChangedEventHandler handler=(_,e)=>{if(e.PropertyName==nameof(Text)||e.PropertyName==nameof(Verifying))Mark();};marker.AttachedToVisualTree+=(_,_)=>{model.PropertyChanged+=handler;Mark();};marker.DetachedFromVisualTree+=(_,_)=>model.PropertyChanged-=handler;
        var layout=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto"),ColumnSpacing=12,Margin=new Thickness(12,8)};layout.Children.Add(marker);var content=new StackPanel{Spacing=3,Children={text,state,amount,progress}};Grid.SetColumn(content,1);layout.Children.Add(content);var tools=Chrome.Row(cancel,retry);Grid.SetColumn(tools,2);layout.Children.Add(tools);return new Border{Classes={"surface"},CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(1),BorderBrush=Design.Line,Margin=new Thickness(0,0,0,5),Child=layout};
    }
}
