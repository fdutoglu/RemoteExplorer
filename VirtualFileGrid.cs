using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace RemoteExplorer;

// Virtualize rows using Avalonia's native list panel rather than measuring a wrapping layout.
// Rows contain only a slice of the shared, sorted Entry array, not pre-created controls.
internal sealed class VirtualFileGrid : ListBox
{
    sealed record Row(Entry[] Entries, int DecodeSize);
    System.Collections.ObjectModel.ObservableCollection<Row> rows=new();
    Entry[] entries=[];
    int size=96, columns=1, effectiveSize=96;
    double cellWidth=FileEntryView.TileWidth(96);
    bool resizeQueued;
    readonly Func<Entry,int,int,FileEntryView.GridTile> createTile;
    public static readonly StyledProperty<double> TileContentWidthProperty=
        AvaloniaProperty.Register<VirtualFileGrid,double>(nameof(TileContentWidth),FileEntryView.TileWidth(96)-4);
    public double TileContentWidth {get=>GetValue(TileContentWidthProperty);private set=>SetValue(TileContentWidthProperty,value);}
    public static readonly StyledProperty<int> TileDisplaySizeProperty=AvaloniaProperty.Register<VirtualFileGrid,int>(nameof(TileDisplaySize),96);
    public int TileDisplaySize {get=>GetValue(TileDisplaySizeProperty);private set=>SetValue(TileDisplaySizeProperty,value);}
    public static readonly StyledProperty<double> TileRowHeightProperty=AvaloniaProperty.Register<VirtualFileGrid,double>(nameof(TileRowHeight),FileEntryView.TileHeight(96));
    public double TileRowHeight {get=>GetValue(TileRowHeightProperty);private set=>SetValue(TileRowHeightProperty,value);}
    public static readonly StyledProperty<double> TileContentHeightProperty=AvaloniaProperty.Register<VirtualFileGrid,double>(nameof(TileContentHeight),FileEntryView.TileHeight(96)-4);
    public double TileContentHeight {get=>GetValue(TileContentHeightProperty);private set=>SetValue(TileContentHeightProperty,value);}
    protected override Type StyleKeyOverride => typeof(ListBox);
    public int Columns => columns;
    public double CellWidth=>cellWidth;
    public double CellHeight=>FileEntryView.TileHeight(effectiveSize);
    public long TilesCreated {get;private set;}
    public VirtualFileGrid(Func<Entry,int,int,FileEntryView.GridTile> createTile){
        this.createTile=createTile;
        Focusable=true; Padding=new Thickness(0); BorderThickness=new Thickness(0); Background=Brushes.Transparent;
        ItemsPanel=new FuncTemplate<Panel?>(()=>new VirtualizingStackPanel());
        ScrollViewer.SetHorizontalScrollBarVisibility(this,ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(this,ScrollBarVisibility.Auto);ScrollViewer.SetAllowAutoHide(this,false);
        // The list containers are structural rows, never visual selection targets.
        // An independent theme avoids Fluent's pointerover/pressed/selected template
        // triggers on PART_ContentPresenter. Do not change the normal ListBox theme.
        ItemContainerTheme=new ControlTheme(typeof(ListBoxItem)) { Setters={
            new Setter(ListBoxItem.PaddingProperty,new Thickness(0)),
            new Setter(ListBoxItem.MarginProperty,new Thickness(0)),
            new Setter(ListBoxItem.MinHeightProperty,0d),
            new Setter(ListBoxItem.FocusableProperty,false),
            new Setter(ListBoxItem.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch),
            new Setter(ListBoxItem.TemplateProperty,new FuncControlTemplate((_,ns)=>new ContentPresenter{
                Name="PART_ContentPresenter",Background=Brushes.Transparent,
                [~ContentPresenter.ContentProperty]=new TemplateBinding(ContentControl.ContentProperty),
                [~ContentPresenter.ContentTemplateProperty]=new TemplateBinding(ContentControl.ContentTemplateProperty),
                [~ContentPresenter.HorizontalContentAlignmentProperty]=new TemplateBinding(ContentControl.HorizontalContentAlignmentProperty),
                [~ContentPresenter.VerticalContentAlignmentProperty]=new TemplateBinding(ContentControl.VerticalContentAlignmentProperty)
            }.RegisterInNameScope(ns)))
        }};
        SelectionChanged+=(_,_)=>{if(SelectedIndex>=0)SelectedIndex=-1;};
        ItemTemplate=new FuncDataTemplate<Row>((row,_)=>{
            var panel=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left};
            panel.Bind(HeightProperty,new Binding(nameof(TileRowHeight)){Source=this,Mode=BindingMode.OneWay});
            Row? bound=null;
            void Bind(Row? r){
                if(ReferenceEquals(bound,r))return;
                bound=r;panel.Children.Clear();if(r==null)return;
                for(int i=0;i<r.Entries.Length;i++){
                    var tile=createTile(r.Entries[i],effectiveSize,r.DecodeSize);
                    tile.Margin=new Thickness(2);
                    tile.Bind(WidthProperty,new Binding(nameof(TileContentWidth)){Source=this,Mode=BindingMode.OneWay});
                    tile.Bind(HeightProperty,new Binding(nameof(TileContentHeight)){Source=this,Mode=BindingMode.OneWay});
                    tile.Bind(FileEntryView.GridTile.DisplaySizeProperty,new Binding(nameof(TileDisplaySize)){Source=this,Mode=BindingMode.OneWay});TilesCreated++;
                    panel.Children.Add(tile);
                }
            }
            Bind(row);panel.DataContextChanged+=(_,_)=>Bind(panel.DataContext as Row);return panel;
        },true);
        ItemsSource=rows;
        SizeChanged+=(_,_)=>{
            if(resizeQueued||!IsVisible)return;resizeQueued=true;
            Dispatcher.UIThread.Post(()=>{resizeQueued=false;if(IsVisible){var layout=LayoutFor(Bounds.Width,size);if(layout.Columns!=columns)Rebuild(false);else UpdateMetrics(layout.Width,layout.Size);}},DispatcherPriority.Background);
        };
    }
    // Reserve space for the always-present vertical scrollbar and rounding/panel chrome.
    internal static (int Columns,double Width,int Size) LayoutFor(double width,int preferred){
        preferred=Math.Clamp(preferred,64,256);
        var ideal=FileEntryView.TileWidth(preferred);
        var usable=double.IsFinite(width)&&width>18?Math.Floor(width-18):ideal;
        // Fit one more column at a threshold up to 15% narrower than the preferred card.
        var min=Math.Max(96,Math.Ceiling(ideal*.85));
        int count=Math.Max(1,(int)Math.Floor(usable/min));
        var actual=Math.Max(1,Math.Floor(usable/count));
        // Preserve preview dimensions where possible; shrink only when necessary.
        int renderSize=preferred;while(renderSize>64&&FileEntryView.TileWidth(renderSize)>actual)renderSize--;
        return(count,actual,renderSize);
    }
    public void SetEntries(Entry[] source,int thumbnailSize,bool preserve=false){
        int next=Math.Clamp(thumbnailSize,64,256);if(preserve&&size==next&&entries.SequenceEqual(source))return;
        entries=source;size=next;Rebuild(!preserve);
    }
    // Keep visual sizing independent of row identity and decode resolution.
    // A splitter drag that keeps the column count updates live controls only.
    void UpdateMetrics(double width,int displaySize){
        if(cellWidth!=width){cellWidth=width;TileContentWidth=Math.Max(0,width-4);}
        if(effectiveSize!=displaySize){effectiveSize=displaySize;TileDisplaySize=displaySize;TileRowHeight=CellHeight;TileContentHeight=CellHeight-4;}
    }
    void Rebuild(bool reset){
        var offset=Scroll?.Offset??default;int first=reset?0:Math.Min(Math.Max(0,entries.Length-1),(int)Math.Max(0,offset.Y/CellHeight)*columns);
        int oldColumns=columns;double oldHeight=CellHeight;var layout=LayoutFor(Bounds.Width,size);columns=layout.Columns;UpdateMetrics(layout.Width,layout.Size);
        var desired=new Row[(entries.Length+columns-1)/columns];
        for(int i=0;i<desired.Length;i++){
            int start=i*columns,count=Math.Min(columns,entries.Length-start);
            if(!reset&&i<rows.Count&&rows[i].DecodeSize==size&&rows[i].Entries.Length==count&&Enumerable.Range(0,count).All(j=>rows[i].Entries[j]==entries[start+j]))desired[i]=rows[i];
            else desired[i]=new(entries[start..(start+count)],size);
        }
        if(reset){rows=new(desired);ItemsSource=rows;if(Scroll is { } scroll)scroll.Offset=new Vector(0,0);}
        else {InteractionPolicy.Update(rows,desired);if((oldColumns!=columns||oldHeight!=CellHeight)&&rows.Count>0)ScrollIntoView(Math.Min(rows.Count-1,first/columns));}
    }
    public void ScrollToEntry(int index){if(index>=0&&index<entries.Length)ScrollIntoView(index/columns);}
}
