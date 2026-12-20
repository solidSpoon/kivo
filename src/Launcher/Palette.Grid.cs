using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Kivo;
public partial class Palette
{
    string[] pins;
    bool system;
    internal bool pinOpen;
    Row Selected=>Results.SelectedItem as Row??Other.SelectedItem as Row;
    [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left,Right,Top,Bottom; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(nint h,ref Margins margins);
    void ApplyGlass()
    {
        var tint=(SolidColorBrush)Resources["Surface"];
        int dark=tint.Color.R<128?1:0,glass=3;
        DwmSetWindowAttribute(hwnd,20,ref dark,4);
        // Keep a distinct native edge even when Windows disables shadows or transparency.
        if(!SystemParameters.HighContrast)
        {
            int edge=dark==1?0x6B5D56:0xC9BBAD; // COLORREF (BGR)
            DwmSetWindowAttribute(hwnd,34,ref edge,4);
        }
        var margins=new Margins{Left=-1};
        if(SystemParameters.HighContrast || DwmSetWindowAttribute(hwnd,38,ref glass,4)!=0 ||
           DwmExtendFrameIntoClientArea(hwnd,ref margins)!=0)return;
        HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor=Colors.Transparent;
        var c=tint.Color;c.A=204;
        Background=new SolidColorBrush(c);
    }
    internal static void FadeIn(UIElement root)
    {
        if(SystemParameters.ClientAreaAnimation)
            root.BeginAnimation(OpacityProperty,new DoubleAnimation(.65,1,TimeSpan.FromMilliseconds(140)){FillBehavior=FillBehavior.Stop});
    }
    int toast;
    async void Notify(string text)
    {
        int ticket=++toast;
        Status.Text=text;
        Notice.Visibility=Visibility.Visible;
        await System.Threading.Tasks.Task.Delay(2400);
        if(ticket==toast)Notice.Visibility=Visibility.Collapsed;
    }
    void ResizeMenu(int height)
    {
        if(!IsVisible || opening || hwnd==0 || closing)return;
        double scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
        var area=Forms.Screen.FromHandle(hwnd).WorkingArea;
        int pixels=Math.Min(area.Height,(int)Math.Round(height*scale));
        if(Math.Abs(ActualHeight*scale-pixels)>1)
            SetWindowPos(hwnd,0,0,0,Math.Min(area.Width,(int)(716*scale)),pixels,0x16);
    }
    void Draw()
    {
        queued=false;
        bool search=!string.IsNullOrWhiteSpace(Query.Text);
        Hint.Visibility=Query.Text.Length==0?Visibility.Visible:Visibility.Hidden;
        var groups=search?(catalog.Results(Query.Text).Select(For).ToArray(),Array.Empty<Row>(),false):MenuRows(system);
        var items=groups.Item1;
        Heading.Text=search?"":loading && items.Length==0?"正在索引应用…":"常用应用";
        Heading.Height=search?14:42;
        Section.Visibility=Other.Visibility=search?Visibility.Collapsed:Visibility.Visible;
        SectionTitle.Text=system?"系统工具":"其他应用";
        Tools.Content=system?"‹  返回应用":"系统工具  ›";
        Tools.Visibility=groups.Item3?Visibility.Visible:Visibility.Hidden;
        int lines=search?Math.Clamp((items.Length+5)/6,1,4):1;
        Results.Height=lines*98;
        if(Results.ItemsSource is not Row[] old || !items.SequenceEqual(old))Results.ItemsSource=items;
        if(Other.ItemsSource is not Row[] rest || !groups.Item2.SequenceEqual(rest))Other.ItemsSource=groups.Item2;
        Empty.Visibility=search && items.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(page==Page.Search)ResizeMenu(search?100+98*lines:566);
        if(items.Length>0)SelectRow(0);
        if(!search && Other.Items.Count>0)Other.ScrollIntoView(Other.Items[0]);
    }
    void ToggleSystem(object sender,RoutedEventArgs e)
    {
        system=!system;
        Draw();
        if(Other.Items.Count>0)SelectRow(Results.Items.Count);
        Query.Focus();
    }
    void SelectRow(int index)
    {
        bool top=index<Results.Items.Count;
        var list=top?Results:Other;
        (top?Other:Results).SelectedIndex=-1;
        list.SelectedIndex=top?index:index-Results.Items.Count;
        if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
    }
    internal static int MoveSelection(int index,int first,int total,Key key)
    {
        if(total<1)return -1;
        if(key==Key.Left)return (index+total-1)%total;
        if(key==Key.Right)return (index+1)%total;
        if(key==Key.Down)
        {
            if(index<first && first<total && first<=6)return Math.Min(first+index,total-1);
            return Math.Min(total-1,index+6);
        }
        if(first>0 && index>=first && first<=6 && index-first<6)return Math.Min(first-1,index-first);
        return Math.Max(0,index-6);
    }
    void Keys(object sender,KeyEventArgs e)
    {
        if(page==Page.PadConfirm && e.IsRepeat && e.Key is Key.Enter or Key.Space){e.Handled=true;return;}
        if(e.Key==Key.Escape)
        {
            e.Handled=true;
            if(page!=Page.Search)Back(null,null);
            else if(system && Query.Text.Length==0)ToggleSystem(null,null);
            else Hide();
            return;
        }
        if(page!=Page.Search || !Query.IsKeyboardFocusWithin)return;
        if(queued)Draw();
        int first=Results.Items.Count,n=first+Other.Items.Count;
        if(n==0)return;
        if(e.Key is Key.Left or Key.Right or Key.Up or Key.Down && Keyboard.Modifiers==ModifierKeys.None)
        {
            e.Handled=true;
            int index=Results.SelectedIndex>=0?Results.SelectedIndex:first+Other.SelectedIndex;
            SelectRow(MoveSelection(index,first,n,e.Key));
        }
        else if(e.Key==Key.Enter && !e.IsRepeat && Selected is Row row)
        {
            e.Handled=true;
            var mods=Keyboard.Modifiers;
            if(mods==ModifierKeys.None || mods==ModifierKeys.Shift)_=Run(row,mods==ModifierKeys.Shift);
        }
    }
    void Clicked(object sender,MouseButtonEventArgs e)
    {
        if(sender is not ListBoxItem {DataContext:Row row} || queued)return;
        e.Handled=true;
        int index=Results.Items.IndexOf(row);
        SelectRow(index<0?Results.Items.Count+Other.Items.IndexOf(row):index);
        _=Run(row);
    }
    Row[] Favorites()
    {
        var apps=catalog.Grid(false).Concat(catalog.Grid(true)).ToArray();
        var pinned=pins.Select(id=>apps.FirstOrDefault(a=>a.Detail==id || a.AlternatePaths.Contains(id)))
            .Where(x=>x!=null).Distinct().Take(6).ToArray();
        foreach(var row in rows.Values)row.PinMark=pinned.Contains(row.Entry)?Visibility.Visible:Visibility.Collapsed;
        foreach(var x in pinned)For(x).PinMark=Visibility.Visible;
        return pinned.Concat(catalog.Results("")).Concat(apps.Where(x=>!x.Tool)).Distinct().Take(6).Select(For).ToArray();
    }
    void PinMenu(object sender,MouseButtonEventArgs e)
    {
        if(sender is not ListBoxItem {DataContext:Row row} item || row.Kind!="")return;
        e.Handled=true;
        ShowPin(row,item);
    }
    internal void ShowPin(Row row,FrameworkElement anchor)
    {
        if(pinOpen || row.Kind!="")return;
        var fixedApps=Favorites().Where(r=>r.PinMark==Visibility.Visible).Select(r=>r.Entry.Detail).ToList();
        bool remove=fixedApps.Contains(row.Entry.Detail);
        var menu=new ContextMenu();
        var action=new MenuItem{Header=remove?"取消固定":fixedApps.Count==6?"已固定 6 个应用":"固定到常用应用",
            IsEnabled=remove || fixedApps.Count<6,Padding=new Thickness(14,10,14,10),FontSize=15};
        action.Click+=(_,_)=>{
            if(remove)fixedApps.Remove(row.Entry.Detail);else fixedApps.Add(row.Entry.Detail);
            try
            {
                Preferences.Pins=fixedApps.ToArray();
                pins=fixedApps.ToArray();
                rows.Clear();
                Draw();
                if(drawer?.IsOpen==true)drawer.Reload();
            }
            catch(Exception error){Program.Log(error);Notify("无法保存固定应用");}
        };
        menu.Items.Add(action);
        menu.PlacementTarget=anchor;
        menu.Closed+=(_,_)=>{pinOpen=false;if(IsVisible && page==Page.Search)Query.Focus();};
        pinOpen=true;
        menu.IsOpen=true;
    }
}
