using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using Microsoft.Win32;

namespace AIHub {
 internal sealed partial class Hub {
    static readonly string ListPath=Path.Combine(Home,"apps.json");
    static readonly string[] DropTypes={DataFormats.FileDrop,"UniformResourceLocatorW","UniformResourceLocator","text/uri-list",DataFormats.UnicodeText,DataFormats.Text};

    void SetupEditor(){
        UI<Button>("Add").Click+=(s,e)=>Edit(null);
        Win.AllowDrop=true;
        Win.PreviewDragOver+=Drag;
        Win.PreviewDragEnter+=Drag;
        Win.PreviewDrop+=(s,e)=>{
            if(moving!=null){
                e.Handled=true;var dest=Destination(e);
                var source=moving;
                e.Effects=dest==null?DragDropEffects.None:DragDropEffects.Move;
                if(dest!=null)Win.Dispatcher.BeginInvoke(new Action(()=>MoveTo(source,dest)));
                return;
            }
            Drag(s,e);
            if(e.Effects==DragDropEffects.None)return;
            try{
                var preview=Imports.Parse(e.Data);
                // Return control to the drag source before opening a modal window.
                Win.Dispatcher.BeginInvoke(new Action(()=>Edit(preview)));
            }catch(Exception ex){
                e.Effects=DragDropEffects.None;
                Win.Dispatcher.BeginInvoke(new Action(()=>MessageBox.Show(Win,ex.Message,"Could not add this item")));
            }
        };
    }
    void Drag(object sender,DragEventArgs e){
        if(moving!=null){
            e.Handled=true;var dest=Destination(e);Highlight(dest);
            e.Effects=dest==null?DragDropEffects.None:DragDropEffects.Move;return;
        }
        e.Handled=true; e.Effects=DragDropEffects.None;
        try{
            if(!DropTypes.Any(type=>e.Data.GetDataPresent(type,false)))return;
            if((e.AllowedEffects&DragDropEffects.Copy)!=0)e.Effects=DragDropEffects.Copy;
            else if((e.AllowedEffects&DragDropEffects.Link)!=0)e.Effects=DragDropEffects.Link;
        }catch{}
    }
    void AddLocalIcon(DockPanel row,string path){
        try{
            using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(path)){
                if(icon==null)return;
                var pic=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromWidthAndHeight(24,24));
                pic.Freeze();
                row.Children.Add(new Image{Source=pic,Width=24,Height=24,Margin=new Thickness(0,0,11,0)});
            }
        }catch{}
    }
    void RemoveTile(Item item){
            if(MessageBox.Show(Win,"Remove "+item.name+" from AI Hub? The app or website will stay where it is.",
               "Remove tile",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{CatalogStore.Remove(ListPath,item);BuildTiles();}
            catch(Exception ex){MessageBox.Show(Win,ex.Message,"Could not remove tile");}
    }
    TextBox Field(StackPanel parent,string label,string key){
        parent.Children.Add(new TextBlock{Text=label,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,6)});
        var t=new TextBox{Foreground=Win.Foreground,Background=ColorOf("#101419"),BorderBrush=ColorOf("#45545E"),Padding=new Thickness(9,7,9,7),FontSize=14};
        AutomationProperties.SetName(t,label);AutomationProperties.SetAutomationId(t,key);
        parent.Children.Add(t); return t;
    }
    void Edit(Item dropped){
        var win=new Window{Owner=Win,Icon=Win.Icon,Title="Add to AI Hub",ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            SizeToContent=SizeToContent.Height,Width=534,MaxHeight=SystemParameters.WorkArea.Height-10,ResizeMode=ResizeMode.NoResize,
            Background=ColorOf("#161E25"),Foreground=Win.Foreground,FontFamily=Win.FontFamily,FontSize=14};
        var root=new StackPanel{Margin=new Thickness(24,18,24,20)};
        win.Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var style=(Style)Win.FindResource(typeof(Button));
        var heading=new DockPanel();
        var browse=new Button{Content="Browse...",Style=style};
        DockPanel.SetDock(browse,Dock.Right);heading.Children.Add(browse);
        heading.Children.Add(new TextBlock{Text="Add to AI Hub",FontSize=21,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        root.Children.Add(heading);
        var target=Field(root,"App, shortcut or HTTPS link","Target");
        target.MaxLength=8192;
        var info=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=ColorOf("#B6C8D3"),FontSize=13,Margin=new Thickness(0,7,0,0)};
        root.Children.Add(info);
        var title=Field(root,"Name","TileName");title.MaxLength=80;
        var group=Field(root,"Group","TileGroup");group.MaxLength=80;
        var msg=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=ColorOf("#FFD18A"),Margin=new Thickness(0,9,0,4),FontSize=13};
        root.Children.Add(msg);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,6,0,0)};
        var cancel=new Button{Content="Cancel",Style=style,IsCancel=true,Margin=new Thickness(0,0,8,0)};
        var save=new Button{Content="Add tile",IsDefault=true,Style=style,MinWidth=105,Background=ColorOf("#99E4D4"),Foreground=ColorOf("#102526")};
        buttons.Children.Add(cancel); buttons.Children.Add(save);root.Children.Add(buttons);
        Item model=null;
        string hint="Paste a web address or browse for an .exe, .lnk or .url file.";
        info.Text=hint;group.Text="";title.ToolTip="Leave blank for an automatic name";group.ToolTip="Desktop apps or Web consoles by default";
        target.TextChanged+=(s,e)=>{if(model!=null && target.Text!=model.target){model=null;title.Clear();group.Clear();info.Text=hint;}msg.Text="";};
        Action<Item> show=item=>{
            target.Text=item.target;model=item;
            title.Text=item.name.Substring(0,Math.Min(item.name.Length,80));group.Text=item.group;
            info.Text=item.kind=="url"?"The address is saved locally. Avoid links containing passwords or tokens.":
              "Only the app is added. Shortcut arguments and browser profile options are ignored.";
        };
        Func<Item> parse=()=>{
            if(model!=null && target.Text==model.target)return model;
            var str=target.Text.Trim().Trim('"');
            if(str.Length==0)throw new InvalidOperationException("Choose an app or enter a web address.");
            if(str.Length>=3 && str[1]==':')return Imports.FromFile(str);
            return Imports.FromUrl(str);
        };
        if(dropped!=null)show(dropped);
        browse.Click+=(s,e)=>{
            var file=new OpenFileDialog{Title="Select an app or shortcut",Filter="Apps and shortcuts|*.exe;*.lnk;*.url",Multiselect=false,DereferenceLinks=false,CheckFileExists=true};
            try{if(file.ShowDialog(win)==true)show(Imports.FromFile(file.FileName));}
            catch(Exception ex){msg.Text=ex.Message;}
        };
        target.LostKeyboardFocus+=(s,e)=>{
            if(model!=null||String.IsNullOrWhiteSpace(target.Text)||!String.IsNullOrWhiteSpace(title.Text)||!String.IsNullOrWhiteSpace(group.Text))return;
            try{show(parse());}catch(Exception ex){msg.Text=ex.Message;}
        };
        save.Click+=(s,e)=>{
            try{
                var item=parse();
                if(model==null && item.kind!="url"){
                    string custom=title.Text,category=group.Text;
                    show(item);
                    if(!String.IsNullOrWhiteSpace(custom))title.Text=custom;
                    if(!String.IsNullOrWhiteSpace(category))group.Text=category;
                    msg.Text="Confirm the resolved app above, then select Add tile.";return;
                }
                if(!String.IsNullOrWhiteSpace(title.Text))item.name=title.Text.Trim();
                if(!String.IsNullOrWhiteSpace(group.Text))item.group=group.Text.Trim();
                CatalogStore.Add(ListPath,item); model=item;win.DialogResult=true;
            }catch(Exception ex){msg.Text=ex.Message;}
        };
        win.ContentRendered+=(s,e)=>{if(model==null)target.Focus();else {title.Focus();title.SelectAll();}};
        if(win.ShowDialog()==true){
            BuildTiles(model);
            Text("DropHint").Text="Added. Drop another app or link, or right-click a tile to remove it.";
            
        }
    }
 }
}


