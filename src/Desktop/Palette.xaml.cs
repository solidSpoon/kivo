using System;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Windowing;
using Windows.System;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Graphics;
using Forms = System.Windows.Forms;

namespace Kivo;

public sealed class Row
{
    public Entry Source;
    public string Name => Source.Title;
    public string Hint => Source.Detail;
    public string Kind {get;set;}
    public string Symbol {get;set;}
    public BitmapImage Icon {get;set;}
}

internal sealed class Shortcut : Forms.NativeWindow
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint window,int id,uint mod,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint window,int id);
    readonly Action toggle;
    public Shortcut(Action callback)
    {
        toggle=callback;
        CreateHandle(new Forms.CreateParams { Parent = -3 });
    }
    public static readonly string[] Names={"Alt + Space","Ctrl + Alt + Space","Ctrl + Shift + Space"};
    public string Bind()
    {
        UnregisterHotKey(Handle,1);
        int choice=Preferences.Shortcut;
        uint[] modifiers={1,3,6};
        for(int i=0;i<3;i++)
        {
            int index=(choice+i)%3;
            if(RegisterHotKey(Handle,1,0x4000u|modifiers[index],32))
                return i==0 ? "Kivo    ·    "+Names[index] : "快捷键被占用，改用 "+Names[index];
        }
        return "快捷键已占用，请点击托盘图标";
    }
    protected override void WndProc(ref Forms.Message m)
    {
        if(m.Msg==0x312) toggle();
        else base.WndProc(ref m);
    }
    public void Release() { UnregisterHotKey(Handle,1); DestroyHandle(); }
}

public sealed partial class Palette : Window
{
    readonly Catalog catalog = new();
    readonly Dictionary<Entry,Row> cache=new();
    readonly Shortcut shortcut;
    readonly Forms.NotifyIcon tray;
    bool modal, loading;
    readonly nint hwnd;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint window);

    public Palette()
    {
        InitializeComponent();
        hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);
        SystemBackdrop=new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop();
        SetPluginVisibility(Preferences.KeyboardEnabled);
        var presenter=(OverlappedPresenter)AppWindow.Presenter;
        presenter.IsResizable=false;
        presenter.IsMaximizable=false;
        presenter.IsMinimizable=false;
        presenter.SetBorderAndTitleBar(false,false);
        presenter.IsAlwaysOnTop=true;
        AppWindow.IsShownInSwitchers=false;
        var queue=DispatcherQueue;
        shortcut=new Shortcut(()=>queue.TryEnqueue(()=>{
            if (AppWindow.IsVisible && !modal) AppWindow.Hide(); else Open();
        }));
        tray=new Forms.NotifyIcon {Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath),Visible=true};
        tray.MouseClick+=(_,_)=>queue.TryEnqueue(Open);
        Retry(null,null);
        Activated+=(_,e)=>{
            if(modal) return;
            if(e.WindowActivationState==WindowActivationState.Deactivated) AppWindow.Hide();
            else queue.TryEnqueue(()=>{if(!modal && AppWindow.IsVisible) FocusSearch();});
        };
        Closed+=(_,_)=>{tray.Dispose(); shortcut.Release();};
        Refresh(null,null);
    }

    public void Open()
    {
        if(!modal)
        {
            var area=Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            AppWindow.Move(new PointInt32(area.Left+area.Width/3,area.Top+area.Height/4));
            double scale=GetDpiForWindow(hwnd)/96d;
            int w=Math.Min(area.Width,(int)(680*scale)), h=Math.Min(area.Height,(int)(490*scale));
            AppWindow.MoveAndResize(new RectInt32(area.Left+(area.Width-w)/2,area.Top+(area.Height-h)/3,w,h));
            directText=""; selectAll=false;

            Draw();
        }
        AppWindow.Show();
        Activate();
        SetForegroundWindow(hwnd);
        if(!modal) { FocusSearch(); Status.Text=catalog.KeyboardEnabled && Preferences.Pending?"映射已保存，等待重启":tray.Text; }
    }
    void Retry(object sender,RoutedEventArgs args) => tray.Text=Status.Text=shortcut.Bind();
    void Quit(object sender,RoutedEventArgs args) => Close();

    async void Refresh(object sender,RoutedEventArgs args)
    {
        if(loading) return;
        loading=true;
        Draw();
        try
        {
            var entries=await Task.Run(Catalog.Discover);
            catalog.All.Clear();
            cache.Clear();
            catalog.All.Add(catalog.Keyboard);
            catalog.All.Add(catalog.Settings);
            catalog.All.AddRange(entries);
        }
        catch(Exception ex){App.Log(ex); Status.Text="索引失败，请重试";}
        finally { loading=false; Draw(); }
    }
    Row Make(Entry e)
    {
        if(cache.TryGetValue(e,out var row)) return row;
        bool key=e==catalog.Keyboard, settings=e==catalog.Settings;
        row=new Row{Source=e,Kind=settings?"设置":key?"插件":"",Symbol=settings?"\uE713":key?"\uE765":""};
        cache[e]=row;
        return row;
    }
    void IconReady(object sender,RoutedEventArgs args) => UpdateImage((Image)sender);
    void IconChanged(FrameworkElement sender,DataContextChangedEventArgs args) => UpdateImage((Image)sender);
    async void UpdateImage(Image image)
    {
        image.Source=null;
        if (image.DataContext is not Row row || row.Source==catalog.Keyboard || row.Source==catalog.Settings) return;
        try
        {
            if(row.Icon==null)
            {
                var bitmap=new BitmapImage();
                if(row.Hint.StartsWith(@"shell:AppsFolder\"))
                {
                    var info=Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(row.Hint.Substring(17));
                    using var logo=await info.DisplayInfo.GetLogo(new Windows.Foundation.Size(48,48)).OpenReadAsync();
                    await bitmap.SetSourceAsync(logo);
                }
                else
                {
                    var data=await Task.Run(()=>{
                        using var icon=System.Drawing.Icon.ExtractAssociatedIcon(row.Hint);
                        using var bmp=icon.ToBitmap();
                        using var stream=new MemoryStream();
                        bmp.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                        return stream.ToArray();
                    });
                    using var buffer=new MemoryStream(data);
                    using var random=buffer.AsRandomAccessStream();
                    await bitmap.SetSourceAsync(random);
                }
                row.Icon=bitmap;
            }
            if(image.DataContext==row) image.Source=row.Icon;
        }
        catch(Exception ex){Debug.WriteLine(ex.Message);}
    }
    void Draw()
    {
        if(Matches==null) return;
        var text=directText;
        Typed.Text=text;
        Hint.Visibility=text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Caret.Visibility=selectAll?Visibility.Collapsed:Visibility.Visible;
        Selection.Background=selectAll?new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(80,125,125,255)):null;
        var rows=catalog.Results(text).Select(Make).ToArray();
        Heading.Text=loading?"正在索引应用…":rows.Length==0?"没有匹配项，试试其他名称":string.IsNullOrWhiteSpace(text)?"最近与常用":"搜索结果";
        if(Matches.ItemsSource is not Row[] current || !current.SequenceEqual(rows))
            Matches.ItemsSource=rows;
        if(rows.Length>0){ Matches.SelectedIndex=0; Matches.ScrollIntoView(rows[0]); }
    }
    bool selectAll;
    string directText="";
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    void FocusDirect(object sender,RoutedEventArgs args)
    {
        if(!selectAll) return;
        selectAll=false;
        RequestDraw();
    }
    bool dirty;
    void RequestDraw()
    {
        if(dirty) return;
        dirty=true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High,Flush);
    }
    void Flush()
    {
        if(!dirty) return;
        dirty=false;
        Draw();
    }
    void FocusSearch()=>DirectField.Focus(FocusState.Programmatic);
    void SetPluginVisibility(bool enabled)
    {
        catalog.KeyboardEnabled=enabled;
        KeyboardMenu.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
    }
    void Insert(string value)
    {
        directText=(selectAll?"":directText)+value;
        selectAll=false;
        RequestDraw();
    }
    async void Paste()
    {
        try
        {
            var data=Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if(data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
            {
                var text=await data.GetTextAsync();
                if(AppWindow.IsVisible && !modal) Insert(text.ReplaceLineEndings(" ").Trim());
            }
        }
        catch(Exception ex){App.Log(ex);}
    }
    bool Direct(VirtualKey key)
    {
        if(DirectField.FocusState==FocusState.Unfocused) return false;
        bool Held(VirtualKey vk)=>GetKeyState((int)vk)<0;
        if(Held(VirtualKey.Menu) || Held(VirtualKey.LeftWindows) || Held(VirtualKey.RightWindows)) return false;
        if(Held(VirtualKey.Control))
        {
            if(key==VirtualKey.A){selectAll=true;RequestDraw();}
            else if(key==VirtualKey.V) Paste();
            else if(key==VirtualKey.Back){selectAll=true;Insert("");}
            else return false;
        }
        else if(key==VirtualKey.Back || key==VirtualKey.Delete)
        {
            if(!selectAll && directText.Length>0)
                directText=directText[..System.Globalization.StringInfo.ParseCombiningCharacters(directText)[^1]];
            Insert("");
        }
        else if(key>=VirtualKey.A && key<=VirtualKey.Z)
            Insert(((char)((int)key+(Held(VirtualKey.Shift)?0:32))).ToString());
        else if(key>=VirtualKey.Number0 && key<=VirtualKey.Number9) Insert(((char)key).ToString());
        else if(key>=VirtualKey.NumberPad0 && key<=VirtualKey.NumberPad9) Insert(((int)key-96).ToString());
        else if(key==VirtualKey.Space) Insert(" ");
        else if((int)key==189) Insert(Held(VirtualKey.Shift)?"_":"-");
        else if((int)key==190) Insert(".");
        else return false;
        return true;
    }
    void Keys(object sender,KeyRoutedEventArgs e)
    {
        if(modal) return;
        if(Direct(e.Key)){e.Handled=true;return;}
        Flush();
        int n=Matches.Items.Count;
        if(e.Key==VirtualKey.Escape) AppWindow.Hide();
        else if(e.Key==VirtualKey.Enter && Matches.SelectedItem is Row row && (DirectField.FocusState!=FocusState.Unfocused || Matches.FocusState!=FocusState.Unfocused)) Run(row);
        else if(n>0 && (e.Key==VirtualKey.Up || e.Key==VirtualKey.Down))
        {
            Matches.SelectedIndex=(Matches.SelectedIndex+n+(e.Key==VirtualKey.Down?1:-1))%n;
            Matches.ScrollIntoView(Matches.SelectedItem);
        }
        else return;
        e.Handled=true;
    }
    void Clicked(object sender,ItemClickEventArgs e)=>Run((Row)e.ClickedItem);
    void Run(Row row)
    {
        if(row.Source==catalog.Settings) {Settings(null,null);return;}
        if(row.Source==catalog.Keyboard) {ShowMap(null,null); return;}
        try { catalog.Launch(row.Source); AppWindow.Hide(); }
        catch(Exception ex){Status.Text="打开失败，请刷新应用列表"; App.Log(ex);}
    }

    async void Settings(object sender,RoutedEventArgs args)
    {
        if(modal) return;
        modal=true;
        try
        {
            var page=new StackPanel {Spacing=10, MinWidth=370};
            Grid Option(string glyph,string title,Control control)
            {
                var grid=new Grid {ColumnSpacing=12,Padding=new Thickness(10,5,0,5)};
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                grid.Children.Add(new FontIcon{Glyph=glyph,FontSize=18});
                var label=new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center};
                Grid.SetColumn(label,1);
                grid.Children.Add(label);
                Grid.SetColumn(control,2);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control,title);
                grid.Children.Add(control);
                return grid;
            }
            var start=new ToggleSwitch {IsOn=Preferences.Startup,OnContent="",OffContent="",MinWidth=54};
            var keys=new ToggleSwitch {IsOn=catalog.KeyboardEnabled,OnContent="",OffContent="",MinWidth=54};
            var combo=new ComboBox {ItemsSource=Shortcut.Names,SelectedIndex=Preferences.Shortcut,MinWidth=172};
            var clear=new CheckBox {Content="清空最近使用记录",Margin=new Thickness(10,2,0,0)};
            page.Children.Add(Option("\uE7E8","登录后自动启动",start));
            page.Children.Add(Option("\uE92E","呼出快捷键",combo));
            page.Children.Add(new Border{Height=1,Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(50,140,140,160))});
            page.Children.Add(Option("\uE765","键盘映射插件",keys));
            page.Children.Add(new TextBlock{Text="关闭后隐藏搜索和菜单入口，已应用的键位保持不变。",FontSize=12,Opacity=.7,Margin=new Thickness(10,-4,0,4),TextWrapping=TextWrapping.Wrap});
            page.Children.Add(clear);
            var dialog=new ContentDialog {XamlRoot=Root.XamlRoot,Title="Kivo 设置",Content=page,PrimaryButtonText="保存",CloseButtonText="取消"};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary) return;
            Preferences.KeyboardEnabled=keys.IsOn;
            SetPluginVisibility(keys.IsOn);
            Preferences.Startup=start.IsOn;
            Preferences.Shortcut=combo.SelectedIndex;
            if(clear.IsChecked==true) catalog.ClearHistory();
            Retry(null,null);
            Draw();
        }
        catch(Exception ex){App.Log(ex); Status.Text="保存设置失败，请检查权限";}
        finally { modal=false; FocusSearch(); }
    }

    async void ShowMap(object sender,RoutedEventArgs args)
    {
        if(modal || !catalog.KeyboardEnabled) return;
        modal=true;
        try
        {
            var state=Layout.Read();
            bool restore=state==Layout.Status.Managed || state==Layout.Status.Interrupted;
            bool conflict=state==Layout.Status.Conflict;
            var panel=new StackPanel{Spacing=10};
            panel.Children.Add(new TextBlock {Text=Preferences.Pending?"已保存，等待重启 Windows 后生效。":conflict?"检测到其他映射或备份，已阻止修改。":restore?"已保存 Kivo 配置，可恢复原始布局。":"Mac → Windows   ·   所有键盘和用户", TextWrapping=TextWrapping.Wrap});
            string[] names={"左 Command   ·   左 Win","左 Option   ·   左 Alt","右 Command   ·   右 Win","右 Option   ·   右 Alt"};
            string[] targets={"左 Alt","左 Win","右 Alt","右 Ctrl"};
            for(int i=0;i<4;i++)
            {
                var grid=new Grid();
                grid.Children.Add(new TextBlock{Text=names[i]});
                grid.Children.Add(new TextBlock{Text="→    "+targets[i],HorizontalAlignment=HorizontalAlignment.Right});
                panel.Children.Add(grid);
            }
            panel.Children.Add(new TextBlock{Text="更改需要管理员权限，重启电脑后生效。应用前请关闭 PowerToys 键盘管理器，避免重复映射。",TextWrapping=TextWrapping.Wrap,FontSize=13});
            var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="键盘映射",Content=panel,PrimaryButtonText=conflict?"":restore?"恢复原始布局":"应用映射",CloseButtonText="返回",DefaultButton=ContentDialogButton.Close};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary) return;
            using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath,restore?"--restore":"--apply"){UseShellExecute=true,Verb="runas"});
            await child.WaitForExitAsync();
            if(child.ExitCode==0)
            {
                Preferences.Pending=true;
                var prompt=new ContentDialog {XamlRoot=Root.XamlRoot, Title="映射已保存",
                    Content="重启 Windows 后键位才会改变。请先保存正在编辑的内容。",PrimaryButtonText="立即重启",CloseButtonText="稍后重启",DefaultButton=ContentDialogButton.Close};
                if(await prompt.ShowAsync()==ContentDialogResult.Primary)
                    Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory,"shutdown.exe"),"/r /t 0"){CreateNoWindow=true,UseShellExecute=false});
            }
            Status.Text=child.ExitCode==0?"已保存，请重启电脑后使用":"未完成，请检查系统映射和权限";
        }
        catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223){Status.Text="已取消授权";}
        catch(Exception ex){App.Log(ex); Status.Text="无法更改键盘映射";}
        finally {modal=false; Activate(); FocusSearch();}
    }
}
