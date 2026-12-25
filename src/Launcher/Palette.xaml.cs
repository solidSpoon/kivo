using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace Kivo;

public partial class Palette : Window
{
    readonly Catalog catalog;
    readonly string[] names={"Alt + Space","Ctrl + Alt + Space","Ctrl + Shift + Space"};
    Forms.NotifyIcon tray;
    nint hwnd;
    bool loading,closing,busy,queued,opening,resolving;
    WindowRouter router;
    int generation;
    string binding;
    enum Page { Search, Settings, Mapping, Restart, PadSetup, PadConfirm, PadRunning, PadError }
    Page page;
    bool restore;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint h,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint h,int id);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h,int attribute,ref int value,int size);

    public Palette() : this(new Catalog()) {}
    internal Palette(Catalog index)
    {
        catalog=index;
        InitializeComponent();
        pins=Preferences.Pins;
        ApplyTheme();
        PluginState(Preferences.KeyboardEnabled);
        PadState(Preferences.PadEnabled);
        Deactivated+=(_,_)=>{
            if(!opening && !pinOpen && page==Page.Search && !closing) Hide();
        };
        Closed+=(_,_)=>{closing=true;drawer?.ShutDown();pad?.Stop();router?.Dispose();UnregisterHotKey(hwnd,1);tray?.ContextMenuStrip?.Dispose();tray?.Dispose();};
    }

    void ApplyTheme()
    {
        if(!Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0)) return;
        string[] keys={"Surface","Field","Ink","Muted","Line","Tint","Accent","Edge"};
        string[] colors={"#191A23","#282A37","#F7F7FE","#BEC0CE","#343646","#403F67","#B3B0FF","#50D4DAFD"};
        for(int i=0;i<keys.Length;i++) Resources[keys[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
    }
    public void Init()
    {
        hwnd=new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd).AddHook(Messages);
        int rounded=2;
        DwmSetWindowAttribute(hwnd,33,ref rounded,4);
        router=new WindowRouter(catalog.ObserveAsync){Tracking=Preferences.ObserveApps};
        drawer=new TabletDrawer(this);
        ApplyGlass();
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath),Visible=true};
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("刷新应用列表",null,(_,_)=>Dispatcher.InvokeAsync(()=>Refresh(null,null)));
        menu.Items.Add("重新注册快捷键",null,(_,_)=>Dispatcher.InvokeAsync(()=>Rebind(null,null)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 Kivo",null,(_,_)=>Dispatcher.InvokeAsync(Close));
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left) Dispatcher.InvokeAsync(Open);};
        Rebind(null,null);
        WatchApplications();
        Refresh(null,null);
    }
    nint Messages(nint handle,int message,nint wp,nint lp,ref bool handled)
    {
        if(message==0x312 && wp==2){handled=true;pad?.Stop();return 0;}
        if(message==0x312 && wp==1)
        {
            handled=true;
            Dispatcher.InvokeAsync(()=>{if(IsVisible && page==Page.Search) Hide();else Open();});
        }
        return 0;
    }
    void Rebind(object sender,RoutedEventArgs e)
    {
        UnregisterHotKey(hwnd,1);
        int preferred=Preferences.Shortcut;
        uint[] mods={1,3,6};
        binding="快捷键已占用，请点击托盘图标";
        for(int i=0;i<3;i++)
        {
            int n=(i+preferred)%3;
            if(!RegisterHotKey(hwnd,1,mods[n]|0x4000u,32)) continue;
            binding=(i==0?"Kivo    ·    ":"快捷键已占用，改用 ")+names[n];
            break;
        }
        tray.Text=Status.Text=binding;
    }
    public void Open()
    {
        if(closing || opening) return;
        drawer?.CollapseMenu();
        Notice.Visibility=Visibility.Collapsed;
        system=false;
        generation++;
        opening=true;
        try
        {
            if(page==Page.Search)
            {
                RefreshIfStale();
                Query.Clear();
                Draw();
                if(binding.StartsWith("快捷键已占用"))Notify(binding);
                else if(catalog.KeyboardEnabled && Preferences.Pending)Notify("映射已保存，等待重启");
            }
            var target=page==Page.PadConfirm && pad!=null
                ?Forms.Screen.AllScreens.FirstOrDefault(screen=>screen.DeviceName==pad.ScreenName):null;
            var area=(target??Forms.Screen.FromPoint(Forms.Cursor.Position)).WorkingArea;
            void Locate()
            {
                var scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
                int w=Math.Min(area.Width,(int)(716*scale)),h=Math.Min(area.Height,(int)(566*scale));
                SetWindowPos(hwnd,0,area.Left+(area.Width-w)/2,area.Top+(area.Height-h)/3,w,h,0x14);
            }
            Locate();
            Show();
            Locate();
            FadeIn(Home);
            Activate();
            SetForegroundWindow(hwnd);
            if(page==Page.Search) Keyboard.Focus(Query);
        }
        finally {opening=false;}
    }
    void PluginState(bool enabled)
    {
        catalog.KeyboardEnabled=enabled;
    }
    long lastScan;
    bool refreshPending;
    internal void RefreshIfStale()
    {
        if(!loading && Environment.TickCount64-lastScan>=60000)Refresh(null,null);
    }
    void WatchApplications()
    {
        var delay=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(750)};
        delay.Tick+=(_,_)=>{delay.Stop();Refresh(null,null);};
        Closed+=(_,_)=>delay.Stop();
        void Schedule()=>Dispatcher.InvokeAsync(()=>{
            if(closing)return;
            delay.Stop();
            delay.Start();
        });
        foreach(var root in ApplicationsPlugin.Roots())
        {
            try
            {
                var watcher=new FileSystemWatcher(root.Path,root.Desktop?"*.lnk":"*"){
                    IncludeSubdirectories=!root.Desktop,
                    NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite
                };
                Closed+=(_,_)=>watcher.Dispose();
                watcher.Created+=(_,_)=>Schedule();
                watcher.Deleted+=(_,_)=>Schedule();
                watcher.Renamed+=(_,_)=>Schedule();
                watcher.Changed+=(_,_)=>Schedule();
                watcher.Error+=(_,_)=>Schedule();
                watcher.EnableRaisingEvents=true;
            }
            catch(Exception ex){Program.Log(ex);}
        }
    }
    async void Refresh(object sender,RoutedEventArgs e)
    {
        if(closing)return;
        if(loading){refreshPending=true;return;}
        loading=true;
        if(catalog.All.Count==3)Draw();
        try
        {
            var apps=await Task.Run(Catalog.Discover);
            if(closing) return;
            lastScan=Environment.TickCount64;
            if(apps.Count==catalog.All.Count-3 && apps.Zip(catalog.All.Skip(3)).All(pair=>{
                var (a,b)=pair;
                return a.Detail==b.Detail && a.Title==b.Title && a.Identity==b.Identity &&
                    a.IconPath==b.IconPath && a.IconIndex==b.IconIndex &&
                    a.AlternatePaths.SequenceEqual(b.AlternatePaths) && a.Terms.SequenceEqual(b.Terms);
            }))return;
            var selected=Selected?.Entry.Detail;
            catalog.All.Clear();
            catalog.All.Add(catalog.Keyboard);
            catalog.All.Add(catalog.Settings);
            catalog.All.Add(catalog.Pad);
            catalog.All.AddRange(apps);
            rows.Clear();
            loading=false;
            Draw();
            if(selected!=null)
            {
                var index=Results.Items.Cast<Row>().Concat(Other.Items.Cast<Row>()).ToList().FindIndex(r=>r.Entry.Detail==selected);
                if(index>=0)SelectRow(index);
            }
            if(drawer?.IsOpen==true)drawer.Reload();
        }
        catch(Exception ex){Program.Log(ex);Notify("索引失败，请重试");}
        finally
        {
            loading=false;
            if(!closing && catalog.All.Count==3)Draw();
            if(refreshPending){refreshPending=false;Refresh(null,null);}
        }
    }
    readonly System.Collections.Generic.Dictionary<Entry,Row> rows=new();
    Row For(Entry entry)
    {
        if(!rows.TryGetValue(entry,out var row))
            rows[entry]=row=new(entry,entry==catalog.Pad?"平板":entry==catalog.Keyboard?"插件":entry==catalog.Settings?"设置":"");
        return row;
    }
    void Filter(object sender,TextChangedEventArgs e)
    {
        if(queued || Results==null) return;
        queued=true;
        Dispatcher.InvokeAsync(()=>{if(queued && !closing) Draw();},DispatcherPriority.DataBind);
    }
    async Task Run(Row row,bool requestNew=false,TabletDrawer menu=null)
    {
        if(busy || closing || page!=Page.Search) return;
        if(row.Entry==catalog.Pad){PadOptions(null,null);return;}
        if(row.Entry==catalog.Keyboard){Mapping(null,null);return;}
        if(row.Entry==catalog.Settings){Settings(null,null);return;}
        if(resolving) return;
        int session=generation;
        var destination=WindowRouter.Destination(menu?.Handle??hwnd);
        void DismissLauncher(){if(menu!=null)menu.CollapseMenu();else Hide();}
        bool Current()=>!closing && generation==session;
        try
        {
            if(!requestNew)
            {
                WindowRouter.Window target;
                resolving=true;
                try {target=await router.FindAsync(row.Entry.Detail).WaitAsync(TimeSpan.FromSeconds(2));}
                finally {resolving=false;}
                if(!Current() || page!=Page.Search ||
                    (menu!=null ? !menu.IsOpen : !IsVisible || Selected!=row))return;
                var result=WindowRouter.Activate(target);
                if(result==WindowRouter.Activation.Denied)
                {
                    _=WindowRouter.PlaceAsync(target,destination,Current);
                    if(menu!=null)menu.CollapseMenu();
                    Notify("无法切换到已有窗口");
                    return;
                }
                if(result==WindowRouter.Activation.Activated)
                {
                    DismissLauncher();
                    _=WindowRouter.PlaceAsync(target,destination,Current);
                    await catalog.RecordAsync(row.Entry);
                    return;
                }
            }
            DismissLauncher();
            var before=destination==0?null:WindowRouter.VisibleWindows();
            int pid=await catalog.LaunchAsync(row.Entry);
            if(destination!=0 && Current())
                _=WindowRouter.PlaceNewAsync(row.Entry.Detail,pid,before,destination,Current);
        }
        catch(TimeoutException)
        {
            if(session==generation) Notify("查找窗口超时，Shift + Enter 新开");
        }
        catch(Exception ex)
        {
            Program.Log(ex);
            if(closing || generation!=session) return;
            Open();
            Notify("打开失败，请刷新应用列表");
        }
    }
    void Panel(Page next,string caption,string action,string text="")
    {
        page=next;
        ResizeMenu(566);
        Caption.Text=caption;
        Confirm.Content=action;
        Confirm.IsEnabled=true;
        Info.Text=text;
        Info.Visibility=next==Page.Settings?Visibility.Collapsed:Visibility.Visible;
        ScaleOptions.Visibility=next==Page.PadSetup?Visibility.Visible:Visibility.Collapsed;
        Options.Visibility=next==Page.Settings?Visibility.Visible:Visibility.Collapsed;
        Home.IsEnabled=false;
        Overlay.Visibility=Visibility.Visible;
        Cancel.Focus();
    }
    void Settings(object sender,RoutedEventArgs e)
    {
        Plugin.IsChecked=catalog.KeyboardEnabled;
        PadPlugin.IsChecked=catalog.PadEnabled;
        PadPlugin.IsEnabled=pad==null;
        Panel(Page.Settings,"插件设置","保存");
    }
    void Mapping(object sender,RoutedEventArgs e)
    {
        if(!catalog.KeyboardEnabled) return;
        try
        {
            var state=Layout.Read();
            restore=state==Layout.Status.Managed || state==Layout.Status.Interrupted;
            string note=Preferences.Pending?"已保存，等待重启 Windows。":restore?"已保存 Kivo 配置，可恢复原始布局。":"Mac → Windows  ·  所有键盘和用户";
            Panel(Page.Mapping,"键盘映射",restore?"恢复原始布局":"应用映射",note+
                "\n\n左 Command   ·   左 Win     →    左 Alt\n左 Option         ·   左 Alt      →    左 Win\n右 Command   ·   右 Win     →    右 Alt\n右 Option         ·   右 Alt      →    右 Ctrl\n\n需要管理员权限，重启后生效。请先关闭 PowerToys 键盘管理器，避免重复映射。");
            if(state==Layout.Status.Conflict){Info.Text="检测到其他映射或备份，已阻止修改。";Confirm.IsEnabled=false;}
        }
        catch(Exception ex){Program.Log(ex);Notify("无法读取系统映射");}
    }
    void Back(object sender,RoutedEventArgs e)
    {
        if(page==Page.PadConfirm || (busy && page==Page.PadSetup)) pad?.Stop();
        if(busy) return;
        ReturnToSearch();
    }
    void ReturnToSearch()
    {
        page=Page.Search;
        Overlay.Visibility=Visibility.Collapsed;
        Home.IsEnabled=true;
        Draw();
        Query.Focus();
    }
    async void Save(object sender,RoutedEventArgs e)
    {
        if(busy) return;
        try
        {
            if(page==Page.PadSetup){StartPad();return;}
            if(page==Page.PadRunning){pad?.Stop();Back(null,null);Hide();return;}
            if(page==Page.PadConfirm){pad?.Keep();ReturnToSearch();Hide();return;}
            if(page==Page.PadError){Back(null,null);return;}
            if(page==Page.Settings)
            {
                Preferences.KeyboardEnabled=Plugin.IsChecked==true;
                Preferences.PadEnabled=PadPlugin.IsChecked==true;
                PluginState(Preferences.KeyboardEnabled);
                PadState(Preferences.PadEnabled);
                Back(null,null);
            }
            else if(page==Page.Mapping)
            {
                busy=true;
                Confirm.IsEnabled=false;
                using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath,restore?"--restore":"--apply"){UseShellExecute=true,Verb="runas"});
                await child.WaitForExitAsync();
                if(child.ExitCode!=0){Info.Text="未完成，请检查系统映射和权限。";return;}
                Preferences.Pending=true;
                Panel(Page.Restart,"映射已保存","立即重启","重启 Windows 后键位才会改变。请先保存正在编辑的内容。选择返回可稍后手动重启。");
            }
            else if(page==Page.Restart)
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe"),"/r /t 0"){CreateNoWindow=true,UseShellExecute=false});
        }
        catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223){Info.Text="已取消授权";}
        catch(Exception ex){Program.Log(ex);Info.Text="未完成，请检查权限后重试。";}
        finally{if(page!=Page.PadSetup){busy=false;Confirm.IsEnabled=true;}}
    }
}
