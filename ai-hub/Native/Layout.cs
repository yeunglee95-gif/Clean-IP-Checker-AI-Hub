using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AIHub {
 internal sealed partial class Hub {
    readonly List<Button> catalog=new List<Button>();
    const int columns=5,perPage=columns*2;
    int pageIndex;
    string filter;
    void SetupLayout(){
        // One WPF surface owns the rounded edge at every display scale.
        UI<StackPanel>("DragArea").MouseLeftButtonDown+=(s,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed || e.ClickCount!=1)return;
            e.Handled=true;
            Win.DragMove();
        };
        UI<StackPanel>("DragArea").MouseRightButtonUp+=(s,e)=>{
            SystemCommands.ShowSystemMenu(Win,Win.PointToScreen(e.GetPosition(Win)));
        };
        UI<Button>("Close").Click+=(s,e)=>Win.Close();
        UI<Button>("Minimize").Click+=(s,e)=>Win.WindowState=WindowState.Minimized;
        Win.KeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){Win.Close();e.Handled=true;}
            if(e.Key==Key.PageDown && UI<Button>("Next").IsEnabled){pageIndex++;RenderPage();}
            if(e.Key==Key.PageUp && pageIndex>0){pageIndex--;RenderPage();}
        };
        UI<Button>("Exits").Click+=(s,e)=>EditExits();
        UI<Button>("Back").Click+=(s,e)=>{pageIndex--;RenderPage();};
        UI<Button>("Next").Click+=(s,e)=>{pageIndex++;RenderPage();};
    }
    static string GroupOf(Button b){
        var i=(Item)b.Tag;return String.IsNullOrWhiteSpace(i.group)?"Apps":i.group;
    }
    static ContextMenu NewMenu(){
        var menu=new ContextMenu{Background=ColorOf("#161E25"),Foreground=ColorOf("#F1F4F7"),
            BorderBrush=ColorOf("#3A4855"),BorderThickness=new Thickness(1),Padding=new Thickness(4)};
        var item=new Style(typeof(MenuItem));
        item.Setters.Add(new Setter(Control.ForegroundProperty,ColorOf("#F1F4F7")));
        item.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
        item.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,5,8,5)));
        menu.Resources.Add(typeof(MenuItem),item);
        var separator=new Style(typeof(Separator));
        separator.Setters.Add(new Setter(Control.BackgroundProperty,ColorOf("#303C46")));
        separator.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(4,4,4,4)));
        separator.Setters.Add(new Setter(FrameworkElement.HeightProperty,1.0));
        menu.Resources.Add(typeof(Separator),separator);
        return menu;
    }
    Button FilterChip(string label,int count,bool selected,Action click){
        var chip=new Button{Padding=new Thickness(11,5,11,5),Margin=new Thickness(0,0,6,0),
            FontSize=12.5,FontWeight=FontWeights.SemiBold,Content=label+"  \u00B7  "+count,
            Background=ColorOf(selected?"#99E4D4":"#1B222A"),
            BorderBrush=ColorOf(selected?"#99E4D4":"#303C46"),
            Foreground=ColorOf(selected?"#102526":"#C9D6E2"),
            ToolTip=(selected?"Showing ":"Show only ")+label};
        chip.Click+=(s,e)=>click();
        AutomationProperties.SetName(chip,(selected?"Selected filter ":"Filter ")+label+", "+count+" tiles");
        return chip;
    }
    void RenderFilters(){
        var host=UI<StackPanel>("Filters");host.Children.Clear();
        var groups=catalog.Select(GroupOf).Distinct().ToList();
        host.Children.Add(FilterChip("All apps",catalog.Count,filter==null,()=>{filter=null;pageIndex=0;RenderPage();}));
        var shown=groups.Take(4).ToList();
        if(filter!=null&&groups.Contains(filter)&&!shown.Contains(filter))
            shown=groups.Take(3).Concat(new[]{filter}).ToList();
        foreach(var name in shown){
            string group=name;
            host.Children.Add(FilterChip(group,catalog.Count(b=>GroupOf(b)==group),filter==group,
                ()=>{filter=group;pageIndex=0;RenderPage();}));
        }
        var overflow=groups.Where(g=>!shown.Contains(g)).ToList();
        if(overflow.Count>0){
            var more=new Button{Padding=new Thickness(11,5,11,5),Margin=new Thickness(0,0,6,0),
                FontSize=12.5,FontWeight=FontWeights.SemiBold,Content="More  \u25BE",ToolTip="More groups"};
            var menu=NewMenu();menu.Placement=PlacementMode.Bottom;menu.PlacementTarget=more;
            foreach(var name in overflow){
                string group=name;
                var option=new MenuItem{Header=group+"  ("+catalog.Count(b=>GroupOf(b)==group)+")",
                    IsChecked=filter==group};
                option.Click+=(s,e)=>{filter=group;pageIndex=0;RenderPage();};
                menu.Items.Add(option);
            }
            more.Click+=(s,e)=>{menu.IsOpen=true;};
            host.Children.Add(more);
        }
    }
    void RenderPage(){
        var panel=UI<UniformGrid>("Groups");panel.Children.Clear();
        if(filter!=null&&!catalog.Any(b=>GroupOf(b)==filter))filter=null;
        var list=catalog.Where(b=>filter==null||GroupOf(b)==filter).ToList();
        int count=list.Count, pages=Math.Max(1,(count+perPage-1)/perPage);
        pageIndex=Math.Max(0,Math.Min(pageIndex,pages-1));
        var page=list.Skip(pageIndex*perPage).Take(perPage).ToList();
        panel.Columns=columns;
        panel.Rows=perPage/columns;
        foreach(var tile in page)panel.Children.Add(WrapTile(tile));
        RenderFilters();
        Text("AppCount").Text=count+(count==1?" tile":" tiles");
        UI<StackPanel>("Pager").Visibility=pages==1?Visibility.Collapsed:Visibility.Visible;
        UI<Button>("Back").IsEnabled=pageIndex>0; UI<Button>("Next").IsEnabled=pageIndex+1<pages;
        Text("Page").Text=(pageIndex+1)+" of "+pages;
    }
    void BuildTiles(Item focus=null){
        tiles.Clear();catalog.Clear();
        try{
            var items=Read<Catalog>("apps.json").items.Where(i=>i!=null&&i.enabled!=false&&!String.IsNullOrWhiteSpace(i.name)&&!String.IsNullOrWhiteSpace(i.target)&&!String.IsNullOrWhiteSpace(i.kind)).ToArray();
            if(items.Length>150)throw new System.IO.InvalidDataException();
            
                foreach(var item in items)catalog.Add(Tile(item));
            if(focus!=null){filter=null;pageIndex=0;}
            if(focus!=null){
                int pos=catalog.FindIndex(b=>((Item)b.Tag).kind==focus.kind && ((Item)b.Tag).target==focus.target);
                if(pos>=0)pageIndex=pos/perPage;
            }
            Text("Footer").Text=items.Length==0?"Choose Add to get started.":"Checks run before each launch.";
        }catch{Text("Footer").Text="Check apps.json and reopen AI Hub.";}
        RenderPage();
    }
    void Totals(GateResult r){
        var states=Findings.Keys.Select(k=>r.Details.Get(k).State).ToList();
        states.Add(!r.AdapterOk?"block":"pass");
        states.Add(r.RouteOk?"pass":r.Route=="Not checked"?"skip":"block");
        states.Add(r.IpOk?"pass":r.Ip=="Not checked"?"skip":"block");
        states.Add(r.CountryOk?"pass":r.Country=="Not checked"?"skip":"block");
        if(states[9]=="pass")states[9]="info";
        string[] keys={"pass","block","warn","unknown","skip","info"};
        string[] names={"passed","blocked","warning","unverified","skipped","info"};
        var pieces=new List<string>();
        for(int i=0;i<keys.Length;i++){
            int total=states.Count(x=>x==keys[i]);
            if(total>0)pieces.Add(total+" "+names[i]+(keys[i]=="warn"&&total>1?"s":""));
        }
        Text("Totals").Text=String.Join("   /   ",pieces);
    }
 }
}

