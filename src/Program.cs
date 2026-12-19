using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

[assembly:AssemblyVersion("1.1.0.0")]
[assembly:AssemblyProduct("摘页 ClipLeaf")]
namespace ClipLeaf {
    class Program {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        static readonly string Base=AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Root=Path.GetFullPath(Path.Combine(Base,@"..\data"));
        static readonly string Identity=@"Local\ClipLeaf-"+Root.ToLowerInvariant().GetHashCode().ToString("X8");
        static Application app;
        static Library lib;
        static Window main, editor, toast;
        static IntPtr hwnd;
        static Forms.NotifyIcon tray;
        static string quick,custom;
        static bool busy,refreshing,ascending,quitting;
        static Clip[] filtered;
        static readonly string NoMark=Path.Combine(Root,"disable-zotero-highlight");
        static T Find<T>(string name) where T:FrameworkElement {return (T)main.FindName(name);}
        static void Click(string name,Action action) {Find<Button>(name).Click+=(s,e)=>action();}
        static Brush Paint(string color) {return (Brush)new BrushConverter().ConvertFromString(color);}
        static string Register(int id,string choices) {
            foreach(char c in choices) if(RegisterHotKey(hwnd,id,0x4003,c)) return "Ctrl + Alt + "+c;
            return "注册失败";
        }

        [STAThread]
        static void Main(string[] args) {
            bool first;
            using(var mutex=new Mutex(true,Identity,out first)){
                if(!first) {
                    AllowSetForegroundWindow(-1);
                    try {using(var ev=EventWaitHandle.OpenExisting(Identity+"-open")) ev.Set();} catch(WaitHandleCannotBeOpenedException){}
                    return;
                }
                try {
                    app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    app.DispatcherUnhandledException+=(s,e)=>{e.Handled=true;MessageBox.Show(e.Exception.Message,"摘页");};
                    lib=new Library(Root);
                    using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                        main=(Window)XamlReader.Load(stream);
                    hwnd=new WindowInteropHelper(main).EnsureHandle();
                    HwndSource.FromHwnd(hwnd).AddHook(Message);
                    quick=Register(1,"JHS");
                    custom=Register(2,"TYK");
                    Setup();
                    using(var ev=new EventWaitHandle(false,EventResetMode.AutoReset,Identity+"-open")){
                        var watch=ThreadPool.RegisterWaitForSingleObject(ev,(o,to)=>app.Dispatcher.BeginInvoke(new Action(Show)),null,-1,false);
                        if(!args.Contains("--tray") || quick=="注册失败" || custom=="注册失败") Show();
                        app.Run();
                        watch.Unregister(null);
                    }
                } catch(Exception ex) {MessageBox.Show(ex.ToString(),"摘页启动失败");}
                finally {
                    if(tray!=null) tray.Dispose();
                    if(hwnd!=IntPtr.Zero) {UnregisterHotKey(hwnd,1);UnregisterHotKey(hwnd,2);}
                }
            }
        }
        static Drawing.Icon Icon(){
            using(var image=new Drawing.Bitmap(32,32))
            using(var g=Drawing.Graphics.FromImage(image)){
                g.Clear(Drawing.Color.FromArgb(18,111,96));
                g.FillPolygon(Drawing.Brushes.White,new[]{new Drawing.Point(9,6),new Drawing.Point(23,6),new Drawing.Point(23,26),new Drawing.Point(16,21),new Drawing.Point(9,26)});
                IntPtr handle=image.GetHicon();
                var icon=(Drawing.Icon)Drawing.Icon.FromHandle(handle).Clone();
                DestroyIcon(handle);
                return icon;
            }
        }
        static void Setup() {
            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("打开摘页",null,(s,e)=>Show());
            menu.Items.Add("修改上一条标签",null,(s,e)=>{if(lib.All.Any()) Edit(lib.All[0]); else Show();});
            menu.Items.Add("退出",null,(s,e)=>{if(!busy){quitting=true;app.Shutdown();}});
            tray=new Forms.NotifyIcon{Icon=Icon(),Text="摘页  ·  "+quick+" 摘录  /  "+custom+" 设标签",ContextMenuStrip=menu,Visible=true};
            main.Icon=Imaging.CreateBitmapSourceFromHIcon(tray.Icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left) Show();};
            main.Closing+=(s,e)=>{if(!quitting){e.Cancel=true; main.Hide();}};
            main.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){if(Cards.SelectedItems.Count>0) Cards.UnselectAll(); else main.Hide(); e.Handled=true;}};
            Find<TextBlock>("Keys").Text=quick+"    摘录\n"+custom+"    设标签";
            var mark=Find<CheckBox>("Mark");
            mark.IsChecked=!File.Exists(NoMark);
            mark.Click+=(s,e)=>{if(mark.IsChecked==true)File.Delete(NoMark);else File.WriteAllText(NoMark,"");};
            Click("Folder",()=>Process.Start("explorer.exe","\""+Root+"\""));
            Click("Sort",()=>{ascending=!ascending;Find<Button>("Sort").Content=ascending?"最早在前 ↑":"最新在前 ↓";Filter();});
            Find<ListBox>("Tags").SelectionChanged+=(s,e)=>{if(!refreshing) Filter();};
            Find<TextBox>("Search").TextChanged+=(s,e)=>Filter();
            Cards.SelectionChanged+=(s,e)=>UpdateSelection();
            Click("SelectAll",()=>Cards.SelectAll());
            Click("ClearSelection",()=>Cards.UnselectAll());
            Click("BatchEdit",()=>EditTags(Selected(),true,IntPtr.Zero));
            Click("BatchRemove",()=>Remove(Selected(),true));
            Cards.AddHandler(Button.ClickEvent,new RoutedEventHandler(CardClick));
            Click("CopyAll",()=>Copy(Library.Markdown(filtered)));
            Click("Export",()=>{
                var dlg=new Microsoft.Win32.SaveFileDialog{FileName="阅读摘录-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".md",Filter="Markdown (*.md)|*.md"};
                if(dlg.ShowDialog(main)==true) {
                    Library.Write(dlg.FileName,Library.Markdown(filtered));
                    Status("已导出 "+filtered.Length+" 条摘录");
                }
            });
            Refresh();
        }
        static void Show(){
            if(!main.IsVisible) main.Show();
            if(main.WindowState==WindowState.Minimized) main.WindowState=WindowState.Normal;
            SetForegroundWindow(hwnd);main.Activate();
            if(editor!=null) editor.Activate();
        }
        static IntPtr Message(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
            if(msg==0x312) {
                handled=true;
                if(!busy) Take(w.ToInt32()==2);
            }
            return IntPtr.Zero;
        }
        static async void Take(bool edit) {
            busy=true;
            try {
                var source=Capture.GetForegroundWindow();
                var c=await Capture.Take(hwnd,lib,Find<CheckBox>("Mark").IsChecked==true);
                Refresh();
                if(edit) Edit(c,source); else Notify("已摘录   ·   "+c.Tag,c);
            } catch(Exception ex) {Notify(ex.Message,null);}
            finally {busy=false;}
        }
        public class TagRow {public string Name{get;set;} public int Count{get;set;} public string Ink{get;set;}}
        static void Refresh(){
            refreshing=true;
            var list=Find<ListBox>("Tags");
            var prior=list.SelectedIndex>0 ? ((TagRow)list.SelectedItem).Name : null;
            var rows=lib.All.GroupBy(c=>c.Tag).Select(g=>new TagRow{Name=g.Key,Count=g.Count(),Ink=g.First().Color}).ToList();
            rows.Insert(0,new TagRow{Name="全部摘录",Count=lib.All.Count,Ink="#375650"});
            list.ItemsSource=rows;
            list.SelectedIndex=Math.Max(0,rows.FindIndex(1,t=>t.Name==prior));
            refreshing=false;
            var next=Find<TextBlock>("Current");
            next.Text=lib.Current;next.Foreground=Paint(lib.ColorFor(lib.Current));next.ToolTip=lib.Current;
            Filter();
        }
        static ListBox Cards {get{return Find<ListBox>("Cards");}}
        static Clip[] Selected(){return Cards.SelectedItems.Cast<Clip>().ToArray();}
        static void UpdateSelection(){
            int count=Cards.SelectedItems.Count;
            bool active=count>0;
            Find<StackPanel>("OutputActions").Visibility=active?Visibility.Collapsed:Visibility.Visible;
            Find<StackPanel>("BatchActions").Visibility=active?Visibility.Visible:Visibility.Collapsed;
            Find<Button>("SelectAll").IsEnabled=count<filtered.Length;
            var row=(TagRow)Find<ListBox>("Tags").SelectedItem;
            Find<TextBlock>("Heading").Text=active?"已选 "+count+" / "+filtered.Length:row.Name+"  ·  "+filtered.Length;
        }
        static void Filter(){
            var list=Find<ListBox>("Tags");
            var row=list.SelectedItem as TagRow;
            if(row==null) return;
            var q=Find<TextBox>("Search").Text;
            Find<TextBlock>("Hint").Visibility=q.Length==0 ? Visibility.Visible:Visibility.Hidden;
            var result=lib.All.Where(x=>(list.SelectedIndex==0 || x.Tag==row.Name) && x.Matches(q));
            filtered=(ascending?result.Reverse():result).ToArray();
            var ids=new System.Collections.Generic.HashSet<string>(Selected().Select(c=>c.Id));
            Cards.ItemsSource=filtered;
            if(ids.Count>0) foreach(var c in filtered) if(ids.Contains(c.Id)) Cards.SelectedItems.Add(c);
            UpdateSelection();
            Find<StackPanel>("Empty").Visibility=filtered.Length==0?Visibility.Visible:Visibility.Collapsed;
            Find<TextBlock>("EmptyTitle").Text=lib.All.Any()?"没有匹配的摘录":"选中一句值得留下的话";
            Find<TextBlock>("EmptyHelp").Text=lib.All.Any()?"试试更短的关键词，或选择全部摘录。":"在阅读窗口按 "+quick+" 即可保存\n按 "+custom+" 可以同时指定标签";
            Find<Button>("Export").IsEnabled=Find<Button>("CopyAll").IsEnabled=filtered.Length!=0;
            Status("关闭窗口后仍可使用快捷键，点击托盘图标可重新打开。");
        }
        static void Status(string text) {
            Find<TextBlock>("Status").Text=lib.Unreadable==0?text:lib.Unreadable+" 条记录无法读取，已保留原文件。";
        }
        static void Copy(string text) {
            Forms.Clipboard.SetDataObject(text,true,5,40);
            Status("已复制到剪贴板");
        }
        static void CardClick(object sender,RoutedEventArgs e){
            // ListBox can replace Source with the item container during bubbling.
            var button=e.OriginalSource as Button;
            if(button==null || !(button.DataContext is Clip))return;
            e.Handled=true;
            var c=(Clip)button.DataContext;
            switch((string)button.Tag){
                case "copy":Copy(c.Text);break;
                case "edit":Edit(c);break;
                case "remove":Remove(new[]{c},false);break;
            }
        }
        static void Remove(Clip[] clips,bool batch){
            string target=batch?"选中的 "+clips.Length+" 条摘录":"这条摘录";
            if(MessageBox.Show(main,"将"+target+"移入 removed 文件夹？原文中的高亮会保留。","移除摘录",
                MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            if(editor!=null) editor.Close();
            Apply(clips,lib.Remove,"移除","可在数据文件夹的 removed 目录找回。");
        }
        static void Apply(Clip[] clips,Action<Clip> action,string operation,string note){
            int done=0;
            string error=null;
            foreach(var c in clips){
                try {action(c);done++;}
                catch(Exception ex){error=ex.Message;break;}
            }
            if(clips.Length>1 && done==clips.Length)
                Cards.UnselectAll();
            else foreach(var c in clips.Take(done)) Cards.SelectedItems.Remove(c);
            Refresh();
            string report="已"+operation+" "+done+" 条。";
            Status(report+note);
            if(error!=null) MessageBox.Show(main,report+"剩余 "+(clips.Length-done)+" 条未处理。\n"+error,"操作中断");
        }
        static void Notify(string text,Clip c) {
            if(toast!=null) toast.Close();
            var area=SystemParameters.WorkArea;
            var win=toast=new Window{Width=315,SizeToContent=SizeToContent.Height,WindowStyle=WindowStyle.None,
                ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,ShowActivated=false,Topmost=true,
                FontFamily=main.FontFamily,Background=Brushes.White,Left=area.Right-339,Top=area.Bottom-126};
            var panel=new StackPanel{Margin=new Thickness(16,12,16,12)};
            panel.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,MaxHeight=49,FontSize=15,
                FontWeight=FontWeights.Bold,Foreground=Paint(c==null?"#AB4935":c.Color)});
            if(c!=null) {
                panel.Children.Add(new TextBlock{Text="点击修改标签",Foreground=Paint("#56716F"),Margin=new Thickness(0,4,0,0)});
                win.Cursor=Cursors.Hand;
                win.MouseLeftButtonDown+=(s,e)=>{win.Close();if(lib.All.Contains(c)) Edit(c);};
            }
            win.Content=new Border{Child=panel,BorderBrush=Paint(c==null?"#AB4935":c.Color),BorderThickness=new Thickness(5,0,0,0)};
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(c==null?4:2.5)};
            timer.Tick+=(s,e)=>win.Close();
            win.Closed+=(s,e)=>{timer.Stop();toast=null;};
            win.Show();timer.Start();
        }
        static void Edit(Clip c,IntPtr source=default(IntPtr)) {
            EditTags(new[]{c},false,source);
        }
        static void EditTags(Clip[] clips,bool batch,IntPtr source){
            var c=clips[0];
            if(toast!=null) toast.Close();
            if(editor!=null) editor.Close();
            var win=editor=new Window{Title="摘页 · 设置标签",Width=435,SizeToContent=SizeToContent.Height,
                ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterScreen,
                Background=Brushes.White,FontFamily=main.FontFamily,Topmost=true,Icon=main.Icon};
            var panel=new StackPanel{Margin=new Thickness(22)};
            panel.Children.Add(new TextBlock{Text=batch?"为 "+clips.Length+" 条摘录设置标签":"已保存摘录",FontSize=18,FontWeight=FontWeights.Bold,Foreground=Paint(c.Color)});
            panel.Children.Add(new TextBlock{Text=batch?"保存后，所选摘录将统一使用新标签。":c.Text,FontSize=14,TextWrapping=TextWrapping.Wrap,MaxHeight=64,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,9,0,15)});
            var box=new ComboBox{IsEditable=true,IsTextSearchEnabled=false,ItemsSource=lib.Tags.Select(x=>x.Tag).ToArray(),Text=batch?"":c.Tag,FontSize=16,Padding=new Thickness(7)};
            panel.Children.Add(box);
            var ok=new Button{Content="保存标签",HorizontalAlignment=HorizontalAlignment.Right,Style=(Style)main.Resources[typeof(Button)],FontSize=14};
            var bottom=new DockPanel{Margin=new Thickness(0,15,0,0)};
            DockPanel.SetDock(ok,Dock.Right);bottom.Children.Add(ok);
            bottom.Children.Add(new TextBlock{Text="输入新标签或选择已有标签",VerticalAlignment=VerticalAlignment.Center,Foreground=Paint("#516866")});
            panel.Children.Add(bottom);win.Content=panel;
            Action close=()=>{win.Close();if(source!=IntPtr.Zero) SetForegroundWindow(source);};
            Action save=()=>{
                if(batch){
                    var tag=box.Text.Trim();
                    if(tag.Length==0)return;
                    close();
                    Apply(clips,item=>lib.Retag(item,tag),"设置标签","新标签为「"+tag+"」。");
                    return;
                }
                var updated=lib.Retag(c,box.Text);Refresh();close();Notify("已保存   ·   "+updated.Tag,updated);
            };
            ok.Click+=(s,e)=>save();
            win.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape){e.Handled=true;close();}
                if(e.Key==Key.Enter && !box.IsDropDownOpen){e.Handled=true;save();}
            };
            win.Closed+=(s,e)=>editor=null;
            if(batch) win.Owner=main;
            win.Loaded+=(s,e)=>{
                SetForegroundWindow(new WindowInteropHelper(win).Handle);win.Activate();
                box.ApplyTemplate();
                var tb=box.Template.FindName("PART_EditableTextBox",box) as TextBox;
                if(tb!=null){
                    tb.MaxLength=64;tb.Focus();tb.SelectAll();
                    if(batch){
                        ok.IsEnabled=false;
                        tb.TextChanged+=(sender,args)=>ok.IsEnabled=!String.IsNullOrWhiteSpace(tb.Text);
                    }
                }
            };
            if(batch) win.ShowDialog(); else win.Show();
        }
    }
}
