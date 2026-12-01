using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace RemoteExplorer;

// Theme tokens, applied to native Fluent controls instead of replacing their input templates.
internal static class Design
{
    public static IBrush Brush(string value)=>new SolidColorBrush(Color.Parse(value));
    public static readonly IBrush Accent=Brush("#6366F1");
    public static readonly IBrush Line=Brush("#24778399");
    public static readonly IBrush ActiveLine=Brush("#806366F1");
    public static readonly IBrush Selection=Brush("#356366F1");
    public static readonly IBrush Hover=Brush("#14778399");
    public static readonly IBrush TerminalBackground=Brush("#202231");
    public static readonly IBrush TerminalForeground=Brush("#F2F3FA");
    public static void Install(Application app){
        var fluent=new FluentTheme{DensityStyle=DensityStyle.Compact};
        fluent.Palettes[ThemeVariant.Light]=new ColorPaletteResources{Accent=Color.Parse("#6366F1"),RegionColor=Color.Parse("#F5F6FA")};
        fluent.Palettes[ThemeVariant.Dark]=new ColorPaletteResources{Accent=Color.Parse("#9294FF"),RegionColor=Color.Parse("#20212A")};
        app.Styles.Add(fluent);
        app.Resources["ScrollBarSize"]=10d;
        foreach(var key in new[]{"ScrollBarBackground","ScrollBarBackgroundPointerOver","ScrollBarTrackFill","ScrollBarTrackFillPointerOver","ScrollBarTrackStroke","ScrollBarTrackStrokePointerOver","ScrollBarBorderBrush","ScrollBarButtonArrowForeground","ScrollBarButtonArrowForegroundPointerOver","ScrollBarButtonArrowForegroundPressed","ScrollBarButtonBackground","ScrollBarButtonBackgroundPointerOver","ScrollBarButtonBackgroundPressed"})app.Resources[key]=Brushes.Transparent;
        foreach(var key in new[]{"ScrollBarPanningThumbBackground","ScrollBarThumbBackgroundColor"})app.Resources[key]=Brush("#88778399");
        app.Resources["ScrollBarThumbFillPointerOver"]=Brush("#BD778399");app.Resources["ScrollBarThumbFillPressed"]=Brush("#D0778399");
        app.Resources["TextControlBorderThemeThicknessFocused"]=new Thickness(1);
        ResourceDictionary Palette(string canvas,string surface,string inset,string text,string muted)=>new(){
            ["RexCanvas"]=Brush(canvas),["RexSurface"]=Brush(surface),["RexInset"]=Brush(inset),["RexText"]=Brush(text),["RexMuted"]=Brush(muted),["RexTextSelection"]=Brush(text=="#202333"?"#DCDDFB":"#45496E")
        };
        var light=Palette("#F4F5F9","#FFFFFF","#F1F2F7","#202333","#626A7D");
        var dark=Palette("#1B1C24","#242630","#2D303D","#EEF0FA","#ADB4C7");
        void TabPalette(ResourceDictionary palette,string idle,string hover,string pressed,string selected,string selectedHover,string selectedPressed,string stroke){
            palette["RexTabIdle"]=Brush(idle);palette["RexTabHover"]=Brush(hover);palette["RexTabPressed"]=Brush(pressed);
            palette["RexTabSelected"]=Brush(selected);palette["RexTabSelectedHover"]=Brush(selectedHover);palette["RexTabSelectedPressed"]=Brush(selectedPressed);palette["RexTabStroke"]=Brush(stroke);
        }
        TabPalette(light,"#E0E3EB","#D7DBE5","#CDD2DE","#D6DCFF","#CDD4FA","#C2CAF5","#B7C0F2");
        TabPalette(dark,"#303644","#394150","#434D5E","#414C70","#4A567C","#526088","#626F99");
        app.Resources.ThemeDictionaries[ThemeVariant.Light]=light;
        app.Resources.ThemeDictionaries[ThemeVariant.Dark]=dark;
        void Add(Style style)=>app.Styles.Add(style);
        DynamicResourceExtension R(string name)=>new(name);
        Add(new Style(x=>x.OfType<Window>()){Setters={new Setter(Window.BackgroundProperty,R("RexCanvas")),new Setter(Window.ForegroundProperty,R("RexText")),new Setter(Window.FontSizeProperty,13d)}});
        Add(new Style(x=>x.OfType<Border>().Class("surface")){Setters={new Setter(Border.BackgroundProperty,R("RexSurface"))}});
        Add(new Style(x=>x.OfType<Border>().Class("inset")){Setters={new Setter(Border.BackgroundProperty,R("RexInset"))}});
        Add(new Style(x=>x.OfType<TextBlock>().Class("muted")){Setters={new Setter(TextBlock.ForegroundProperty,R("RexMuted"))}});
        Add(new Style(x=>x.OfType<TextBox>()){Setters={new Setter(TextBox.CornerRadiusProperty,new CornerRadius(7)),new Setter(TextBox.MinHeightProperty,30d),new Setter(TextBox.PaddingProperty,new Thickness(9,4)),new Setter(TextBox.FontSizeProperty,14d),new Setter(TextBox.SelectionBrushProperty,R("RexTextSelection")),new Setter(TextBox.SelectionForegroundBrushProperty,R("RexText")),new Setter(TextBox.VerticalContentAlignmentProperty,Avalonia.Layout.VerticalAlignment.Center),new Setter(TextBox.BorderThicknessProperty,new Thickness(1))}});
        Add(new Style(x=>x.OfType<Button>().Class("tab")){Setters={new Setter(Button.BackgroundProperty,Brushes.Transparent),new Setter(Button.BorderThicknessProperty,new Thickness(0)),new Setter(Button.CornerRadiusProperty,new CornerRadius(6)),new Setter(Button.PaddingProperty,new Thickness(10,5)),new Setter(Button.MinHeightProperty,28d),new Setter(Button.VerticalContentAlignmentProperty,Avalonia.Layout.VerticalAlignment.Center)}});
        Add(new Style(x=>x.OfType<Button>().Class("tab").Class("current")){Setters={new Setter(Button.BackgroundProperty,Selection),new Setter(Button.FontWeightProperty,FontWeight.SemiBold)}});
        Add(new Style(x=>x.OfType<ListBox>().Class("compact-files").Descendant().OfType<ListBoxItem>()){Setters={new Setter(ListBoxItem.MinHeightProperty,26d),new Setter(ListBoxItem.PaddingProperty,new Thickness(6,2)),new Setter(ListBoxItem.MarginProperty,new Thickness(0)),new Setter(ListBoxItem.HorizontalContentAlignmentProperty,Avalonia.Layout.HorizontalAlignment.Stretch)}});
        Add(new Style(x=>x.OfType<Button>().Class("workspace-tab")){Setters={new Setter(Button.MinHeightProperty,28d),new Setter(Button.PaddingProperty,new Thickness(10,3)),new Setter(Button.MaxWidthProperty,200d)}});
        Add(new Style(x=>x.OfType<Button>().Class("workspace-tab").Class("current")){Setters={new Setter(Button.BackgroundProperty,R("RexSurface")),new Setter(Button.FontWeightProperty,FontWeight.Medium),new Setter(Button.CornerRadiusProperty,new CornerRadius(6,6,0,0))}});
        Add(new Style(x=>x.OfType<Button>().Class("breadcrumb-part")){Setters={new Setter(Button.PaddingProperty,new Thickness(6,3)),new Setter(Button.MinHeightProperty,28d)}});
        Add(new Style(x=>x.OfType<Button>().Class("breadcrumb-part").Class("current")){Setters={new Setter(Button.BackgroundProperty,Brushes.Transparent),new Setter(Button.FontWeightProperty,FontWeight.SemiBold)}});
        Add(new Style(x=>x.OfType<Button>().Class("column-header")){Setters={new Setter(Button.BackgroundProperty,Brushes.Transparent),new Setter(Button.BorderThicknessProperty,new Thickness(0)),new Setter(Button.PaddingProperty,new Thickness(9,3)),new Setter(Button.FontSizeProperty,11d),new Setter(Button.FontWeightProperty,FontWeight.SemiBold),new Setter(Button.ForegroundProperty,R("RexMuted")),new Setter(Button.HorizontalAlignmentProperty,Avalonia.Layout.HorizontalAlignment.Stretch)}});
        Add(new Style(x=>x.OfType<ListBox>().Class("sidebar-items").Descendant().OfType<ListBoxItem>()){Setters={new Setter(ListBoxItem.CornerRadiusProperty,new CornerRadius(6)),new Setter(ListBoxItem.MarginProperty,new Thickness(0,1))}});
        // Is<Border> includes the derived WorkspaceTab used by both file and terminal tabs.
        Add(new Style(x=>x.Is<Border>().Class("workspace-tab-surface")){Setters={new Setter(Border.BackgroundProperty,R("RexTabIdle")),new Setter(Border.BorderBrushProperty,Brushes.Transparent),new Setter(Border.BorderThicknessProperty,new Thickness(1))}});
        Add(new Style(x=>x.Is<Border>().Class("workspace-tab-surface").Class(":pointerover")){Setters={new Setter(Border.BackgroundProperty,R("RexTabHover"))}});
        Add(new Style(x=>x.Is<Border>().Class("workspace-tab-surface").Class("tab-pressed")){Setters={new Setter(Border.BackgroundProperty,R("RexTabPressed"))}});
        Add(new Style(x=>x.Is<Border>().Class("workspace-tab-surface").Class("selected-tab")){Setters={new Setter(Border.BackgroundProperty,R("RexTabSelected")),new Setter(Border.BorderBrushProperty,R("RexTabStroke"))}});
        Add(new Style(x=>x.Is<Border>().Class("workspace-tab-surface").Class("selected-tab").Class(":pointerover")){Setters={new Setter(Border.BackgroundProperty,R("RexTabSelectedHover"))}});
        Add(new Style(x=>x.Is<Border>().Class("workspace-tab-surface").Class("selected-tab").Class("tab-pressed")){Setters={new Setter(Border.BackgroundProperty,R("RexTabSelectedPressed"))}});
        // The native button remains interactive; the outer tab owns the state fill.
        Add(new Style(x=>x.OfType<Button>().Class("workspace-tab-select").Class(":pointerover").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")){Setters={new Setter(ContentPresenter.BackgroundProperty,Brushes.Transparent),new Setter(ContentPresenter.BorderBrushProperty,Brushes.Transparent)}});
        Add(new Style(x=>x.OfType<Button>().Class("workspace-tab-select").Class(":pressed").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")){Setters={new Setter(ContentPresenter.BackgroundProperty,Brushes.Transparent),new Setter(ContentPresenter.BorderBrushProperty,Brushes.Transparent)}});
        Add(new Style(x=>x.OfType<ComboBox>()){Setters={new Setter(ComboBox.CornerRadiusProperty,new CornerRadius(7)),new Setter(ComboBox.MinHeightProperty,30d),new Setter(ComboBox.PaddingProperty,new Thickness(9,4))}});
        Add(new Style(x=>x.OfType<ContextMenu>()){Setters={new Setter(ContextMenu.BackgroundProperty,R("RexSurface")),new Setter(ContextMenu.BorderBrushProperty,Line),new Setter(ContextMenu.BorderThicknessProperty,new Thickness(1)),new Setter(ContextMenu.PaddingProperty,new Thickness(5))}});
        // Shared scrollbar theme: keep Avalonia's native Track, Thumb and page actions.
        app.Resources[typeof(ScrollBar)]=ModernScrollBarTheme;
        Add(new Style(x=>x.OfType<ScrollBar>()){Setters={new Setter(ScrollBar.ThemeProperty,ModernScrollBarTheme)}});
        // A ten-DIP scrollbar slot contains a six-DIP visual thumb.
        Add(new Style(x=>x.OfType<Avalonia.Controls.Primitives.ScrollBar>().Class(":vertical")){Setters={new Setter(Avalonia.Controls.Primitives.ScrollBar.WidthProperty,10d),new Setter(Avalonia.Controls.Primitives.ScrollBar.MinWidthProperty,0d)}});
        Add(new Style(x=>x.OfType<Avalonia.Controls.Primitives.ScrollBar>().Class(":horizontal")){Setters={new Setter(Avalonia.Controls.Primitives.ScrollBar.HeightProperty,10d),new Setter(Avalonia.Controls.Primitives.ScrollBar.MinHeightProperty,0d)}});
        Add(new Style(x=>x.OfType<Border>().Class("terminal-surface").Descendant().OfType<Avalonia.Controls.Primitives.ScrollBar>()){Setters={new Setter(Avalonia.Controls.Primitives.ScrollBar.BackgroundProperty,Brushes.Transparent),new Setter(Avalonia.Controls.Primitives.ScrollBar.ForegroundProperty,Brush("#747B91"))}});
        Add(new Style(x=>x.OfType<ScrollViewer>()){Setters={new Setter(ScrollViewer.AllowAutoHideProperty,false)}});
        Add(new Style(x=>x.OfType<ScrollBar>()){Setters={new Setter(ScrollBar.AllowAutoHideProperty,false)}});
        Add(new Style(x=>x.OfType<MenuItem>()){Setters={new Setter(MenuItem.FontSizeProperty,13d),new Setter(MenuItem.PaddingProperty,new Thickness(10,6))}});
    }
    static readonly IControlTemplate ScrollTemplate=new FuncControlTemplate<ScrollBar>((bar,ns)=>{
        bool vertical=bar.Orientation==Orientation.Vertical;
        RepeatButton Page(string name)=>new RepeatButton{Name=name,Focusable=false,MinWidth=0,MinHeight=0,Padding=new Thickness(0),Background=Brushes.Transparent,BorderThickness=new Thickness(0),Template=new FuncControlTemplate((_,_)=>new Border{Background=Brushes.Transparent})}.RegisterInNameScope(ns);
        var thumb=new Thumb{Background=Brush("#9A8991A3"),MinHeight=vertical?18:0,MinWidth=vertical?0:18,HorizontalAlignment=vertical?HorizontalAlignment.Center:HorizontalAlignment.Stretch,VerticalAlignment=vertical?VerticalAlignment.Stretch:VerticalAlignment.Center,
            Template=new FuncControlTemplate((_,_)=>new Border{CornerRadius=new CornerRadius(3),[~Border.BackgroundProperty]=new TemplateBinding(Thumb.BackgroundProperty)})};
        if(vertical)thumb.Width=6;else thumb.Height=6;
        thumb.PointerEntered+=(_,_)=>thumb.Background=Brush("#DE8991A3");thumb.PointerExited+=(_,_)=>thumb.Background=Brush("#9A8991A3");
        return new Track{Orientation=bar.Orientation,IsDirectionReversed=vertical,Thumb=thumb,DecreaseButton=Page("PART_PageUpButton"),IncreaseButton=Page("PART_PageDownButton"),
            [~Track.MinimumProperty]=new TemplateBinding(ScrollBar.MinimumProperty),[~Track.MaximumProperty]=new TemplateBinding(ScrollBar.MaximumProperty),[~Track.ViewportSizeProperty]=new TemplateBinding(ScrollBar.ViewportSizeProperty),[~Track.ValueProperty]=new TemplateBinding(ScrollBar.ValueProperty){Mode=BindingMode.TwoWay}};
    });
    internal static readonly ControlTheme ModernScrollBarTheme=new(typeof(ScrollBar)){Setters={new Setter(ScrollBar.BackgroundProperty,Brushes.Transparent),new Setter(ScrollBar.BorderThicknessProperty,new Thickness(0)),new Setter(ScrollBar.AllowAutoHideProperty,false),new Setter(ScrollBar.TemplateProperty,ScrollTemplate)}};
    // Terminal library's template may install its own scrollbar theme at local priority.
    internal static void StyleTerminalScrollBar(ScrollBar bar){bar.Theme=ModernScrollBarTheme;bar.Template=ScrollTemplate;bar.Background=Brushes.Transparent;bar.BorderThickness=new Thickness(0);bar.AllowAutoHide=false;bar.MinWidth=0;bar.MinHeight=0;if(bar.Orientation==Orientation.Vertical)bar.Width=10;else bar.Height=10;}
    internal sealed record PathPart(string Path,string Label);
    internal static List<PathPart> PathParts(string path,Func<string,string> parent){
        var result=new List<PathPart>();var seen=new HashSet<string>(StringComparer.Ordinal);
        while(!string.IsNullOrEmpty(path)&&seen.Add(path)&&result.Count<256){
            var label=path.StartsWith('/')?path.TrimEnd('/').Split('/').LastOrDefault():path.TrimEnd('/','\\').Split('/','\\').LastOrDefault();
            result.Add(new(path,string.IsNullOrEmpty(label)?path:label));
            var next=parent(path);if(string.IsNullOrEmpty(next)||next==path)break;path=next;
        }
        result.Reverse();return result;
    }
    public static ControlTheme PassiveRowTheme()=>new(typeof(ListBoxItem)){Setters={
        new Setter(ListBoxItem.PaddingProperty,new Thickness(0)),new Setter(ListBoxItem.MarginProperty,new Thickness(0)),new Setter(ListBoxItem.MinHeightProperty,0d),new Setter(ListBoxItem.FocusableProperty,false),new Setter(ListBoxItem.HorizontalContentAlignmentProperty,Avalonia.Layout.HorizontalAlignment.Stretch),
        new Setter(ListBoxItem.TemplateProperty,new Avalonia.Controls.Templates.FuncControlTemplate((_,ns)=>new Avalonia.Controls.Presenters.ContentPresenter{Name="PART_ContentPresenter",Background=Brushes.Transparent,
            [~Avalonia.Controls.Presenters.ContentPresenter.ContentProperty]=new TemplateBinding(ContentControl.ContentProperty),[~Avalonia.Controls.Presenters.ContentPresenter.ContentTemplateProperty]=new TemplateBinding(ContentControl.ContentTemplateProperty),[~Avalonia.Controls.Presenters.ContentPresenter.HorizontalContentAlignmentProperty]=new TemplateBinding(ContentControl.HorizontalContentAlignmentProperty)}.RegisterInNameScope(ns)))
    }};
    public static Button ThemeCard(string name){
        var dark=name!="Light";var mini=new Grid{Width=100,Height=62,RowDefinitions=new RowDefinitions("12,*"),ColumnDefinitions=new ColumnDefinitions("25,*"),Background=Brush(dark?"#292C38":"#F4F5F9")};
        var top=new Border{Background=Brush(dark?"#414555":"#DDE0E9"),Margin=new Thickness(4,3)};Grid.SetColumnSpan(top,2);mini.Children.Add(top);
        var side=new Border{Background=Brush(name=="System"?"#E1E4EE":dark?"#414555":"#E1E4EE"),Margin=new Thickness(4,2)};Grid.SetRow(side,1);mini.Children.Add(side);
        var rows=new StackPanel{Spacing=5,Margin=new Thickness(5)};for(int i=0;i<3;i++)rows.Children.Add(new Border{Height=5,Width=45-i*7,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(2),Background=Brush(dark?"#6E7589":"#CBD1DD")});Grid.SetRow(rows,1);Grid.SetColumn(rows,1);mini.Children.Add(rows);
        return new Button{Tag=name,Content=new StackPanel{Spacing=5,Children={mini,new TextBlock{Text=name,HorizontalAlignment=HorizontalAlignment.Center}}},HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,Padding=new Thickness(8),CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=Line,Background=Brushes.Transparent};
    }
    public static Button Primary(string text,bool destructive=false)=>new(){Content=text,Background=destructive?Brush("#B73946"):Accent,Foreground=Brushes.White,Padding=new Thickness(16,8),CornerRadius=new CornerRadius(7),MinWidth=86,HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Center,BorderThickness=new Thickness(0)};
    public static Button Secondary(string text)=>new(){Content=text,Padding=new Thickness(16,8),CornerRadius=new CornerRadius(7),MinWidth=86,HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Center};
    public static StackPanel DialogActions(params Control[] buttons){var panel=Chrome.Row(buttons);panel.Spacing=8;panel.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Right;return panel;}
    public static Border PreferenceRow(Control child)=>new(){Classes={"inset"},Padding=new Thickness(12),CornerRadius=new CornerRadius(8),Child=child};
    public static Border Surface(Control child,Thickness padding)=>new(){Classes={"surface"},CornerRadius=new CornerRadius(9),Padding=padding,Child=child};
    public static Border Inset(Control child)=>new(){Classes={"inset"},CornerRadius=new CornerRadius(7),Child=child};
    public static void Tab(Button button,bool selected){button.Classes.Add("tab");if(selected)button.Classes.Add("current");}
    public static void Current(Button button,bool selected){if(selected){if(!button.Classes.Contains("current"))button.Classes.Add("current");}else button.Classes.Remove("current");}
}
