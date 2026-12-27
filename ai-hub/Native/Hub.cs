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
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("AI Hub")]
[assembly: AssemblyProduct("AI Hub")]
[assembly: AssemblyDescription("Local Windows launcher with a pre-launch connection check")]
[assembly: AssemblyVersion("1.3.12.0")]

namespace AIHub {
 public sealed class Item {
    public string name {get;set;} public string kind {get;set;} public string target {get;set;}
    public string note {get;set;} public string group {get;set;} public bool? enabled {get;set;}
    public string cwd {get;set;}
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
    static string BrandFor(Item item){
        string key=null, target=item.target??"";
        if(Regex.IsMatch(target,@"OpenAI\.Codex_.*!App",RegexOptions.IgnoreCase))key="chatgpt-app";
        else if(Regex.IsMatch(target,@"Claude_pzs8sxrjxfjjc",RegexOptions.IgnoreCase))key="claude";
        else if(item.kind=="cli"&&target.Equals("claude",StringComparison.OrdinalIgnoreCase))key="claude-code";
        else if(item.kind=="cli"&&target.Equals("codex",StringComparison.OrdinalIgnoreCase))key="codex";
        else if(Regex.IsMatch(target,@"Orca\.exe$",RegexOptions.IgnoreCase))key="orca";
        else if(Regex.IsMatch(target,@"^https://claude\.ai(?:/|$)",RegexOptions.IgnoreCase))key="claude-ai";
        else if(target.IndexOf("console.anthropic.com",StringComparison.OrdinalIgnoreCase)>=0)key="claude-console";
        else if(Regex.IsMatch(target,@"^https://chatgpt\.com(?:/|$)",RegexOptions.IgnoreCase))key="chatgpt";
        else if(target.IndexOf("platform.openai.com",StringComparison.OrdinalIgnoreCase)>=0)key="openai-platform";
        if(key!=null)return key;
        string asset;
        return Brands.TryGetValue(item.name??"",out asset)?asset:null;
    }
    static string BrandColor(string name){
        string[] palette={"#2F6F8F","#3B7A5A","#8A5A2F","#5A4A8F","#8F3B5A","#2F5A8F","#5A6F2F","#6F2F6F"};
        int sum=0;foreach(char c in (name??""))sum+=c;
        return palette[Math.Abs(sum)%palette.Length];
    }
    internal Window Win;
    readonly List<Button> tiles=new List<Button>();
    readonly TextBlock[] values=new TextBlock[4];
    readonly TextBlock[] checkMarks=new TextBlock[4];
    readonly RotateTransform spin=new RotateTransform();
    const int ManualFeedbackMs=850;
    int generation,checkNumber;
    System.Threading.CancellationTokenSource pending;
    void StopCheck(){if(pending!=null){pending.Cancel();pending=null;}}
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
            // No explicit AppUserModelID: the existing taskbar pin is registered
            // under the executable path, so the window must use that same identity.
            // Raw csc output has no TargetFramework attribute, so .NET otherwise
            // negotiates legacy TLS with some Cloudflare-fronted hosts (Anthropic).
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            using(var single=new SingleWindow()){
            if(!single.Enter())return 0;
            var app=new Application();
            app.DispatcherUnhandledException+=(s,e)=>{
                try{
                    Status("UI error: "+e.Exception.GetBaseException().GetType().Name);
                    MessageBox.Show("AI Hub hit an error: "+e.Exception.GetBaseException().Message,"AI Hub",MessageBoxButton.OK,MessageBoxImage.Error);
                    e.Handled=true;
                }catch{}
            };
            var hub=new Hub();
            single.Attach(hub.Win);return app.Run(hub.Win);}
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
        for(int i=0;i<4;i++){
            var p=new StackPanel{Margin=new Thickness(0,0,9,0)};
            p.Children.Add(new TextBlock{Text=Labels[i],FontSize=13,Foreground=ColorOf("#CBD6E2")});
            var row=new DockPanel{Margin=new Thickness(0,2,0,0)};
            checkMarks[i]=StatusMark(12);checkMarks[i].Margin=new Thickness(0,0,7,0);
            values[i]=new TextBlock{FontSize=15,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis};
            row.Children.Add(checkMarks[i]); row.Children.Add(values[i]);
            p.Children.Add(row); UI<UniformGrid>("Checks").Children.Add(p);
            SetMeasurement(i,"Checking...",Checking);
        }
        UI<Button>("Clash").IsEnabled=File.Exists(ClashPath);
        UI<Button>("Clash").Click+=(s,e)=>{
            try{ Process.Start(new ProcessStartInfo(ClashPath){UseShellExecute=true}); }
            catch(Exception ex){MessageBox.Show(Win,ex.Message,"Clash Verge");}
        };
        Text("Glyph").RenderTransformOrigin=new Point(.5,.5);
        Text("Glyph").RenderTransform=spin;
        UI<Button>("Again").Click+=(s,e)=>Run(null,true);
        // A passing result stays displayed until a network change, a manual
        // recheck or a tile launch. Every launch still runs its own fresh check.
        Win.Closed+=(s,e)=>{closed=true;StopCheck();NetworkChange.NetworkAddressChanged-=NetworkChanged;};
        Win.ContentRendered+=(s,e)=>{
            Status("Window shown");
            try{NetworkChange.NetworkAddressChanged+=NetworkChanged;}catch{}
            Run(null);
        };
        // A source ZIP contains examples only. Never replace an existing catalog.
        string apps=Path.Combine(Home,"apps.json"), example=Path.Combine(Home,"apps.example.json");
        if(!File.Exists(apps) && File.Exists(example)){
            try{File.Copy(example,apps,false);}
            catch(IOException){} catch(UnauthorizedAccessException){}
        }
        SetupLayout(); SetupPanel(); SetupEditor(); BuildTiles();
    }
    void NetworkChanged(object s,EventArgs e){
        if(!closed)Win.Dispatcher.BeginInvoke(new Action(()=>{if(!closed) Invalidate("The network changed. Choose Check again.");}));
    }
    void Invalidate(string message){
        generation++; StopCheck(); SetEnabled(false,false); ShowDetails(null,false);
        Banner("Check required",message,Blocked);
        for(int i=0;i<values.Length;i++)SetMeasurement(i,"Not checked",Skipped);
        Text("Stamp").Text="New check required";Status("Window shown | Recheck required");
    }
    Button Tile(Item item){
        string problem;
        try{problem=Targets.Unavailable(item.kind,item.target,item.cwd);}catch{problem="Unavailable";}
        var b=new Button{IsEnabled=false,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(10,4,34,4),Margin=new Thickness(5),MinHeight=52,Tag=item};
        AutomationProperties.SetName(b,item.name);
        ToolTipService.SetShowOnDisabled(b,true);
        string subtitle=!String.IsNullOrWhiteSpace(item.note)?item.note:(!String.IsNullOrWhiteSpace(item.group)?item.group:item.kind);
        b.ToolTip=problem==null?item.name+"  /  "+subtitle+"  /  "+item.kind:item.name+"  /  "+problem;
        var row=new DockPanel{VerticalAlignment=VerticalAlignment.Center};
        if(item.kind=="exe" && problem==null)AddLocalIcon(row,item.target);
        string brand=BrandFor(item);
        if(row.Children.Count==0 && brand!=null){
            try{
                var uri=new Uri(Path.Combine(Home,"assets","brand",brand+"-22.png"));
                var bitmap=new BitmapImage(uri);
                var logo=new Image{Source=bitmap,Width=21,Height=21,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
                RenderOptions.SetBitmapScalingMode(logo,BitmapScalingMode.HighQuality);
                row.Children.Add(logo);
            }catch{}
        }
        if(row.Children.Count==0){
            var plate=new Border{Width=28,Height=28,CornerRadius=new CornerRadius(7),Background=ColorOf(BrandColor(item.name)),Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
            plate.Child=new TextBlock{Text=item.name.Substring(0,1).ToUpperInvariant(),FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(plate);
        }
        var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        label.Children.Add(new TextBlock{Text=item.name,FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis});
        label.Children.Add(new TextBlock{Text=problem==null?subtitle:"Unavailable",FontSize=12,Margin=new Thickness(0,3,0,0),FontWeight=FontWeights.Normal,Foreground=ColorOf(problem==null?"#BAC9D6":"#F1C17C"),TextTrimming=TextTrimming.CharacterEllipsis});
        row.Children.Add(label);b.Content=row;
         if(problem==null){b.IsEnabled=ready&&!busy;tiles.Add(b);b.Click+=(s,e)=>{if(ready&&!busy)Run(item);};}
        return b;
    }
    void SetEnabled(bool running,bool ok){
        busy=running;ready=ok&&!running;UI<Button>("Exits").IsEnabled=!running;
        foreach(var b in tiles)b.IsEnabled=ready;
        UI<Button>("Again").IsEnabled=!running;
        UI<Button>("Again").Content=running?"Checking...":"Check again";
        DoubleAnimation turn=null;
        if(running && SystemParameters.ClientAreaAnimation)
            turn=new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(800)){RepeatBehavior=RepeatBehavior.Forever};
        spin.BeginAnimation(RotateTransform.AngleProperty,turn);
    }
    void SetMeasurement(int index,string value,Tone tone){
        var field=values[index];
        field.Text=value;
        field.Foreground=tone.Ink;
        SetMark(checkMarks[index],tone);
        string summary=Labels[index]+"   /   "+(tone==Blocked?"Blocked   /   ":tone==Passed?"Passed   /   ":"")+value;
        field.ToolTip=summary;
        AutomationProperties.SetName(field,summary);
    }
    void Banner(string title,string reason,Tone tone,bool warnings=false){
        Text("Verdict").Text=title;Text("Reason").Text=reason; Text("Reason").ToolTip=reason; Text("Verdict").ToolTip=title;
        var panel=UI<Border>("StatusPanel");
        panel.Background=tone.Fill;panel.BorderBrush=tone.Edge;
        UI<Border>("CheckDivider").BorderBrush=tone.Edge;
        Text("Verdict").Foreground=tone.Ink;
        var icon=warnings?Warning:tone;
        UI<Border>("Badge").Background=icon.Badge;
        Text("Glyph").Text=tone==Blocked?"\uE72E":icon.Mark;
        Text("Glyph").Foreground=icon.Ink;
    }
    void PresentResults(GateResult r,bool ok){
        string[] val={r.Adapter,r.Route,r.Ip,r.Country};
        bool[] good={r.AdapterOk,r.RouteOk,r.IpOk,r.CountryOk};
        for(int i=0;i<4;i++)
            SetMeasurement(i,val[i],good[i]?Passed:val[i]=="Not checked"?Skipped:Blocked);
        Text("Stamp").Text="Check #"+checkNumber+"   \u00B7   "+DateTime.Now.ToString("T");
        ShowDetails(r.Details,false); Totals(r);
        bool warnings=ok && r.Details.Incomplete();
        Banner(ok?(warnings?"Ready with warnings":"Ready to launch"):"Launch blocked",r.Reason,ok?Passed:Blocked,warnings);
    }
    async void Run(Item requested,bool manual=false){
        if(busy||closed)return;
        int ticket=++generation;
        checkNumber++;
        SetEnabled(true,false);ShowDetails(null,true);
        Banner(requested==null?"Checking your connection":"Checking before opening "+requested.name,"Verifying the tunnel, approved IPv4 address and US location.",Checking);
        Text("Stamp").Text="Check #"+checkNumber+"   \u00B7   In progress";
        for(int i=0;i<values.Length;i++)SetMeasurement(i,"Checking...",Checking);
        // A local failure can finish within one frame. Let a manual refresh
        // render while the real check runs. Never hold up a tile launch.
        Task feedback=manual && requested==null ? Task.Delay(ManualFeedbackMs) : null;
        try{approved=ReadRules();}
        catch{approved=new string[0];}
        if(approved.Length==0){
            Text("Approved").Text="No valid approved IPv4 address";
            Text("Approved").ToolTip=null;
            if(feedback!=null)await feedback;
            if(ticket!=generation||closed)return;
            Invalidate("Choose Exits to add your own US VPS public IPv4 address, then select Save and check.");return;
        }
        Text("Approved").Text="Approved US exit   "+String.Join("   /   ",approved);
        Text("Approved").ToolTip=Text("Approved").Text;
        try{
            var snapshot=approved;
            var source=new System.Threading.CancellationTokenSource(21000);
            pending=source;
            var token=source.Token;
            var check=Task.Run(()=>Gate.Check(snapshot,token));
            if(await Task.WhenAny(check,Task.Delay(22000))!=check){
                if(ticket==generation&&!closed)Invalidate("The network check timed out. Check Clash Verge and try again.");
                return;
            }
            if(feedback!=null)await feedback;
            if(ticket!=generation||closed)return;
            GateResult r=await check;
            if(token.IsCancellationRequested){
                r.Pass=false;
                if(String.IsNullOrEmpty(r.Reason)||r.Reason.StartsWith("Check cancelled"))r.Reason="The network check timed out. Completed local results are still shown.";
            }
            pending=null;source.Dispose();
            if(!snapshot.SequenceEqual(ReadRules())){Invalidate("Approved addresses changed. Choose Check again.");return;}
            bool[] good={r.AdapterOk,r.RouteOk,r.IpOk,r.CountryOk};
            bool ok=r.Pass&&good.All(x=>x)&&snapshot.Contains(r.Ip);
            PresentResults(r,ok);
            SetEnabled(false,ok);
            Status("Window shown | "+(ok?"Passed":"Blocked")+" | adapter="+r.AdapterOk+" route="+r.RouteOk+" approved="+r.IpOk+" country="+r.CountryOk+" | available tiles="+tiles.Count);
            if(!ok)return;
            if(requested!=null){
                try{Targets.Open(requested.kind,requested.target,requested.cwd);}
                catch(Exception ex){MessageBox.Show(Win,ex.Message,"Could not open "+requested.name,MessageBoxButton.OK,MessageBoxImage.Warning);}
            }
        }catch{if(ticket==generation&&!closed)Invalidate("The connection could not be verified. Check Clash Verge and try again.");}
    }
 }
}




