using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Kivo;

public partial class TabletDrawer : Window
{
    readonly Palette owner;
    bool quitting;
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    internal nint Handle=>new WindowInteropHelper(this).Handle;
    internal TabletDrawer(Palette owner)
    {
        this.owner=owner;
        InitializeComponent();
        foreach(string key in new[]{"Surface","Field","Ink","Muted","Line","Tint","Accent","Edge"})Resources[key]=owner.Resources[key];
        Icon=BitmapFrame.Create(new Uri(TabletTaskbar.IconPath),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        SourceInitialized+=(_,_)=>SetIdentity(false);
        ShowInTaskbar=true;
        ShowActivated=false;
        WindowState=WindowState.Minimized;
        StateChanged+=(_,_)=>{
            if(WindowState!=WindowState.Normal || quitting){glide.Stop();ResetGesture();return;}
            var screen=Forms.Screen.FromPoint(Forms.Cursor.Position);
            Position(screen);
            owner.RefreshIfStale();
            Reload();
            Palette.FadeIn((UIElement)Content);
            Dispatcher.InvokeAsync(()=>{if(IsOpen)Position(screen);});
        };
        Deactivated+=(_,_)=>{if(!owner.pinOpen)CollapseMenu();};
        hold.Tick+=(_,_)=>{
            hold.Stop();
            if(!gesture.CanTap || pressed?.DataContext is not Row row)return;
            var anchor=pressed;
            ResetGesture();
            owner.ShowPin(row,anchor);
        };
        PreviewMouseRightButtonUp+=(_,e)=>{
            if(Hit(e.GetPosition(this)) is Button {DataContext:Row row} b){e.Handled=true;owner.ShowPin(row,b);}
        };
        Closing+=(_,e)=>{if(!quitting){e.Cancel=true;CollapseMenu();}};
        PreviewMouseWheel+=Wheel;
        PreviewMouseMove+=(_,e)=>{if(IsMouseCaptured && finger==null)Drag(e.GetPosition(this));};
        LostMouseCapture+=(_,_)=>{if(finger==null && gesture.Active)ResetGesture();};
        LostTouchCapture+=(_,e)=>{if(finger==e.TouchDevice)ResetGesture();};
        glide.Tick+=(_,_)=>SmoothScroll();
    }
    internal bool IsOpen=>IsVisible && WindowState==WindowState.Normal;
    internal void ShutDown(){quitting=true;if(Handle!=0)SetIdentity(true);Close();}
    internal void CollapseMenu()
    {
        if(!quitting && IsOpen)WindowState=WindowState.Minimized;
    }
    internal void Position(Forms.Screen screen)
    {
        var area=screen.WorkingArea;
        var scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
        double fit=Math.Min(1.22,Math.Max(1,area.Width*.8/(820*scale)));
        fit=Math.Min(fit,Math.Min(area.Width/(876*scale),area.Height/(698*scale)));
        int w=(int)(876*scale*fit),h=(int)(698*scale*fit);
        SetWindowPos(Handle,0,area.Left+(area.Width-w)/2,area.Bottom-h,w,h,0x14);
    }
    bool tools;
    internal void Reload()=>ShowGroup(false);
    void ToggleTools(object sender,RoutedEventArgs e)=>ShowGroup(!tools);
    void ShowGroup(bool system)
    {
        tools=system;
        var data=owner.MenuRows(tools);
        GroupTitle.Text=tools?"系统工具":"其他应用";
        FolderIcon.Text=tools?"\uE72B":"\uE8B7";
        FolderLabel.Text=tools?"返回应用":"系统工具";
        ToolsButton.Visibility=data.hasTools?Visibility.Visible:Visibility.Collapsed;
        Recent.ItemsSource=data.recent;
        Apps.ItemsSource=data.all;

        glide.Stop();
        ListScroll.ScrollToTop();
    }
    readonly DrawerGesture gesture=new();
    readonly DrawerWheel wheel=new();
    readonly System.Windows.Threading.DispatcherTimer glide=new(){Interval=TimeSpan.FromMilliseconds(16)};
    double goal;
    TouchDevice finger;
    Button pressed;
    long ignoreClickUntil;

    void Wheel(object sender,MouseWheelEventArgs e)
    {
        e.Handled=true;
        if(finger!=null)return;
        if(gesture.Active)ResetGesture();
        var now=Environment.TickCount64;
        ignoreClickUntil=now+120;
        if(!glide.IsEnabled)goal=ListScroll.VerticalOffset;
        goal=Math.Clamp(goal+wheel.Distance(e.Delta,now),0,ListScroll.ScrollableHeight);
        glide.Start();
    }
    void SmoothScroll()
    {
        double y=ListScroll.VerticalOffset;
        if(Math.Abs(goal-y)<2 || !IsOpen)
        {
            glide.Stop();
            ListScroll.ScrollToVerticalOffset(goal);
            return;
        }
        ListScroll.ScrollToVerticalOffset(y+(goal-y)*.32);
    }
    void Scrolled(object sender,ScrollChangedEventArgs e)
    {
        if(ThumbBar==null || e.ExtentHeight<=0 || e.ViewportHeight<=8)return;
        var h=e.ViewportHeight-8;
        if(e.VerticalChange!=0)ScrollTrack.BeginAnimation(OpacityProperty,new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(850)));
        ThumbBar.Height=Math.Min(h,Math.Max(30,h*e.ViewportHeight/e.ExtentHeight));
        ThumbBar.Margin=new Thickness(0,(h-ThumbBar.Height)*e.VerticalOffset/Math.Max(1,ListScroll.ScrollableHeight),0,0);
    }
    Button Hit(Point p)
    {
        var node=InputHitTest(p) as DependencyObject;
        while(node!=null && node!=this)
        {
            if(node is Button b)return b.IsEnabled?b:null;
            node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
        }
        return null;
    }
    void Begin(Point point)
    {
        glide.Stop();
        pressed=Environment.TickCount64<ignoreClickUntil?null:Hit(point);
        if(pressed!=null)pressed.Opacity=.62;
        if(pressed?.DataContext is Row)hold.Start();
        gesture.Begin(point,ListScroll.VerticalOffset);
    }
    void Drag(Point point)
    {
        if(!gesture.Active)return;
        var y=gesture.Move(point);
        if(!gesture.CanTap)
        {
            if(pressed!=null)pressed.Opacity=1;
            pressed=null;
            ListScroll.ScrollToVerticalOffset(y);
        }
    }
    void Finish(Point point)
    {
        Drag(point);
        var button=pressed;
        bool tap=gesture.CanTap && button!=null && Hit(point)==button;
        ResetGesture();
        if(tap)button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void ResetGesture()
    {
        hold.Stop();
        gesture.Cancel();
        if(pressed!=null)pressed.Opacity=1;
        pressed=null;
        var device=finger;
        finger=null;
        if(device?.Captured==this)device.Capture(null);
        if(IsMouseCaptured)ReleaseMouseCapture();
    }
    void FingerDown(object sender,TouchEventArgs e)
    {
        e.Handled=true;
        if(finger!=null || gesture.Active){ResetGesture();return;}
        if(!e.TouchDevice.Capture(this))return;
        finger=e.TouchDevice;
        Begin(e.GetTouchPoint(this).Position);
    }
    void FingerMove(object sender,TouchEventArgs e)
    {
        e.Handled=true;
        if(e.TouchDevice==finger)Drag(e.GetTouchPoint(this).Position);
    }
    void FingerUp(object sender,TouchEventArgs e)
    {
        e.Handled=true;
        if(e.TouchDevice!=finger)return;
        var point=e.GetTouchPoint(this).Position;
        finger=null;
        e.TouchDevice.Capture(null);
        Finish(point);
    }
    void BeginSwipe(object sender,MouseButtonEventArgs e)
    {
        e.Handled=true;
        if(finger!=null)return;
        if(CaptureMouse())Begin(e.GetPosition(this));
    }
    void EndSwipe(object sender,MouseButtonEventArgs e)
    {
        e.Handled=true;
        if(finger!=null || !IsMouseCaptured)return;
        var point=e.GetPosition(this);
        Finish(point);
        if(IsMouseCaptured)ReleaseMouseCapture();
    }
    readonly DispatcherTimer hold=new(){Interval=TimeSpan.FromMilliseconds(580)};
    void SetIdentity(bool clear)
    {
        try{TabletTaskbar.Configure(Handle,clear);}
        catch(Exception ex){Program.Log(ex);}
    }
    internal void SetSession(bool enabled)
    {
        if(enabled){WindowState=WindowState.Minimized;Show();}
        else if(IsVisible){CollapseMenu();Hide();}
    }
    void SearchApps(object sender,RoutedEventArgs e)=>owner.Open();
    void KeyDownMenu(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){if(tools)Reload();else CollapseMenu();}
        if(e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            var buttons=Recent.Items.Cast<Row>().Select((r,i)=>Recent.ItemContainerGenerator.ContainerFromIndex(i))
                .Concat(Apps.Items.Cast<Row>().Select((r,i)=>Apps.ItemContainerGenerator.ContainerFromIndex(i)))
                .OfType<FrameworkElement>().ToArray();
            int idx=Array.FindIndex(buttons,b=>b.IsKeyboardFocusWithin);
            if(buttons.Length!=0)
            {
                var cell=buttons[idx<0?0:Palette.MoveSelection(idx,Recent.Items.Count,buttons.Length,e.Key)];
                cell.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                cell.BringIntoView();
            }
            e.Handled=true;
        }
        if(e.Key==Key.PageUp)ListScroll.PageUp();
        if(e.Key==Key.PageDown)ListScroll.PageDown();
    }
    void Dismiss(object sender,RoutedEventArgs e)=>CollapseMenu();
    void PadControl(object sender,RoutedEventArgs e){owner.MenuControl();}
    void Launch(object sender,RoutedEventArgs e)
    {
        if(sender is Button { DataContext:Row row })owner.MenuLaunch(row);
    }
}

public partial class Palette
{
    TabletDrawer drawer;
    internal (Row[] recent,Row[] all,bool hasTools) MenuRows(bool tools)
    {
        var recent=Favorites().Select(r=>r.Entry).ToArray();
        var rest=catalog.Grid(tools).Where(x=>tools || !recent.Contains(x));
        return (recent.Select(For).ToArray(),rest.Select(For).ToArray(),catalog.All.Any(x=>x.Tool));
    }
    internal void MenuControl()
    {
        drawer.CollapseMenu();
        Open();
        if(page==Page.Search)
        {
            if(catalog.PadEnabled)PadOptions(null,null);
            else Settings(null,null);
        }
    }
    internal void MenuLaunch(Row row)
    {
        if(page!=Page.Search || busy || resolving){drawer.CollapseMenu();Open();return;}
        generation++;
        _=Run(row,false,drawer);
    }
}
