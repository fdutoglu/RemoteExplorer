using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
namespace RemoteExplorer;

// Shared real file-card layout used by the app and by the headless performance tests.
internal static class FileEntryView
{
    static readonly Dictionary<string,Bitmap> Icons=new();
    public static double TileWidth(int size)=>Math.Max(96,Math.Round(size*.82)+16);
    public static double TileHeight(int size)=>Math.Max(94,Math.Round(size*.64)+46);
    static string ModifiedLabel(Entry e){try{return e.Modified<=0?"":DateTimeOffset.FromUnixTimeMilliseconds(e.Modified).ToLocalTime().ToString("dd MMM yy HH:mm");}catch(ArgumentOutOfRangeException){return "";}}
    internal static string Glyph(Entry e){
        if(e.Link)return "link";if(e.Directory)return "folder";if(Thumbnails.IsVideo(e))return "video";if(Thumbnails.IsImage(e))return "image";
        return Path.GetExtension(e.Name).ToLowerInvariant() switch {
            ".wav" or ".mp3" or ".flac" or ".aac" or ".ogg" or ".m4a" or ".opus"=>"audio",
            ".zip" or ".tar" or ".gz" or ".7z" or ".rar" or ".xz" or ".bz2"=>"archive",
            ".srt" or ".vtt" or ".ass" or ".ssa"=>"subtitle",
            ".cs" or ".py" or ".js" or ".ts" or ".json" or ".xml" or ".sh" or ".go" or ".cpp" or ".h" or ".yaml" or ".yml" or ".html" or ".css"=>"code",
            ".stl" or ".obj" or ".fbx" or ".glb" or ".blend" or ".gltf"=>"model", ".pdf"=>"pdf",_=>"file"
        };
    }
    static Control FileGlyph(string glyph,double size){
        if(!Icons.TryGetValue(glyph,out var bitmap)){using var stream=typeof(FileEntryView).Assembly.GetManifestResourceStream("RemoteExplorer.Icons."+glyph+".png");if(stream==null)return Chrome.Icon("file",size);bitmap=new Bitmap(stream);Icons[glyph]=bitmap;}
        return new Image{Source=bitmap,Width=size,Height=size,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    }
    internal sealed class GridTile : Border {
        public static readonly StyledProperty<int> DisplaySizeProperty=AvaloniaProperty.Register<GridTile,int>(nameof(DisplaySize),96);
        public int DisplaySize {get=>GetValue(DisplaySizeProperty);set=>SetValue(DisplaySizeProperty,value);}
        internal Action<int>? ResizeContent;
        protected override Type StyleKeyOverride=>typeof(Border);
        public GridTile(){PropertyChanged+=(_,args)=>{if(args.Property==DisplaySizeProperty)ResizeContent?.Invoke(DisplaySize);};}
    }
    public static GridTile Tile(Entry e,int size,Action<Grid,TextBlock,Image,int>? attachPreview=null,int? decodeSize=null){
        var tile=new GridTile{Tag=e,Padding=new Thickness(4),CornerRadius=new CornerRadius(7),Background=Brushes.Transparent,DisplaySize=size};
        tile.Child=Create(e,true,size,attachPreview,decodeSize:decodeSize,registerResize:resize=>tile.ResizeContent=resize);
        return tile;
    }
    public static Control Create(Entry e,bool grid,int thumbnailSize,Action<Grid,TextBlock,Image,int>? attachPreview=null,FileColumns? columns=null,int? decodeSize=null,Action<Action<int>>? registerResize=null){
        var frame=new Grid{Width=grid?TileWidth(thumbnailSize)-12:22,Height=grid?TileHeight(thumbnailSize)-61:22};
        bool media=Thumbnails.IsVideo(e)||Thumbnails.IsImage(e);
        var icon=new TextBlock{Text="",IsVisible=true,IsHitTestVisible=false};
        var vector=FileGlyph(Glyph(e),grid?Math.Clamp(frame.Height*.83,36,106):20);vector.IsHitTestVisible=false;vector.Opacity=e.Name.StartsWith('.')?.52:1;
        frame.Children.Add(icon);frame.Children.Add(vector);
        icon.PropertyChanged+=(_,args)=>{if(args.Property==Visual.IsVisibleProperty)vector.IsVisible=icon.IsVisible;};
        if(media&&attachPreview!=null){
            var image=new Image{Stretch=Stretch.Uniform,IsVisible=false};
            var preview=new Border{CornerRadius=new CornerRadius(5),ClipToBounds=true,Child=image};frame.Children.Add(preview);
            if(grid&&Thumbnails.IsVideo(e)){
                var play=new Border{Background=Design.Brush("#B3212433"),CornerRadius=new CornerRadius(14),Width=28,Height=28,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false,IsVisible=false,Child=new TextBlock{Text="▶",FontSize=13,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
                frame.Children.Add(play);image.PropertyChanged+=(_,a)=>{if(a.Property==Visual.IsVisibleProperty)play.IsVisible=image.IsVisible;};
            }
            // Adaptive layout affects display geometry only; cache/decode resolution
            // follows the user's explicit thumbnail preference.
            attachPreview(frame,icon,image,grid?(decodeSize??thumbnailSize):96);
        }
        var name=new TextBlock{Text=e.Name,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=13,VerticalAlignment=VerticalAlignment.Center};ToolTip.SetTip(name,e.Name);
        var info=new TextBlock{Text=e.Directory||e.Link?"":Entry.FormatSize(e.Size),Classes={"muted"},FontSize=11,VerticalAlignment=VerticalAlignment.Center};
        if(grid){name.TextAlignment=TextAlignment.Center;name.TextWrapping=TextWrapping.Wrap;name.MaxLines=2;name.Height=32;info.TextAlignment=TextAlignment.Center;if(!e.Directory&&!e.Link){var ext=Path.GetExtension(e.Name);if(ext.Length>1&&ext.Length<=12)info.Text=ext.ToUpperInvariant().TrimStart('.')+" · "+info.Text;}var stack=new StackPanel{Width=TileWidth(thumbnailSize)-12,Spacing=2,HorizontalAlignment=HorizontalAlignment.Center,Children={frame,name,info}};
            registerResize?.Invoke(size=>{stack.Width=frame.Width=TileWidth(size)-12;frame.Height=TileHeight(size)-61;vector.Width=vector.Height=Math.Clamp(frame.Height*.83,36,106);});
            return stack;}
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions("22,*,84,116"),ColumnSpacing=6};columns?.Bind(row);row.Children.Add(frame);Grid.SetColumn(name,1);row.Children.Add(name);info.TextAlignment=TextAlignment.Right;Grid.SetColumn(info,2);row.Children.Add(info);var modified=new TextBlock{Text=ModifiedLabel(e),FontSize=11,Classes={"muted"},VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Right};Grid.SetColumn(modified,3);row.Children.Add(modified);return row;
    }
}
