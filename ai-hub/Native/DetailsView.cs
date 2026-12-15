using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace AIHub {
 internal sealed partial class Hub {
    readonly Button[] cards=new Button[Findings.Keys.Length];
    readonly TextBlock[] statuses=new TextBlock[Findings.Keys.Length];
    int selected=-1;
    Findings current;
    void SetupPanel(){
        for(int i=0;i<cards.Length;i++){
            int index=i;
            var b=new Button{Padding=new Thickness(9,6,9,7),Margin=new Thickness(3),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            var contents=new StackPanel();
            var label=new TextBlock{Text=Findings.Names[i],FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis};
            var description=new TextBlock{FontSize=12,Margin=new Thickness(0,1,0,0)};
            contents.Children.Add(label);contents.Children.Add(description);
            b.Content=contents;
            AutomationProperties.SetAutomationId(b,"Diag_"+Findings.Keys[i]);
            b.Click+=(s,e)=>SelectDetail(index); b.GotKeyboardFocus+=(s,e)=>SelectDetail(index);
            UI<UniformGrid>("Diagnostics").Children.Add(b);
            cards[i]=b;statuses[i]=description;
        }
        ShowDetails(null,true);
    }
    void SelectDetail(int index){
        selected=index;
        for(int i=0;i<cards.Length;i++){
            cards[i].BorderBrush=ColorOf(i==index?"#81BEB3":"#303C46");
            cards[i].Background=ColorOf(i==index?"#213637":"#1B222A");
        }
        if(current!=null && index>=0)
            Text("DetailReason").Text=Findings.Names[index]+"   /   "+current.Get(Findings.Keys[index]).Text;
    }
    void ShowDetails(Findings info,bool running){
        current=info;if(info==null)Text("Totals").Text=running?"Checking 14 results...":"Check again to refresh";
        int first=-1,weight=0;
        for(int i=0;i<cards.Length;i++){
            string key=Findings.Keys[i];
            var row=info==null?null:info.Get(key);
            string state=row==null?(running?"wait":"skip"):row.State;
            string title,ink;
            int priority=0;
            switch(state){
              case "pass": title=key=="fingerprint"?"Local info":"Passed";ink=key=="fingerprint"?"#BBD4EE":"#87E4C2";break;
              case "block":title="Blocked";ink="#FF9D9D";priority=4;break;
              case "warn":title="Warning";ink="#FFD18A";priority=2;break;
              case "unknown":title=key=="core"?"Unverified":"Unavailable";ink="#FFD18A";priority=key=="core"?3:1;break;
              case "wait":title="Checking...";ink="#BBD4EE";break;
              default:title="Skipped";ink="#B8C3D1";break;
            }
            if(priority>weight){weight=priority;first=i;}
            statuses[i].Text=title;statuses[i].Foreground=ColorOf(ink);
            cards[i].IsEnabled=info!=null;
            string help=row==null?title:row.Text;
            cards[i].ToolTip=Findings.Names[i]+"   /   "+help;
            AutomationProperties.SetName(cards[i],Findings.Names[i]+"  "+title);
            AutomationProperties.SetHelpText(cards[i],help);
        }
        Text("DetailReason").Text=info==null?(running?"Local checks run before online diagnostics.":"Run a new check to refresh these results."):"Select a diagnostic to see its result.";
        SelectDetail(first);
    }
 }
}

