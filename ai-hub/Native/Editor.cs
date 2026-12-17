using System;
using System.Collections.Generic;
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
    static readonly string[] Kinds={"url","exe","appid","cli"};
    static readonly string[] KindLabels={"Web page","Program","Store app","Terminal"};
    static readonly string[] DefaultGroups={"Web consoles","Desktop apps","Desktop apps","Terminals"};
    static readonly string[] DefaultNotes={"Web console","Desktop app","Desktop app","Terminal"};
    static readonly string[] KindHints={
        "Paste an HTTPS web address. A bare domain becomes https://.",
        "Choose or paste a local .exe file on a fixed drive.",
        "Paste the Store AppID, for example Claude_pzs8sxrjxfjjc!Claude.",
        "Enter a command such as claude, codex --search, or choose a local .exe. Working folder is optional."
    };

    static Item CopyItem(Item source){
        if(source==null)return null;
        return new Item{name=source.name,kind=source.kind,target=source.target,note=source.note,group=source.group,enabled=source.enabled,cwd=source.cwd};
    }
    static int KindIndex(string kind){
        for(int i=0;i<Kinds.Length;i++)if(String.Equals(Kinds[i],kind,StringComparison.OrdinalIgnoreCase))return i;
        return 0;
    }
    static bool IsDefaultGroup(string value){
        return String.IsNullOrEmpty(value)||DefaultGroups.Contains(value);
    }
    static bool IsDefaultNote(string value){
        return String.IsNullOrEmpty(value)||DefaultNotes.Contains(value);
    }

    void SetupEditor(){
        UI<Button>("Add").Click+=(s,e)=>Edit(null);
        Win.AllowDrop=true;
        Win.PreviewDragOver+=Drag;
        Win.PreviewDragEnter+=Drag;
        Win.PreviewDrop+=(s,e)=>{
            if(moving!=null){
                e.Handled=true;var dest=Destination(e);
                var source=moving;
                if(dest==null)dest=PageDestination();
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
            e.Handled=true;var dest=Destination(e);Highlight(dest);TrackDragPage(e);
            e.Effects=dest!=null||pagerHover!=null?DragDropEffects.Move:DragDropEffects.None;return;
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

    void Edit(Item dropped,Item editing=null){
        bool isEdit=editing!=null;
        // Use an explicit, screen-bounded height so the form has room at every
        // display scale; the inner ScrollViewer handles smaller screens.
        double dialogHeight=Math.Min(650,Math.Max(340,SystemParameters.WorkArea.Height-24));
        var win=new Window{Owner=Win,Icon=Win.Icon,Title=isEdit?"Edit tile":"Add to AI Hub",ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            SizeToContent=SizeToContent.Manual,Width=550,Height=dialogHeight,MinHeight=340,MaxHeight=SystemParameters.WorkArea.Height-10,ResizeMode=ResizeMode.NoResize,
            Background=ColorOf("#161E25"),Foreground=Win.Foreground,FontFamily=Win.FontFamily,FontSize=14};
        var root=new StackPanel{Margin=new Thickness(24,18,24,20)};
        var style=(Style)Win.FindResource(typeof(Button));
        var heading=new DockPanel();
        var browse=new Button{Content="Browse...",Style=style};
        DockPanel.SetDock(browse,Dock.Right);heading.Children.Add(browse);
        heading.Children.Add(new TextBlock{Text=isEdit?"Edit tile":"Add to AI Hub",FontSize=21,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        root.Children.Add(heading);

        root.Children.Add(new TextBlock{Text="KIND",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,14,0,6)});
        var kindRow=new WrapPanel();
        root.Children.Add(kindRow);

        var target=Field(root,"Target","Target");
        target.MaxLength=8192;
        var info=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=ColorOf("#B6C8D3"),FontSize=13,Margin=new Thickness(0,7,0,0)};
        root.Children.Add(info);
        var title=Field(root,"Name","TileName");title.MaxLength=80;title.ToolTip="Leave blank for an automatic name";
        var group=Field(root,"Group","TileGroup");group.MaxLength=80;group.ToolTip="Desktop apps, Web consoles or Terminals by default";
        var note=Field(root,"Note","TileNote");note.MaxLength=160;note.ToolTip="Small secondary line shown on the tile";
        var cwdPanel=new StackPanel();
        root.Children.Add(cwdPanel);
        var cwd=Field(cwdPanel,"Working folder (optional)","TileCwd");cwd.MaxLength=1024;cwd.ToolTip="Only used by terminal tiles. Leave blank for your user folder.";
        var msg=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=ColorOf("#FFD18A"),Margin=new Thickness(0,9,0,4),FontSize=13};
        root.Children.Add(msg);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,6,0,0)};
        var cancel=new Button{Content="Cancel",Style=style,IsCancel=true,Margin=new Thickness(0,0,8,0)};
        var save=new Button{Content=isEdit?"Save changes":"Add tile",IsDefault=true,Style=style,MinWidth=105,Background=ColorOf("#99E4D4"),Foreground=ColorOf("#102526")};
        buttons.Children.Add(cancel); buttons.Children.Add(save);root.Children.Add(buttons);

        string currentKind="url";
        var kindButtons=new Dictionary<string,Button>();
        Action<string> setKind=value=>{
            int index=KindIndex(value);
            currentKind=Kinds[index];
            foreach(var pair in kindButtons){
                bool selected=pair.Key==currentKind;
                pair.Value.Background=selected?ColorOf("#99E4D4"):Brushes.Transparent;
                pair.Value.Foreground=selected?ColorOf("#102526"):Win.Foreground;
                pair.Value.BorderBrush=selected?ColorOf("#99E4D4"):ColorOf("#45545E");
            }
            if(IsDefaultGroup(group.Text))group.Text=DefaultGroups[index];
            if(IsDefaultNote(note.Text))note.Text=DefaultNotes[index];
            cwdPanel.Visibility=currentKind=="cli"?Visibility.Visible:Visibility.Collapsed;
            info.Text=KindHints[index];
        };
        for(int i=0;i<Kinds.Length;i++){
            string value=Kinds[i];
            var chip=new Button{Content=KindLabels[i],Style=style,Margin=new Thickness(0,0,7,6),Padding=new Thickness(12,6,12,6)};
            AutomationProperties.SetName(chip,"Kind "+KindLabels[i]);
            chip.Click+=(s,e)=>setKind(value);
            kindButtons[value]=chip;kindRow.Children.Add(chip);
        }
        Action<Item> show=item=>{
            target.Text=item.target??"";
            setKind(item.kind);
            title.Text=(item.name??"").Substring(0,Math.Min(item.name==null?0:item.name.Length,80));
            group.Text=item.group??"";
            note.Text=item.note??"";
            cwd.Text=item.cwd??"";
            info.Text="Resolved as "+KindLabels[KindIndex(item.kind)]+". Review the details, then "+(isEdit?"save your changes.":"add the tile.");
        };
        target.TextChanged+=(s,e)=>msg.Text="";
        setKind("url");
        if(dropped!=null)show(dropped);
        if(editing!=null)show(CopyItem(editing));

        Func<Item> parse=()=>{
            string raw=target.Text.Trim().Trim('"');
            if(raw.Length==0)throw new InvalidOperationException("Choose an app or enter a web address.");
            switch(currentKind){
                case "url": return Imports.FromUrl(raw);
                case "exe":
                    var program=Imports.FromFile(raw);
                    if(program.kind!="exe")throw new InvalidOperationException("Choose a local .exe file, or change the kind to Store app or Web page.");
                    return program;
                case "appid": return Imports.FromAppId(raw);
                case "cli": return Imports.FromTerminal(raw,cwd.Text.Trim());
                default: throw new InvalidOperationException("Choose a supported kind.");
            }
        };
        Action<Item> finish=item=>{
            int index=KindIndex(item.kind);
            string customName=title.Text.Trim();
            if(customName.Length>0)item.name=customName;
            string customGroup=group.Text.Trim();
            item.group=customGroup.Length>0?customGroup:DefaultGroups[index];
            string customNote=note.Text.Trim();
            if(customNote.Length>0)item.note=customNote;
            else if(String.IsNullOrWhiteSpace(item.note))item.note=DefaultNotes[index];
            item.cwd=item.kind=="cli"&&!String.IsNullOrWhiteSpace(cwd.Text)?cwd.Text.Trim():null;
            item.enabled=true;
        };
        browse.Click+=(s,e)=>{
            string filter=currentKind=="cli"?"Programs and scripts|*.exe;*.ps1;*.cmd;*.bat|Apps and shortcuts|*.exe;*.lnk;*.url":"Apps and shortcuts|*.exe;*.lnk;*.url|Programs|*.exe";
            var file=new OpenFileDialog{Title="Select an app or shortcut",Filter=filter,Multiselect=false,DereferenceLinks=false,CheckFileExists=true};
            try{
                if(file.ShowDialog(win)!=true)return;
                if(currentKind=="cli"&&file.FileName.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)){
                    target.Text="& '"+file.FileName.Replace("'","''")+"'";
                    if(String.IsNullOrWhiteSpace(title.Text))title.Text=Path.GetFileNameWithoutExtension(file.FileName);
                    msg.Text="Executable added to the command. Append arguments or enter a working folder if needed.";
                    return;
                }
                var picked=Imports.FromFile(file.FileName);
                show(picked);
                msg.Text="Selected "+picked.name+".";
            }catch(Exception ex){msg.Text=ex.Message;}
        };
        Item saved=null;
        save.Click+=(s,e)=>{
            try{
                var item=parse();
                finish(item);
                if(isEdit)CatalogStore.Update(ListPath,editing,item);
                else CatalogStore.Add(ListPath,item);
                saved=item;
                win.DialogResult=true;
            }catch(Exception ex){msg.Text=ex.Message;}
        };
        // Attach the fully built panel only after every child and handler exists.
        win.Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        win.ContentRendered+=(s,e)=>{if(isEdit&&!String.IsNullOrWhiteSpace(title.Text)){title.Focus();title.SelectAll();}else target.Focus();};
        if(win.ShowDialog()==true){
            BuildTiles(saved);
            Text("DropHint").Text=isEdit?"Tile updated.":"Added. Drop another app or link, or right-click a tile to edit or remove it.";
        }
    }
 }
}
