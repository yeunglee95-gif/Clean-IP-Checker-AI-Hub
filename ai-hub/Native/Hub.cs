using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("AI Hub")]
[assembly: AssemblyProduct("AI Hub")]
[assembly: AssemblyDescription("Local Windows launcher with a pre-launch connection check")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace AIHub {
 public sealed class Item {
    public string name {get;set;} public string kind {get;set;} public string target {get;set;}
    public string note {get;set;} public string group {get;set;} public bool? enabled {get;set;}
 }
 public sealed class Server { public string ip {get;set;} }
 public sealed class Catalog { public Item[] items {get;set;} }
 public sealed class Rules { public Server[] exits {get;set;} }

 internal sealed partial class Hub {
    static readonly string Dir=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Home=Path.GetFullPath(Path.Combine(Dir,".."));
    static readonly string ClashPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Clash Verge","clash-verge.exe");
    static readonly string[] Labels={"TUN adapter","Network route","Public IPv4","Country"};
    static readonly Dictionary<string,string> Brands=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
        {"Claude","claude"},{"ChatGPT","chatgpt-app"},{"Claude Code","claude-code"},{"Codex","codex"},
        {"claude.ai","claude-ai"},{"Claude Console","claude-console"},{"chatgpt.com","chatgpt"},{"OpenAI Platform","openai-platform"},{"Orca","orca"}
    };
    internal Window Win;
    readonly List<Button> tiles=new List<Button>();
    readonly TextBlock[] values=new TextBlock[4];
    readonly DispatcherTimer expiry = new DispatcherTimer();
    int generation;
    bool closed, busy, ready;
    string[] approved = new string[0];
    T UI<T>(string key) where T:FrameworkElement {return (T)Win.FindName(key);}
    TextBlock Text(string key){return UI<TextBlock>(key);}
    static Brush ColorOf(string hex){return (Brush)new BrushConverter().ConvertFromString(hex);}
    static T Read<T>(string file){
        var path=Path.Combine(Home,file);
        if(new FileInfo(path).Length>524288) throw new InvalidDataException();
        return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path));
    }
    static string[] ReadRules(){
        var result=Read<Rules>("exits.json").exits.Select(x=>x.ip.Trim()).Distinct().ToArray();
        foreach(var ip in result){
            IPAddress a;
            if(!IPAddress.TryParse(ip,out a)||a.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork||a.ToString()!=ip)
                throw new InvalidDataException();
        }
        if(result.Length==0)throw new InvalidDataException();
        return result;
    }
    // Only the latest local result. Never write addresses, URLs or command lines.
    static void Status(string value){
        try{File.WriteAllText(Path.Combine(Dir,"status.txt"),DateTime.Now.ToString("s")+"  "+value+Environment.NewLine);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    [STAThread] public static int Main(){
        try {
            var app=new Application();
            var hub=new Hub();
            return app.Run(hub.Win);
        }catch(Exception e){
            Status("Startup failed: "+e.GetBaseException().GetType().Name);
            MessageBox.Show("AI Hub could not open. "+e.GetBaseException().Message,"AI Hub",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
    internal Hub(){
        var asm=Assembly.GetExecutingAssembly();
        using(var stream=asm.GetManifestResourceStream("Window.xaml")) Win=(Window)XamlReader.Load(stream);
        using(var stream=asm.GetManifestResourceStream("ai-hub.ico")){
            var image=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames.OrderByDescending(f=>f.PixelWidth).First();
            Win.Icon=image; UI<Image>("Logo").Source=image;
        }
        Win.Height=Math.Min(Win.Height,SystemParameters.WorkArea.Height-22);
        Win.Width=Math.Min(Win.Width,SystemParameters.WorkArea.Width-22);
        for(int i=0;i<4;i++){
            var p=new StackPanel{Margin=new Thickness(0,0,9,0)};
            p.Children.Add(new TextBlock{Text=Labels[i],FontSize=13,Foreground=ColorOf("#ABBDCB")});
            values[i]=new TextBlock{Text="Waiting",FontSize=15,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,4,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
            p.Children.Add(values[i]); UI<UniformGrid>("Checks").Children.Add(p);
        }
        UI<Button>("Clash").IsEnabled=File.Exists(ClashPath);
        UI<Button>("Clash").Click+=(s,e)=>{
            try{ Process.Start(new ProcessStartInfo(ClashPath){UseShellExecute=true}); }
            catch(Exception ex){MessageBox.Show(Win,ex.Message,"Clash Verge");}
        };
        UI<Button>("Again").Click+=(s,e)=>Run(null);
        expiry.Interval=TimeSpan.FromMinutes(2);
        expiry.Tick+=(s,e)=>Invalidate("The previous check expired. Choose Check again.");
        Win.Closed+=(s,e)=>{closed=true;expiry.Stop();NetworkChange.NetworkAddressChanged-=NetworkChanged;};
        Win.ContentRendered+=(s,e)=>{
            Status("Window shown");
            try{NetworkChange.NetworkAddressChanged+=NetworkChanged;}catch{}
            Run(null);
        };
        SetupEditor(); BuildTiles();
    }
    void NetworkChanged(object s,EventArgs e){
        if(!closed)Win.Dispatcher.BeginInvoke(new Action(()=>{if(!closed) Invalidate("The network changed. Choose Check again.");}));
    }
    void Invalidate(string message){
        generation++; expiry.Stop(); SetEnabled(false,false);
        Banner("Check required",message,0);
        foreach(var v in values){v.Text="Not checked";v.Foreground=ColorOf("#AAB9C8");}
        Text("Stamp").Text="";Status("Window shown | Recheck required");
    }
    void BuildTiles(){
        var panel=UI<StackPanel>("Groups"); panel.Children.Clear(); tiles.Clear();
        try{
            var items=Read<Catalog>("apps.json").items.Where(i=>i!=null&&i.enabled!=false&&!String.IsNullOrWhiteSpace(i.name)&&!String.IsNullOrWhiteSpace(i.target)&&!String.IsNullOrWhiteSpace(i.kind)).ToArray();
            if(items.Length>150)throw new InvalidDataException();
            if(items.Length==0){panel.Children.Add(new TextBlock {Text="Choose Add or drop an app or link here to get started.",FontSize=15});return;} var top=new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition());top.ColumnDefinitions.Add(new ColumnDefinition());
            panel.Children.Add(top);
            int index=0;
            foreach(var group in items.GroupBy(i=>String.IsNullOrWhiteSpace(i.group)?"Apps":i.group)){
                var box=new StackPanel{Margin=new Thickness(0,0,0,11)};
                if(index<2 && group.Count()<=2 && items.GroupBy(a=>a.group).Take(2).All(g=>g.Count()<=2)){Grid.SetColumn(box,index++);top.Children.Add(box);}
                else {index=2;panel.Children.Add(box);}
                box.Children.Add(new TextBlock{Text=group.Key,Style=(Style)Win.FindResource("Heading")});
                var rows=new UniformGrid{Columns=box.Parent==top?2:4};
                foreach(var item in group)rows.Children.Add(Tile(item));
                box.Children.Add(rows);
            }
        }catch{Text("Footer").Text="Could not load apps.json. Check your app list and reopen AI Hub.";}
    }
    Button Tile(Item item){
        string problem;
        try{problem=Targets.Unavailable(item.kind,item.target);}catch{problem="Unavailable";}
        var b=new Button{IsEnabled=false,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(12,12,10,12),Margin=new Thickness(4),MinHeight=76,Tag=item};
        AutomationProperties.SetName(b,item.name);
        ToolTipService.SetShowOnDisabled(b,true);
        b.ToolTip=problem??item.target;
        var row=new DockPanel{VerticalAlignment=VerticalAlignment.Center};
        string asset;
        if(item.kind=="exe" && problem==null){ AddLocalIcon(row,item.target); } else if(Brands.TryGetValue(item.name,out asset)){
            try{
                var uri=new Uri(Path.Combine(Home,"assets","brand",asset+"-22.png"));
                var bitmap=new BitmapImage(uri);
                var logo=new Image{Source=bitmap,Width=24,Height=24,Margin=new Thickness(0,0,11,0),VerticalAlignment=VerticalAlignment.Center};
                RenderOptions.SetBitmapScalingMode(logo,BitmapScalingMode.HighQuality);
                row.Children.Add(logo);
            }catch{}
        }
        var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        label.Children.Add(new TextBlock{Text=item.name,FontSize=14,TextTrimming=TextTrimming.CharacterEllipsis});
        label.Children.Add(new TextBlock{Text=problem==null?(item.note??item.kind):"Unavailable",FontSize=12,Margin=new Thickness(0,3,0,0),FontWeight=FontWeights.Normal,Foreground=ColorOf(problem==null?"#BAC9D6":"#F1C17C"),TextTrimming=TextTrimming.CharacterEllipsis});
        row.Children.Add(label);b.Content=row;
        AddRemoveMenu(b,item); if(problem==null){b.IsEnabled=ready&&!busy;tiles.Add(b);b.Click+=(s,e)=>{if(ready&&!busy)Run(item);};}
        return b;
    }
    void SetEnabled(bool running,bool ok){
        busy=running;ready=ok&&!running;
        foreach(var b in tiles)b.IsEnabled=ready;
        UI<Button>("Again").IsEnabled=!running;
        UI<Button>("Again").Content=running?"Checking...":"Check again";
    }
    void Banner(string title,string reason,int mode){
        Text("Verdict").Text=title;Text("Reason").Text=reason;
        UI<Border>("Badge").Background=ColorOf(mode==1?"#1A4238":mode==0?"#453621":"#243B50");
        Text("Glyph").Text=mode==1?"\uE73E":mode==0?"\uE72E":"\uE72C";
        Text("Glyph").Foreground=ColorOf(mode==1?"#85E6BD":mode==0?"#FFD18A":"#94CCFF");
    }
    async void Run(Item requested){
        if(busy||closed)return;
        int ticket=++generation;
        expiry.Stop();SetEnabled(true,false);
        Banner(requested==null?"Checking your connection":"Checking before opening "+requested.name,"Verifying the tunnel, approved IPv4 address and US location.",2);
        Text("Stamp").Text="";
        foreach(var v in values){v.Text="Checking...";v.Foreground=ColorOf("#BBD4EE");}
        try{
            approved=ReadRules();
            Text("Approved").Text="Approved US exit   "+String.Join("   /   ",approved);
            Text("Approved").ToolTip=Text("Approved").Text;
        }catch{
            Text("Approved").Text="No valid approved IPv4 address";
            Invalidate("Check exits.json and try again.");return;
        }
        try{
            var snapshot=approved;
            var check=Task.Run(()=>Gate.Check(snapshot));
            if(await Task.WhenAny(check,Task.Delay(18000))!=check){
                if(ticket==generation&&!closed)Invalidate("The network check timed out. Check Clash Verge and try again.");
                return;
            }
            if(ticket!=generation||closed)return;
            GateResult r=await check;
            if(!snapshot.SequenceEqual(ReadRules())){Invalidate("Approved addresses changed. Choose Check again.");return;}
            string[] val={r.Adapter,r.Route,r.Ip,r.Country};
            bool[] good={r.AdapterOk,r.RouteOk,r.IpOk,r.CountryOk};
            bool ok=r.Pass&&good.All(x=>x)&&snapshot.Contains(r.Ip);
            for(int i=0;i<4;i++){
                values[i].Text=val[i];values[i].ToolTip=val[i];
                values[i].Foreground=ColorOf(good[i]?"#87E4C2":val[i]=="Not checked"?"#A5B4C2":"#FFD18A");
            }
            Text("Stamp").Text="Checked at "+DateTime.Now.ToString("T");
            Banner(ok?"Ready to launch":"Launch blocked",ok?"Your approved US exit is active. Select an app to verify again and open it.":r.Reason,ok?1:0);
            SetEnabled(false,ok);
            Status("Window shown | "+(ok?"Passed":"Blocked")+" | adapter="+r.AdapterOk+" route="+r.RouteOk+" approved="+r.IpOk+" country="+r.CountryOk+" | available tiles="+tiles.Count);
            if(!ok)return;
            expiry.Start();
            if(requested!=null){
                try{Targets.Open(requested.kind,requested.target);}
                catch(Exception ex){MessageBox.Show(Win,ex.Message,"Could not open "+requested.name,MessageBoxButton.OK,MessageBoxImage.Warning);}
            }
        }catch{if(ticket==generation&&!closed)Invalidate("The connection could not be verified. Check Clash Verge and try again.");}
    }
 }
}

