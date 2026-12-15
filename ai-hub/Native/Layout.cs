using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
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
        UI<Button>("Filter").Click+=(s,e)=>ShowFilter();
        UI<Button>("Back").Click+=(s,e)=>{pageIndex--;RenderPage();};
        UI<Button>("Next").Click+=(s,e)=>{pageIndex++;RenderPage();};
    }
    static string GroupOf(Button b){
        var i=(Item)b.Tag;return String.IsNullOrWhiteSpace(i.group)?"Apps":i.group;
    }
    void ShowFilter(){
        var owner=UI<Button>("Filter");
        var menu=new ContextMenu{Placement=PlacementMode.Bottom,PlacementTarget=owner};
        var names=catalog.Select(GroupOf).Distinct().ToList();
        names.Insert(0,null);
        foreach(var name in names){
            var option=new MenuItem{Header=(name??"All apps").Replace("_","__"),IsChecked=filter==name};
            option.Click+=(s,e)=>{filter=name;pageIndex=0;RenderPage();};
            menu.Items.Add(option);
        }
        menu.IsOpen=true;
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
        UI<Button>("Filter").Content=new TextBlock{Text=(filter??"All apps")+"   \u25BE",TextTrimming=TextTrimming.CharacterEllipsis};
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

