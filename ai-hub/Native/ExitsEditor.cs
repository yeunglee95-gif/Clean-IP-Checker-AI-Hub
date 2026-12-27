using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ExitFields = System.Collections.Generic.IDictionary<string, object>;

namespace AIHub {
 internal sealed partial class Hub {
    const int ExitByteLimit = 512 * 1024;
    static readonly UTF8Encoding ExitEncoding = new UTF8Encoding(false, true);

    sealed class ExitRow {
        public ExitFields Data;
        public TextBox Address, Label;
        public Button Remove;
    }

    static bool ValidExit(string text){
        IPAddress ip;
        return IPAddress.TryParse(text,out ip) && ip.AddressFamily==AddressFamily.InterNetwork &&
               ip.ToString()==text;
    }

    static byte[] ExitBytes(string path){
        try {
            if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0 ||
               new FileInfo(path).Length>ExitByteLimit)throw new InvalidDataException();
            byte[] bytes=File.ReadAllBytes(path);
            if(bytes.Length>ExitByteLimit)throw new InvalidDataException();
            return bytes;
        }catch(FileNotFoundException){return null;}
    }

    static void CommitExits(string path,byte[] original,byte[] content){
        if(content.Length>ExitByteLimit)throw new InvalidDataException("The list exceeds 512 KB.");
        using(var guard=new FileStream(path+".lock",FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            bool created=false;
            try{
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;
                    stream.Write(content,0,content.Length);
                    stream.Flush(true);
                }
                byte[] current=ExitBytes(path);
                if((original==null)!=(current==null) || (original!=null&&!original.SequenceEqual(current)))
                    throw new IOException("Another window changed the list. Cancel and reopen Approved exits.");
                if(original==null)File.Move(temp,path);
                else{
                    string backup=path+".bak";
                    if(File.Exists(backup)&&(File.GetAttributes(backup)&FileAttributes.ReparsePoint)!=0)
                        throw new IOException("The backup path is a link. Check exits.json.bak.");
                    File.Replace(temp,path,backup);
                }
                created=false;
            }finally{if(created)File.Delete(temp);}
        }
    }

    internal void EditExits(){
        if(busy||closed)return;
        string path=Path.Combine(Home,"exits.json");
        var json=new JavaScriptSerializer{MaxJsonLength=ExitByteLimit};
        byte[] original;
        ExitFields data;
        var initial=new List<ExitFields>();
        var known=new HashSet<string>();
        try{
            original=ExitBytes(path);
            data=original==null?new Dictionary<string,object>{{"exits",new object[0]}}:
                json.DeserializeObject(ExitEncoding.GetString(original).TrimStart('\uFEFF')) as ExitFields;
            object array;
            if(data==null||!data.TryGetValue("exits",out array)||!(array is IList)||((IList)array).Count>256)
                throw new InvalidDataException();
            foreach(object entry in (IList)array){
                var row=entry as ExitFields;
                object ip,label;
                if(row==null||!row.TryGetValue("ip",out ip)||!ValidExit(ip as string)||!known.Add((string)ip))
                    throw new InvalidDataException();
                if(row.TryGetValue("label",out label)&&label!=null&&
                   (!(label is string)||((string)label).Length>80||((string)label).Any(Char.IsControl)))
                    throw new InvalidDataException();
                initial.Add(row);
            }
        }catch(Exception){
            MessageBox.Show(Win,"AI Hub could not read exits.json. Check for duplicate or invalid addresses, or review exits.json.bak. No changes were saved.",
                "Approved exits",MessageBoxButton.OK,MessageBoxImage.Warning);
            return;
        }

        var win=new Window{Owner=Win,Icon=Win.Icon,Title="Approved exits",ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,SizeToContent=SizeToContent.Height,
            Width=Math.Min(566,SystemParameters.WorkArea.Width-12),MaxHeight=SystemParameters.WorkArea.Height-12,
            ResizeMode=ResizeMode.NoResize,Background=ColorOf("#161E25"),Foreground=Win.Foreground,
            FontFamily=Win.FontFamily,FontSize=14};
        var panel=new StackPanel{Margin=new Thickness(22,18,22,20)};
        win.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var style=(Style)Win.FindResource(typeof(Button));
        panel.Children.Add(new TextBlock{Text="Approved exits",FontSize=21,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new TextBlock{Text="Enter your own US VPS public IPv4 address. Configure the connection in Clash Verge separately. Never enter a password, key or subscription link here.",
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,3),Foreground=ColorOf("#B6C8D3")});
        var list=new StackPanel();
        panel.Children.Add(new ScrollViewer{Content=list,MaxHeight=Math.Min(310,SystemParameters.WorkArea.Height*0.42),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,9,0,4),Foreground=ColorOf("#FFD18A")};
        panel.Children.Add(message);
        var bar=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        var add=new Button{Content="Add address",Style=style,Margin=new Thickness(0,6,8,0)};
        var cancel=new Button{Content="Cancel",Style=style,IsCancel=true,Margin=new Thickness(0,6,8,0)};
        var save=new Button{Content="Save and check",Style=style,IsDefault=true,Margin=new Thickness(0,6,0,0),
            Background=ColorOf("#99E4D4"),Foreground=ColorOf("#102526")};
        bar.Children.Add(add);bar.Children.Add(cancel);bar.Children.Add(save);panel.Children.Add(bar);

        var rows=new List<ExitRow>();
        Action refresh=()=>{
            add.IsEnabled=rows.Count<256;
            for(int i=0;i<rows.Count;i++){
                var row=rows[i];string n=(i+1).ToString();
                row.Remove.IsEnabled=rows.Count>1;
                AutomationProperties.SetName(row.Remove,"Remove address "+n);
                AutomationProperties.SetName(row.Address,"IPv4 address "+n);
                AutomationProperties.SetName(row.Label,"Optional label "+n);
                AutomationProperties.SetAutomationId(row.Address,"ExitAddress"+n);
                AutomationProperties.SetAutomationId(row.Label,"ExitLabel"+n);
            }
            message.Text="";
        };
        Action<ExitFields> append=entry=>{
            var grid=new Grid{Margin=new Thickness(0,0,3,3)};
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(157)});
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var left=new StackPanel{Margin=new Thickness(0,0,9,0)};
            var right=new StackPanel{Margin=new Thickness(0,0,9,0)};
            var row=new ExitRow{Data=entry,Address=Field(left,"IPv4 address","ExitAddress"),
                Label=Field(right,"Label (optional)","ExitLabel"),
                Remove=new Button{Content="Remove",Style=style,VerticalAlignment=VerticalAlignment.Bottom}};
            row.Address.MaxLength=48;row.Label.MaxLength=80;
            row.Address.Text=entry.ContainsKey("ip")?(string)entry["ip"]:"";
            row.Label.Text=entry.ContainsKey("label")?(string)entry["label"]??"":"";
            Grid.SetColumn(right,1);Grid.SetColumn(row.Remove,2);
            grid.Children.Add(left);grid.Children.Add(right);grid.Children.Add(row.Remove);
            list.Children.Add(grid);rows.Add(row);
            row.Remove.Click+=(s,e)=>{
                if(rows.Count<=1)return;
                rows.Remove(row);list.Children.Remove(grid);refresh();
            };
        };
        foreach(var entry in initial)append(entry);
        if(rows.Count==0)append(new Dictionary<string,object>());
        refresh();
        add.Click+=(s,e)=>{
            append(new Dictionary<string,object>());refresh();
            rows.Last().Address.Focus();rows.Last().Address.BringIntoView();
        };
        save.Click+=(s,e)=>{
            try{
                var unique=new HashSet<string>();
                var updated=new List<ExitFields>();
                foreach(var row in rows){
                    string ip=row.Address.Text.Trim(),label=row.Label.Text.Trim();
                    if(!ValidExit(ip)||!unique.Add(ip)){
                        message.Text=ValidExit(ip)?"Each address must be unique.":"Enter a complete IPv4 address, such as 203.0.113.10.";
                        row.Address.Focus();row.Address.SelectAll();return;
                    }
                    if(label.Any(Char.IsControl)||label.Length>80){
                        message.Text="Use a single line of up to 80 characters.";row.Label.Focus();return;
                    }
                    var fields=new Dictionary<string,object>(row.Data);
                    fields["ip"]=ip;fields["label"]=label;updated.Add(fields);
                }
                if(updated.Count==0)throw new InvalidDataException("Keep at least one approved address.");
                data["exits"]=updated;
                var content=ExitEncoding.GetBytes(json.Serialize(data)+Environment.NewLine);
                int added=unique.Except(known).Count(),removed=known.Except(unique).Count();
                string summary=String.Format("Save your approved list and recheck the connection?\n\n{0} added, {1} removed, {2} total.",added,removed,updated.Count);
                if(MessageBox.Show(win,summary,"Confirm approved exits",MessageBoxButton.YesNo,MessageBoxImage.Question,
                    MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                CommitExits(path,original,content);
                win.DialogResult=true;
            }catch(Exception ex){message.Text="Could not save. "+ex.Message;}
        };
        win.ContentRendered+=(s,e)=>rows[0].Address.Focus();
        if(win.ShowDialog()==true){Invalidate("Approved exits saved.");Run(null);}
    }
 }
}
