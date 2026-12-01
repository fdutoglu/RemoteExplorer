using Avalonia;
namespace RemoteExplorer;
internal static class InteractionPolicy {
    // Canonical browser paths, conservative across remote aliases; local paths case-folded on Mac/Windows.
    internal static bool PathsOverlap(string host,string a,string otherHost,string b){
        bool local=host==HostSettings.Local,otherLocal=otherHost==HostSettings.Local;if(local!=otherLocal)return false;
        if(local&&OperatingSystem.IsWindows()){a=a.Replace('\\','/');b=b.Replace('\\','/');}
        var cmp=local&&(OperatingSystem.IsWindows()||OperatingSystem.IsMacOS())?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        a=a.TrimEnd('/');b=b.TrimEnd('/');return a.Equals(b,cmp)||a.StartsWith(b+"/",cmp)||b.StartsWith(a+"/",cmp);
    }
    internal static int HiddenCrumbs(double[] widths,double available){if(widths.Length==0)return 0;if(available<=0)return Math.Max(0,widths.Length-2);double total=widths.Sum();if(total<=available)return 0;int hidden=0;while(hidden<widths.Length-1&&total+42>available)total-=widths[hidden++];return hidden;}
    internal static Rect Box(Point a,Point b)=>new(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Abs(a.X-b.X),Math.Abs(a.Y-b.Y));
    internal static bool Overlaps(Rect a,Rect b)=>a.Width>0&&a.Height>0&&a.X<b.Right&&a.Right>b.X&&a.Y<b.Bottom&&a.Bottom>b.Y;
    // Preserve equal instances and unchanged prefix/suffix; notify only affected positions.
    internal static void Update<T>(System.Collections.ObjectModel.ObservableCollection<T> list,IReadOnlyList<T> desired){
        var equal=EqualityComparer<T>.Default;int start=0;while(start<list.Count&&start<desired.Count&&equal.Equals(list[start],desired[start]))start++;
        int end=0;while(end<list.Count-start&&end<desired.Count-start&&equal.Equals(list[list.Count-1-end],desired[desired.Count-1-end]))end++;
        int oldCount=list.Count-start-end,newCount=desired.Count-start-end;
        // Common one-entry insertion/deletion doesn't invalidate the unchanged suffix.
        int common=Math.Min(oldCount,newCount);for(int i=0;i<common;i++)if(!equal.Equals(list[start+i],desired[start+i]))list[start+i]=desired[start+i];
        for(int i=oldCount;i>newCount;i--)list.RemoveAt(start+i-1);
        for(int i=oldCount;i<newCount;i++)list.Insert(start+i,desired[start+i]);
    }
}
