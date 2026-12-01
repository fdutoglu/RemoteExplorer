using System.Text.Json;
using System.Text.RegularExpressions;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace RemoteExplorer;
public sealed record Favorite(string Host,string Path) { public override string ToString()=> $"{Host} · {Path}"; }
public sealed class HostSettings
{
    public const string Local="This computer";
    public List<string> Hosts {get;set;}=[];
    public Dictionary<string,string> DeviceNames {get;set;}=new();
    public string DisplayName(string host)=>DeviceNames!=null&&DeviceNames.TryGetValue(host,out var name)&&!string.IsNullOrWhiteSpace(name)?name:host;
    public void SetDeviceName(string host,string? name){DeviceNames??=new();name=name?.Trim();if(string.IsNullOrEmpty(name))DeviceNames.Remove(host);else DeviceNames[host]=name;}

    public List<Favorite> Favorites {get;set;}=[];
    public int ParallelTransfers {get;set;}=2;
    public bool VerifyTransfers {get;set;}=true;
    public bool PreserveMetadata {get;set;}=false;
    public bool ShowHidden {get;set;}=true;
    public List<int> DiscoveryPorts {get;set;}=[22];
    public int LeftThumbnailSize {get;set;}=112;
    public int RightThumbnailSize {get;set;}=112;
    public bool EnableThumbnails {get;set;}=true;
    public int ThumbnailCacheMiB {get;set;}=256;
    public int ThumbnailCacheDays {get;set;}=30;
    public bool LeftGrid {get;set;}
    public bool RightGrid {get;set;}
    public string Theme {get;set;}="System";
    public double WindowWidth {get;set;}=1280;
    public double WindowHeight {get;set;}=830;
    public bool SidebarVisible {get;set;}=true;
    public double DrawerHeight {get;set;}=245;
    static string SettingsPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RemoteExplorer","settings.json");
    public static HostSettings Load()=>Load(SettingsPath);
    internal static HostSettings Load(string path){try{return JsonSerializer.Deserialize<HostSettings>(File.ReadAllText(path))??new();}catch{return new();}}
    public void Save()=>Save(SettingsPath);
    internal void Save(string path){Directory.CreateDirectory(Path.GetDirectoryName(path)!);var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(tmp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));File.Move(tmp,path,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}}
    public static IEnumerable<string> ConfigHosts()=>ConfigHosts(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    internal static IEnumerable<string> ConfigHosts(string home){var root=Path.Combine(home,".ssh");var seen=new HashSet<string>(StringComparer.Ordinal);var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);void Read(string path,int depth){if(depth>12||!seen.Add(Path.GetFullPath(path))||!File.Exists(path))return;try{foreach(var line in File.ReadLines(path)){var tokens=Regex.Matches(line.Trim(),"\"([^\"]*)\"|'([^']*)'|[^\\s=]+").Select(m=>m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Success?m.Groups[2].Value:m.Value).TakeWhile(t=>!t.StartsWith('#')).ToArray();if(tokens.Length<2)continue;if(tokens[0].Equals("Host",StringComparison.OrdinalIgnoreCase))foreach(var host in tokens.Skip(1)){if(!host.Contains('*')&&!host.Contains('?')&&!host.StartsWith('!')&&!host.Any(char.IsWhiteSpace))result.Add(host);}else if(tokens[0].Equals("Include",StringComparison.OrdinalIgnoreCase))foreach(var pattern in tokens.Skip(1)){var p=pattern.StartsWith("~/")?Path.Combine(home,pattern[2..]):Path.IsPathRooted(pattern)?pattern:Path.Combine(root,pattern);var dir=Path.GetDirectoryName(p);if(dir!=null&&Directory.Exists(dir))foreach(var file in Directory.EnumerateFiles(dir,Path.GetFileName(p)).Order())Read(file,depth+1);}}}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}}Read(Path.Combine(root,"config"),0);return result.Order(StringComparer.OrdinalIgnoreCase);}
    // Explicit opt-in: probe configured ports on directly attached IPv4 /24 ranges. No login attempt.
    public static async Task<string[]> Discover(IEnumerable<int> ports,CancellationToken ct){var scanPorts=ports.Where(p=>p>=1&&p<=65535).Distinct().Take(32).ToArray();var candidates=new HashSet<string>();foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){if(nic.OperationalStatus!=OperationalStatus.Up||nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)continue;foreach(var ua in nic.GetIPProperties().UnicastAddresses){if(ua.Address.AddressFamily!=AddressFamily.InterNetwork||ua.IPv4Mask==null)continue;var a=ua.Address.GetAddressBytes();var m=ua.IPv4Mask.GetAddressBytes();if(a[0]==127||a[0]==169&&a[1]==254||m[0]!=255||m[1]!=255||m[2]!=255)continue;for(int i=1;i<255;i++){if(i==a[3]||(i&m[3])!=(a[3]&m[3])||(i&(~m[3]&255))==0||(i&(~m[3]&255))==(~m[3]&255))continue;candidates.Add($"{a[0]}.{a[1]}.{a[2]}.{i}");if(candidates.Count>=1024)break;}}}var found=new System.Collections.Concurrent.ConcurrentBag<string>();var advertised=new HashSet<(string ip,int port)>();
        static string Endpoint(string ip,int port)=>port==22?ip:$"ssh://{ip}:{port}";
        try { var hosts=await Zeroconf.ZeroconfResolver.ResolveAsync("_ssh._tcp.local.",scanTime:TimeSpan.FromSeconds(3),retries:1,cancellationToken:ct);
            foreach(var h in hosts) if(IPAddress.TryParse(h.IPAddress,out var ip)&&ip.AddressFamily==AddressFamily.InterNetwork)foreach(var service in h.Services.Values)if(service.Port is >=1 and <=65535)advertised.Add((ip.ToString(),service.Port));
        }catch(Exception) when(!ct.IsCancellationRequested) { }
        ct.ThrowIfCancellationRequested();await Parallel.ForEachAsync(candidates.SelectMany(ip=>scanPorts.Select(port=>(ip,port))).Concat(advertised).Distinct(),new ParallelOptions{MaxDegreeOfParallelism=64,CancellationToken=ct},async(item,token)=>{if(await ProbeSsh(IPAddress.Parse(item.ip),item.port,token))found.Add(Endpoint(item.ip,item.port));});return found.Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();}

    internal static async Task<bool> ProbeSsh(IPAddress ip,int port,CancellationToken token){
        using var tcp=new TcpClient();using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(1500);
        try{await tcp.ConnectAsync(ip,port,timeout.Token);var stream=tcp.GetStream();var data=new byte[1024];int used=0;
            while(used<data.Length){var n=await stream.ReadAsync(data.AsMemory(used),timeout.Token);if(n==0)break;used+=n;
                var banner=System.Text.Encoding.ASCII.GetString(data,0,used);if(banner.Split('\n').Any(line=>line.StartsWith("SSH-2.0-",StringComparison.Ordinal)||line.StartsWith("SSH-1.99-",StringComparison.Ordinal)))return true;}
        }catch(SocketException){}catch(IOException){}catch(OperationCanceledException)when(!token.IsCancellationRequested){}
        token.ThrowIfCancellationRequested();return false;
    }
}
