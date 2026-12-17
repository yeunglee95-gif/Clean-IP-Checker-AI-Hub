using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace AIHub {
 internal sealed partial class Hub {
    Button moving,over,pagerHover;
    Point pointer;
    bool potentialDrag;
    int pagerTarget=-1;
    static bool Inside(FrameworkElement e,DragEventArgs a){
        if(e==null||!e.IsVisible)return false;
        var p=a.GetPosition(e);
        return p.X>=0&&p.Y>=0&&p.X<=e.ActualWidth&&p.Y<=e.ActualHeight;
    }
    Button PagerAt(DragEventArgs e){
        if(moving==null)return null;
        if(Inside(UI<Button>("Back"),e))return UI<Button>("Back");
        if(Inside(UI<Button>("Next"),e))return UI<Button>("Next");
        return null;
    }
    void TrackDragPage(DragEventArgs e){
        var page=PagerAt(e);
        if(page==pagerHover)return;
        pagerHover=null;pagerTarget=-1;
        if(page==null||!page.IsEnabled)return;
        if(page==UI<Button>("Back"))pageIndex--;
        else pageIndex++;
        RenderPage();
        pagerHover=page;pagerTarget=pageIndex;
        Text("DropHint").Text="Page "+(pageIndex+1)+". Drop on a tile, or move over \u2039 / \u203A to change page again.";
    }
    Button PageDestination(){
        if(pagerHover==null||pagerTarget<0)return null;
        var visible=catalog.Where(b=>filter==null||GroupOf(b)==filter).ToList();
        int start=pagerTarget*perPage;
        return start<0||start>=visible.Count?null:visible[start];
    }
    void StopDragPaging(){pagerHover=null;pagerTarget=-1;}
    void MoveTo(Button b,Button destination){
        if(b==null||destination==null||b==destination)return;
        try{
            CatalogStore.Move(ListPath,(Item)b.Tag,(Item)destination.Tag);
            var currentFilter=filter;
            BuildTiles();filter=currentFilter;
            var item=(Item)b.Tag;
            int pos=catalog.Where(t=>filter==null||GroupOf(t)==filter).ToList().FindIndex(t=>
                ((Item)t.Tag).kind==item.kind && ((Item)t.Tag).target==item.target);
            if(pos>=0)pageIndex=pos/perPage;
            RenderPage();
            Text("DropHint").Text="Order saved. Drag a tile to move it, or select its grip for options.";
        }catch(Exception e){MessageBox.Show(Win,e.Message,"Could not move tile");}
    }
    void ShowCardOptions(Button source,FrameworkElement anchor){
        var visible=catalog.Where(b=>filter==null||GroupOf(b)==filter).ToList();
        int pos=visible.IndexOf(source);
        var menu=NewMenu();menu.PlacementTarget=anchor;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        Action<string,int> move=(name,index)=>{
            var option=new MenuItem{Header=name,IsEnabled=index>=0&&index<visible.Count&&index!=pos};
            option.Click+=(s,e)=>MoveTo(source,visible[index]);menu.Items.Add(option);
        };
        move("Move to first",0);move("Move earlier",pos-1);move("Move later",pos+1);move("Move to last",visible.Count-1);
        int pages=Math.Max(1,(visible.Count+perPage-1)/perPage);
        if(pages>1){
            var pageMenu=new MenuItem{Header="Move to page"};
            for(int p=0;p<pages;p++){
                int target=p*perPage,page=p;
                var option=new MenuItem{Header="Page "+(p+1),IsEnabled=page!=pos/perPage};
                option.Click+=(s,e)=>MoveTo(source,visible[target]);
                pageMenu.Items.Add(option);
            }
            menu.Items.Add(pageMenu);
        }
        menu.Items.Add(new Separator());
        var edit=new MenuItem{Header="Edit tile"};
        edit.Click+=(s,e)=>Edit(null,(Item)source.Tag);menu.Items.Add(edit);
        var del=new MenuItem{Header="Remove from AI Hub"};
        del.Click+=(s,e)=>RemoveTile((Item)source.Tag);menu.Items.Add(del);
        menu.IsOpen=true;
    }
    void Highlight(Button b){
        if(over==b)return;
        if(over!=null)over.ClearValue(Control.BorderBrushProperty);
        over=b;
        if(over!=null)over.BorderBrush=ColorOf("#99E4D4");
    }
    Button Destination(DragEventArgs e){
        foreach(var b in catalog){
            if(!b.IsVisible||b==moving)continue;
            var pt=e.GetPosition(b);
            if(new Rect(b.RenderSize).Contains(pt))return b;
        }
        return null;
    }
    void DragTile(Button b,MouseEventArgs e){
        if(!potentialDrag||moving!=null||e.LeftButton!=MouseButtonState.Pressed)return;
        Point now=e.GetPosition(Win);
        if(Math.Abs(now.X-pointer.X)<SystemParameters.MinimumHorizontalDragDistance&&
           Math.Abs(now.Y-pointer.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        potentialDrag=false;e.Handled=true;moving=b;
        Text("DropHint").Text="Drop on a tile to place it, or move over \u2039 / \u203A to change page.";
        try{
            Mouse.Capture(null);
            DragDrop.DoDragDrop(b,new DataObject("AIHub.TileMove","internal"),DragDropEffects.Move);
        }finally{
            Highlight(null);moving=null;StopDragPaging();
            Text("DropHint").Text="Drop apps or links here. Drag tiles to reorder. Right-click to edit or remove.";
        }
    }
    Grid WrapTile(Button launch){
        var item=(Item)launch.Tag;
        var card=new Grid{Background=Brushes.Transparent};
        var old=launch.Parent as Grid;
        if(old!=null)old.Children.Remove(launch);
        card.Children.Add(launch);
        var tools=new StackPanel{Orientation=Orientation.Vertical,VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,8,0)};
        Func<string,string,string,Button> make=(glyph,name,hint)=>{
            var ctl=new Button{Content=glyph,FontSize=16,Width=25,Height=23,Padding=new Thickness(0),
                Foreground=ColorOf("#B9CAD7"),Background=Brushes.Transparent,BorderThickness=new Thickness(1),
                BorderBrush=Brushes.Transparent,ToolTip=hint};
            AutomationProperties.SetName(ctl,name+" "+item.name);
            tools.Children.Add(ctl);return ctl;
        };
        var close=make("\u00D7","Remove","Remove this tile from AI Hub");
        close.Click+=(s,e)=>RemoveTile(item);
        var grip=make("\u2261","Reorder","Drag to reorder, or click for move options");
        grip.Cursor=Cursors.SizeAll;
        grip.Click+=(s,e)=>ShowCardOptions(launch,grip);
        card.Children.Add(tools);
        card.PreviewMouseLeftButtonDown+=(s,e)=>{
            potentialDrag= !close.IsMouseOver;
            pointer=e.GetPosition(Win);
        };
        card.PreviewMouseLeftButtonUp+=(s,e)=>potentialDrag=false;
        card.PreviewMouseMove+=(s,e)=>DragTile(launch,e);
        card.PreviewMouseRightButtonUp+=(s,e)=>{e.Handled=true;ShowCardOptions(launch,card);};
        return card;
    }
 }
}
