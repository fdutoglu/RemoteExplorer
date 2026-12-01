using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Controls.Primitives;

namespace RemoteExplorer;
// Small, consistent outline glyphs; no font or image assets to install.
internal static class Chrome
{
    public static readonly IBrush Line=Design.Line;
    public static readonly IBrush Accent=Design.ActiveLine;
    static readonly IBrush Ink=new SolidColorBrush(Color.Parse("#78839A"));
    static readonly Dictionary<string,string> Paths=new(){
        ["copyright"]="M 3,4 L 12,4 12,14 3,14 Z M 8,17 L 8,21 18,21 18,15 M 14,9 L 22,9 18,5 M 22,9 L 18,13",["copyleft"]="M 12,4 L 21,4 21,14 12,14 Z M 16,17 L 16,21 6,21 6,15 M 10,9 L 2,9 6,5 M 2,9 L 6,13",["left"]="M 15,4 L 7,12 15,20 M 7,12 L 21,12",["right"]="M 9,4 L 17,12 9,20 M 3,12 L 17,12",["up"]="M 4,11 L 12,3 20,11 M 12,3 L 12,21",
        ["refresh"]="M 20,9 A 8,8 0 1 0 20,16 M 20,3 L 20,9 14,9",["plus"]="M 12,4 L 12,20 M 4,12 L 20,12",["close"]="M 6,6 L 18,18 M 18,6 L 6,18",
        ["folder"]="M 3,5 L 10,5 13,8 21,8 21,20 3,20 Z",["folderplus"]="M 3,5 L 10,5 13,8 21,8 21,20 3,20 Z M 12,10 L 12,17 M 8.5,13.5 L 15.5,13.5",
        ["file"]="M 5,3 L 14,3 19,8 19,21 5,21 Z M 14,3 L 14,8 19,8 M 8,13 L 16,13 M 8,17 L 14,17",["image"]="M 3,4 L 21,4 21,20 3,20 Z M 3,17 L 9,11 13,15 16,12 21,17 M 15,8 L 16,8",
        ["video"]="M 3,5 L 21,5 21,19 3,19 Z M 10,9 L 15,12 10,15 Z",["link"]="M 5,19 L 19,5 M 9,5 L 19,5 19,15",["copy"]="M 8,8 L 21,8 21,21 8,21 Z M 16,5 L 16,3 3,3 3,16 5,16",
        ["paste"]="M 8,5 L 4,5 4,21 20,21 20,5 16,5 M 8,3 L 16,3 16,7 8,7 Z M 8,12 L 16,12 M 8,16 L 15,16",
        ["terminal"]="M 3,5 L 21,5 21,19 3,19 Z M 6,9 L 10,12 6,15 M 13,15 L 18,15",["server"]="M 3,4 L 21,4 21,10 3,10 Z M 3,14 L 21,14 21,20 3,20 Z M 6,7 L 7,7 M 6,17 L 7,17 M 16,7 L 18,7 M 16,17 L 18,17",
        ["computer"]="M 3,4 L 21,4 21,16 3,16 Z M 12,16 L 12,20 M 7,20 L 17,20",["star"]="M 12,3 L 15,9 21,10 16.5,14.5 18,21 12,17.5 6,21 7.5,14.5 3,10 9,9 Z",
        ["search"]="M 16,16 L 21,21 M 18,10 A 8,8 0 1 1 2,10 A 8,8 0 1 1 18,10",["grid"]="M 3,3 L 10,3 10,10 3,10 Z M 14,3 L 21,3 21,10 14,10 Z M 3,14 L 10,14 10,21 3,21 Z M 14,14 L 21,14 21,21 14,21 Z",
        ["list"]="M 8,5 L 21,5 M 8,12 L 21,12 M 8,19 L 21,19 M 3,5 L 4,5 M 3,12 L 4,12 M 3,19 L 4,19",["more"]="M 3,12 A 1.5,1.5 0 1 0 6,12 A 1.5,1.5 0 1 0 3,12 M 10.5,12 A 1.5,1.5 0 1 0 13.5,12 A 1.5,1.5 0 1 0 10.5,12 M 18,12 A 1.5,1.5 0 1 0 21,12 A 1.5,1.5 0 1 0 18,12",
        ["transfer"]="M 3,7 L 20,7 15,2 M 20,7 L 15,12 M 21,17 L 4,17 9,12 M 4,17 L 9,22",["settings"]="M 12,3 L 12,6 M 12,18 L 12,21 M 3,12 L 6,12 M 18,12 L 21,12 M 5.6,5.6 L 7.8,7.8 M 16.2,16.2 L 18.4,18.4 M 5.6,18.4 L 7.8,16.2 M 16.2,7.8 L 18.4,5.6 M 18,12 A 6,6 0 1 1 6,12 A 6,6 0 1 1 18,12 M 14,12 A 2,2 0 1 1 10,12 A 2,2 0 1 1 14,12",
        ["discover"]="M 3,9 Q 12,0 21,9 M 6,13 Q 12,7 18,13 M 9,17 Q 12,14 15,17 M 11,20 L 13,20",["stop"]="M 5,5 L 19,5 19,19 5,19 Z",["history"]="M 3,5 L 3,12 10,12 M 3,12 A 9,9 0 1 1 6,19 M 12,6 L 12,12 16,14",
        ["trash"]="M 3,6 L 21,6 M 8,6 L 8,3 16,3 16,6 M 5,6 L 6,21 18,21 19,6 M 10,10 L 10,17 M 14,10 L 14,17",["edit"]="M 4,16 L 16,4 20,8 8,20 3,21 Z M 14,6 L 18,10",["chevron"]="M 8,5 L 15,12 8,19",["sidebar"]="M 3,4 L 21,4 21,20 3,20 Z M 9,4 L 9,20",["collapse"]="M 5,9 L 12,16 19,9",["sync"]="M 9,7 L 12,4 Q 15,1 18,4 L 20,6 Q 23,9 20,12 L 17,15 M 15,17 L 12,20 Q 9,23 6,20 L 4,18 Q 1,15 4,12 L 7,9 M 8,16 L 16,8"
    };
    static readonly Dictionary<string,Geometry> Geometries=Paths.ToDictionary(kv=>kv.Key,kv=>Geometry.Parse(kv.Value));
    internal static IEnumerable<string> IconNames=>Paths.Keys;
    // Explicit drawing coordinates: a short glyph is centered, not stretched vertically.
    internal sealed class CenteredGlyph : Control {
        readonly Geometry geometry; readonly bool filled;
        internal CenteredGlyph(Geometry geometry,bool filled,double size){this.geometry=geometry;this.filled=filled;Width=Height=size;HorizontalAlignment=HorizontalAlignment.Center;VerticalAlignment=VerticalAlignment.Center;IsHitTestVisible=false;}
        internal Rect InkBounds(Size slot){var b=geometry.Bounds;var pad=filled?1d:2d;var scale=Math.Min(Math.Max(0,slot.Width-2*pad)/Math.Max(1,b.Width),Math.Max(0,slot.Height-2*pad)/Math.Max(1,b.Height));
            // Keep naturally small glyphs (e.g. close and dots) from becoming oversized.
            scale=Math.Min(scale,Math.Min(slot.Width,slot.Height)/(filled?16d:24d));
            return new Rect((slot.Width-b.Width*scale)/2,(slot.Height-b.Height*scale)/2,b.Width*scale,b.Height*scale);
        }
        public override void Render(DrawingContext context){base.Render(context);var b=geometry.Bounds;var r=InkBounds(Bounds.Size);if(b.Width<=0||b.Height<=0||r.Width<=0||r.Height<=0)return;double scale=r.Width/b.Width;
            using(context.PushTransform(Matrix.CreateScale(scale,scale)*Matrix.CreateTranslation(r.X-b.X*scale,r.Y-b.Y*scale)))context.DrawGeometry(filled?Ink:null,filled?null:new Pen(Ink,1.8/scale),geometry);
        }
    }
    public static Control Icon(string name,double size=18){var ready=name=="close"?null:AdwaitaIcons.Get(name);return new CenteredGlyph(ready??Geometries[name],ready!=null,size);}
    internal sealed class WorkspaceTab : Border {
        readonly Button select,close;readonly TextBlock label;readonly bool closable;
        internal WorkspaceTab(string title,bool selected,bool canClose,Func<Task> activate,Func<Task> dismiss){
            Classes.Add("workspace-tab-surface");closable=canClose;Height=28;MinWidth=94;MaxWidth=230;Margin=new Thickness(0);CornerRadius=new CornerRadius(6);VerticalAlignment=VerticalAlignment.Center;
            label=new TextBlock{Text=title,FontSize=12,MaxWidth=184,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            select=new Button{Classes={"workspace-tab-select"},Content=label,Height=26,MinHeight=0,Padding=new Thickness(10,0,7,0),Background=Brushes.Transparent,BorderThickness=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};AutomationProperties.SetName(select,title);select.Click+=async(_,_)=>await activate();select.PropertyChanged+=(_,e)=>{if(e.Property==Button.IsPressedProperty){if(select.IsPressed){if(!Classes.Contains("tab-pressed"))Classes.Add("tab-pressed");}else Classes.Remove("tab-pressed");}};
            close=IconButton("close","Close tab: "+title,dismiss);close.Width=22;close.Height=24;close.MinHeight=0;close.MinWidth=0;close.Padding=new Thickness(0);close.Content=Icon("close",14);close.IsVisible=canClose;
            var row=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),VerticalAlignment=VerticalAlignment.Center};row.Children.Add(select);Grid.SetColumn(close,1);row.Children.Add(close);Child=row;
            
            AddHandler(InputElement.PointerPressedEvent,async(_,e)=>{if(closable&&e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed){e.Handled=true;await dismiss();}},Avalonia.Interactivity.RoutingStrategies.Tunnel);
            SetCurrent(selected);
        }
        void UpdateClose(){close.Opacity=closable?1:0;close.IsHitTestVisible=closable;}
        internal void SetTitle(string title){label.Text=title;AutomationProperties.SetName(select,title);AutomationProperties.SetName(close,"Close tab: "+title);ToolTip.SetTip(close,"Close tab: "+title);}
        internal void SetCurrent(bool selected){if(selected){if(!Classes.Contains("selected-tab"))Classes.Add("selected-tab");}else Classes.Remove("selected-tab");label.FontWeight=selected?FontWeight.Medium:FontWeight.Normal;UpdateClose();}
    }
    public static WorkspaceTab Tab(string title,bool selected,bool canClose,Func<Task> activate,Func<Task> dismiss)=>new(title,selected,canClose,activate,dismiss);
    internal static string SelectionSummary(Entry[] selected,int total){if(selected.Length==0)return $"{total} items";var files=selected.Count(e=>!e.Directory&&!e.Link);var folders=selected.Count(e=>e.Directory&&!e.Link);var links=selected.Count(e=>e.Link);var labels=new List<string>();if(files>0)labels.Add($"{files} file{(files==1?"":"s")}");if(folders>0)labels.Add($"{folders} folder{(folders==1?"":"s")}");if(links>0)labels.Add($"{links} link{(links==1?"":"s")}");return string.Join(", ",labels)+" selected"+(files>0?" · "+Entry.FormatSize(selected.Where(e=>!e.Directory&&!e.Link).Sum(e=>e.Size)):"")+$" · {total} items";}
    public static ScrollViewer TabStrip(StackPanel tabs,Button add){tabs.Spacing=4;tabs.VerticalAlignment=VerticalAlignment.Center;add.Width=26;add.Height=26;add.Content=Icon("plus",16);var strip=Horizontal(Row(tabs,add));strip.HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden;strip.VerticalAlignment=VerticalAlignment.Center;return strip;}
    public static Border Footer(Control content,bool separator=false)=>new(){Height=24,VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(5,0),BorderThickness=separator?new Thickness(0,1,0,0):new Thickness(0),BorderBrush=Design.Line,Child=content};
    public static Grid PanelHeader(Control title,Control tools){var header=new Grid{Height=30,ColumnDefinitions=new ColumnDefinitions("*,Auto"),VerticalAlignment=VerticalAlignment.Center};header.Children.Add(title);Grid.SetColumn(tools,1);tools.VerticalAlignment=VerticalAlignment.Center;header.Children.Add(tools);return header;}
    public static void SetIcon(Button b,string name,string label){b.Content=Icon(name);ToolTip.SetTip(b,label);AutomationProperties.SetName(b,label);}
    public static Button IconButton(string name,string label,Func<Task> action){var b=new Button{Width=30,Height=30,MinWidth=0,MinHeight=0,Padding=new Thickness(0),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,CornerRadius=new CornerRadius(6),Background=Brushes.Transparent,BorderThickness=new Thickness(0)};SetIcon(b,name,label);b.Click+=async(_,_)=>await action();return b;}
    public static StackPanel Row(params Control[] children){var p=new StackPanel{Orientation=Orientation.Horizontal,Spacing=3,VerticalAlignment=VerticalAlignment.Center};foreach(var c in children)p.Children.Add(c);return p;}
    public static Control Label(string text,string icon){var label=new TextBlock{Text=text,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};var row=new Grid{ColumnDefinitions=new ColumnDefinitions("22,*"),ColumnSpacing=6};row.Children.Add(Icon(icon,16));Grid.SetColumn(label,1);row.Children.Add(label);return row;}
    public static TextBlock Section(string text)=>new(){Text=text,FontSize=11,FontWeight=FontWeight.SemiBold,Classes={"muted"},VerticalAlignment=VerticalAlignment.Center};
    public static Border Rule()=>new(){Height=1,Background=Line};
    public static MenuItem Item(string text,Func<Task> action,string? icon=null){var m=new MenuItem{Header=text};if(icon!=null)m.Icon=Icon(icon,15);m.Click+=async(_,_)=>await action();return m;}
    public static Button Menu(string label,params Control[] items)=>MenuWithIcon("more",label,items);
    public static Button MenuWithIcon(string glyph,string label,params Control[] items){var b=IconButton(glyph,label,()=>Task.CompletedTask);var menu=new ContextMenu{Placement=PlacementMode.Bottom};foreach(var item in items)menu.Items.Add(item);b.ContextMenu=menu;b.Click+=(_,_)=>menu.Open(b);return b;}
    public static ScrollViewer Horizontal(Panel content)=>new(){Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
}
