using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AIHub {
 internal sealed partial class Hub {
    // Shared by the verdict, four primary measurements and ten diagnostics.
    sealed class Tone {
        internal readonly Brush Fill, Edge, Ink, Badge;
        internal readonly string Mark;
        internal Tone(string fill,string edge,string ink,string mark){
            Fill=ColorOf(fill);Edge=ColorOf(edge);Ink=ColorOf(ink);Mark=mark;
            Badge=ColorOf("#26"+ink.Substring(1));
        }
    }
    static readonly Tone Passed =new Tone("#10392C","#27674F","#83EDB9","\uE73E");
    static readonly Tone Blocked=new Tone("#451F29","#8C3E50","#FFA0AD","\uE711");
    static readonly Tone Warning=new Tone("#3A2D19","#775728","#FFD188","\uE7BA");
    static readonly Tone Unknown=new Tone("#3A2D19","#775728","#FFD188","\uE897");
    static readonly Tone Info   =new Tone("#192E45","#385A7A","#A4D2FF","\uE946");
    static readonly Tone Checking=new Tone("#192E45","#385A7A","#A4D2FF","\uE72C");
    static readonly Tone Skipped=new Tone("#1B242E","#334250","#BAC9D7","\u2014");
    static TextBlock StatusMark(double size){
        return new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=size,
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
    }
    static void SetMark(TextBlock mark,Tone tone){
        // A horizontal dash distinguishes a skipped test from a failure.
        mark.FontFamily=new FontFamily(tone==Skipped ? "Segoe UI" : "Segoe MDL2 Assets");
        mark.Text=tone.Mark;
        mark.Foreground=tone.Ink;
    }
    readonly Button[] cards=new Button[Findings.Keys.Length];
    readonly TextBlock[] statuses=new TextBlock[Findings.Keys.Length];
    readonly TextBlock[] marks=new TextBlock[Findings.Keys.Length];
    readonly Border[] badges=new Border[Findings.Keys.Length];
    readonly Tone[] tones=new Tone[Findings.Keys.Length];
    Findings current;
    void SetupPanel(){
        for(int i=0;i<cards.Length;i++){
            int index=i;
            var b=new Button{Padding=new Thickness(9,2,9,2),Margin=new Thickness(4),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            var row=new DockPanel();
            marks[i]=StatusMark(12);
            badges[i]=new Border{Width=24,Height=24,CornerRadius=new CornerRadius(12),Child=marks[i],
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,9,0)};
            row.Children.Add(badges[i]);
            var contents=new StackPanel();
            var label=new TextBlock{Text=Findings.Names[i],FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis};
            var description=new TextBlock{FontSize=12,FontWeight=FontWeights.Normal,Margin=new Thickness(0,1,0,0)};
            contents.Children.Add(label);contents.Children.Add(description);
            row.Children.Add(contents);b.Content=row;
            AutomationProperties.SetAutomationId(b,"Diag_"+Findings.Keys[i]);
            b.Click+=(s,e)=>SelectDetail(index); b.GotKeyboardFocus+=(s,e)=>SelectDetail(index);
            UI<UniformGrid>("Diagnostics").Children.Add(b);
            cards[i]=b;statuses[i]=description;
        }
        ShowDetails(null,true);
    }
    void SelectDetail(int index){
        for(int i=0;i<cards.Length;i++){
            cards[i].BorderBrush=i==index?tones[i].Ink:tones[i].Edge;
            cards[i].BorderThickness=new Thickness(i==index?2:1);
        }
        if(current!=null && index>=0){
            var line=Text("DetailReason");
            line.Text=Findings.Names[index]+"   /   "+current.Get(Findings.Keys[index]).Text;
            line.ToolTip=line.Text;
        }
    }
    void ShowDetails(Findings info,bool running){
        current=info;if(info==null)Text("Totals").Text=running?"Checking 14 results...":"Check again to refresh";
        int first=-1,weight=0;
        for(int i=0;i<cards.Length;i++){
            string key=Findings.Keys[i];
            var row=info==null?null:info.Get(key);
            string state=row==null?(running?"wait":"skip"):row.State;
            string title;
            Tone tone;
            int priority=0;
            switch(state){
              case "pass": title=key=="fingerprint"?"Local info":"Passed";tone=key=="fingerprint"?Info:Passed;break;
              case "info": title=key=="stability"?"Collecting":"Info";tone=Info;break;
              case "block":title="Blocked";tone=Blocked;priority=4;break;
              case "warn":title="Warning";tone=Warning;priority=2;break;
              case "unknown":title=key=="core"?"Unverified":"Unavailable";tone=Unknown;priority=key=="core"?3:1;break;
              case "wait":title="Checking...";tone=Checking;break;
              default:title="Skipped";tone=Skipped;break;
            }
            if(priority>weight){weight=priority;first=i;}
            tones[i]=tone;
            statuses[i].Text=title;statuses[i].Foreground=tone.Ink;
            SetMark(marks[i],tone);badges[i].Background=tone.Badge;
            cards[i].Background=tone.Fill;
            cards[i].IsEnabled=info!=null;
            string help=row==null?title:row.Text;
            cards[i].ToolTip=Findings.Names[i]+"   /   "+help;
            AutomationProperties.SetName(cards[i],Findings.Names[i]+"  "+title);
            AutomationProperties.SetHelpText(cards[i],help);
        }
        Text("DetailReason").ToolTip=null;
        Text("DetailReason").Text=info==null?(running?"Local checks run before online diagnostics.":"Run a new check to refresh these results."):"Select a diagnostic to see its result.";
        SelectDetail(first);
    }
 }
}

