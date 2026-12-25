using System;
using System.IO;
using System.Windows.Input;
using System.Linq;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;
using System.Windows;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace Kivo;
static class RouteTest
{
    [STAThread]
    static int Main(string[] args)
    {
        var app=new Application();
        string dir=Environment.GetEnvironmentVariable("KIVO_FIXTURE");
        if(dir!=null)
        {
            var box=new Window{Title="Kivo test window",Width=280,Height=130,Content="Kivo 窗口切换测试"};
            box.WindowStartupLocation=WindowStartupLocation.Manual;
            box.Left=70;box.Top=80;
            string state=Path.Combine(dir,Environment.ProcessId+".state");
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
            timer.Tick+=(_,_)=>{
                if(!Directory.Exists(dir) || File.Exists(Path.Combine(dir,"done"))){box.Close();return;}
                if(File.Exists(state+".min")){File.Delete(state+".min");box.WindowState=WindowState.Minimized;}
                if(File.Exists(state+".max")){File.Delete(state+".max");box.WindowState=WindowState.Maximized;}
                File.WriteAllText(state,box.WindowState+" "+box.IsActive);
            };
            timer.Start();
            return app.Run(box);
        }
        dir=Directory.CreateTempSubdirectory("Kivo-Test-").FullName;
        Environment.SetEnvironmentVariable("KIVO_FIXTURE",dir);
        var host=new Palette(new Catalog(dir));
        app.Startup+=async (_,_)=>{
            int code=1;
            try
            {
                host.Init();
                if(args is ["--refresh"])await host.CheckRefresh();
                else await host.CheckRoutes(dir);
                code=0;
            }
            catch(Exception ex){Console.WriteLine(ex);}
            finally
            {
                File.WriteAllText(Path.Combine(dir,"done"),"");
                await Task.Delay(300);
                app.Shutdown(code);
            }
        };
        return app.Run();
    }
}
public partial class Palette
{
    internal async Task CheckRefresh()
    {
        var token="KivoTest"+Guid.NewGuid().ToString("N");
        var path=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),token+".lnk");
        var renamed=path.Replace(token,token+"New");
        async Task Expect(string title)
        {
            for(int i=0;i<150;i++)
            {
                await Task.Delay(100);
                if(!loading && Results.Items.Cast<Row>().FirstOrDefault()?.Title==title)return;
            }
            throw new Exception("Unexpected results for "+token+" expected "+title);
        }
        try
        {
            Query.Text=token;
            await Expect(null);
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic shortcut=shell.CreateShortcut(path);
            shortcut.TargetPath=Environment.ProcessPath;
            shortcut.Save();
            await Expect(token);
            File.Move(path,renamed);
            await Expect(token+"New");
            File.Delete(renamed);
            await Expect(null);
            Console.WriteLine("PASS live search on shortcut create, rename and delete");
        }
        finally {File.Delete(path);File.Delete(renamed);}
    }
    [DllImport("user32.dll")] static extern nint SendMessageW(nint h,int msg,nint w,nint l);
    void CheckTaskbar()
    {
        string id=TabletTaskbar.Read(drawer.Handle,5);
        string icon=TabletTaskbar.Read(drawer.Handle,3);
        if(id!=TabletTaskbar.Id || icon!=TabletTaskbar.IconPath+",0" || !File.Exists(TabletTaskbar.IconPath))throw new Exception("taskbar metadata "+id+" "+icon);
        foreach(int size in new[]{0,1})
        {
            var h=SendMessageW(drawer.Handle,0x7f,size,0);
            if(h==0)throw new Exception("missing icon");
            using var bmp=System.Drawing.Icon.FromHandle(h).ToBitmap();
            int w=bmp.Width;
            foreach(int x in new[]{w/3,2*w/3})foreach(int y in new[]{w/3,2*w/3})
                if(bmp.GetPixel(x,y).R<200)throw new Exception("wrong tile");
            if(bmp.GetPixel(w/2,w/2).R>170)throw new Exception("wrong center");
            Console.WriteLine($"PASS native {w}px four tiles, id={id}, icon={Path.GetFileName(icon)}");
        }
    }
    internal async Task CheckRoutes(string dir)
    {
        string link=Path.Combine(dir,"Fixture.lnk");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic shortcut=shell.CreateShortcut(link);
        shortcut.TargetPath=Environment.ProcessPath;
        shortcut.Save();
        var entry=new Entry("KivoFixtureUnique",link);
        async Task Wait(Func<bool> predicate,string label)
        {
            for(int i=0;i<100;i++)
            {
                try{if(predicate())return;}catch(IOException){}
                await Task.Delay(50);
            }
            throw new Exception(label+" "+Status.Text);
        }
        string[] Files()=>Directory.GetFiles(dir,"*.state");
        var screens=Forms.Screen.AllScreens;
        bool dual=screens.Length==2;
        var primary=Forms.Screen.PrimaryScreen;
        var other=Array.Find(screens,x=>!x.Primary);
        async Task OnScreen(string file,Forms.Screen screen)
        {
            using var p=Process.GetProcessById(int.Parse(Path.GetFileNameWithoutExtension(file)));
            await Wait(()=>{p.Refresh();return p.MainWindowHandle!=0 && Forms.Screen.FromHandle(p.MainWindowHandle).DeviceName==screen.DeviceName;},"wrong monitor "+screen.DeviceName);
            Console.WriteLine("PASS "+screen.DeviceName);
        }
        async Task Submit(bool shift,Forms.Screen screen=null)
        {
            Open();
            if(screen!=null)
            {
                var bounds=screen.WorkingArea;
                SetWindowPos(hwnd,0,bounds.Left+100,bounds.Top+100,980,760,0x14);
                await Task.Delay(150);
                if(Forms.Screen.FromHandle(hwnd).DeviceName!=screen.DeviceName)throw new Exception("launcher screen");
            }
            Query.Text=entry.Title;
            Draw();
            await Task.Delay(150);
            if(Results.SelectedItem is not Row row || row.Entry!=entry)throw new Exception("selection");
            await Run(row,shift);
        }
        await Wait(()=>!loading,"index");
        if(drawer.IsVisible || ShowInTaskbar)throw new Exception("desktop taskbar");
        if(MoveSelection(1,6,13,Key.Down)!=7 || MoveSelection(7,6,13,Key.Up)!=1 || MoveSelection(0,6,13,Key.Left)!=12)throw new Exception("grid navigation");
        if(Options.Children.Count!=2)throw new Exception("settings");
        var backup=pins;
        var sample=catalog.Grid(false).Last();
        pins=new[]{sample.Detail};
        if(MenuRows(false).recent[0].Entry!=sample || MenuRows(false).all.Any(x=>x.Entry==sample))throw new Exception("pinned ordering");
        pins=backup;
        if(Environment.GetEnvironmentVariable("KIVO_LIVE_MENU")=="1")
        {
            Open();
            PadOptions(null,null);
            if(page!=Page.PadSetup || PadMode.SelectedIndex!=0)throw new Exception("extend not ready");
            StartPad();
            try
            {
                await Wait(()=>page==Page.PadConfirm,"pad confirmation");
                if(!drawer.IsVisible || drawer.Icon==null || !drawer.ShowInTaskbar)throw new Exception("pad button");
                Save(null,null);
                await Task.Delay(500);
                if(!drawer.IsVisible || page!=Page.Search)throw new Exception("pad kept");
            }
            finally {pad?.Stop();}
            await Wait(()=>pad==null && !drawer.IsVisible,"remove pad button");
            Console.WriteLine("PASS live extended monitor and taskbar lifecycle");
            return;
        }
        drawer.SetSession(true);
        CheckTaskbar();
        drawer.SetSession(false);
        if(drawer.IsVisible)throw new Exception("drawer lifecycle");
        drawer.SetSession(true);
        CheckTaskbar();
        if(Environment.GetEnvironmentVariable("KIVO_PREVIEW") is string path)
        {
            var data=MenuRows(false);
            var rows=data.recent.Concat(data.all).Concat(MenuRows(true).all).Distinct().ToArray();
            foreach(var row in rows)_=row.Icon;
            await Task.Delay(2200);
            Console.WriteLine($"Icons loaded {rows.Count(r=>r.Icon!=null)}/{rows.Length}");
            foreach(var row in rows.Where(r=>r.Icon is not BitmapSource))Console.WriteLine("Fallback "+row.Title);
            void SaveView(string suffix)
            {
                UpdateLayout();
                var snap=new RenderTargetBitmap((int)Math.Ceiling(ActualWidth),(int)Math.Ceiling(ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
                snap.Render(this);
                var codec=new PngBitmapEncoder();
                codec.Frames.Add(BitmapFrame.Create(snap));
                using var outputFile=File.Create(path+suffix);
                codec.Save(outputFile);
            }
            Open();
            await Task.Delay(450);
            SaveView(".home.png");
            Query.Text="cindy";
            await Task.Delay(350);
            SaveView(".find.png");
            Settings(null,null);
            await Task.Delay(230);
            SaveView(".settings.png");
            Back(null,null);
            Hide();
            drawer.WindowState=WindowState.Normal;
            drawer.Activate();
            await Task.Delay(400);
            var contact=new System.Windows.Controls.Primitives.UniformGrid{Columns=8,Background=System.Windows.Media.Brushes.MidnightBlue};
            foreach(var r in rows)
            {
                var box=new System.Windows.Controls.StackPanel();
                box.Children.Add(new System.Windows.Controls.Image{Source=r.Icon,Width=42,Height=42});
                box.Children.Add(new System.Windows.Controls.TextBlock{Text=r.Title,FontSize=11,TextAlignment=TextAlignment.Center,Foreground=System.Windows.Media.Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis});
                contact.Children.Add(box);
            }
            contact.Measure(new Size(880,910));contact.Arrange(new Rect(0,0,880,910));
            var sheet=new RenderTargetBitmap(880,910,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            sheet.Render(contact);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(sheet));
            using(var stream=File.Create(path+".icons.png"))png.Save(stream);
            var view=(FrameworkElement)drawer.Content;
            var image=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(view);
            var rgba=new byte[4];
            int mid=image.PixelHeight/2;
            image.CopyPixels(new Int32Rect((int)(image.PixelWidth*22.0/876),mid,1,1),rgba,4,0);
            int shadow=rgba[3];
            image.CopyPixels(new Int32Rect(1,mid,1,1),rgba,4,0);
            if(shadow<=rgba[3] || rgba[3]>4)throw new Exception($"shadow edge {shadow}/{rgba[3]}");
            Console.WriteLine($"PASS shadow fades from {shadow} to {rgba[3]}");
            var paper=new System.Windows.Media.DrawingVisual();
            using(var g=paper.RenderOpen())
            {
                var bounds=new Rect(0,0,image.PixelWidth,image.PixelHeight);
                g.DrawRectangle(System.Windows.Media.Brushes.White,null,bounds);
                g.DrawImage(image,bounds);
            }
            image=new RenderTargetBitmap(image.PixelWidth,image.PixelHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(paper);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var output=File.Create(path);
            encoder.Save(output);
            return;
        }
        catalog.All.Add(entry);
        if(!drawer.ShowInTaskbar || drawer.WindowState!=WindowState.Minimized)throw new Exception("taskbar registration");
        drawer.WindowState=WindowState.Normal;
        drawer.Activate();
        await Task.Delay(350);
        if(dual)drawer.Position(other);
        await Task.Delay(250);
        if(dual)drawer.Position(other);
        foreach(var screen in screens)Console.WriteLine(screen.DeviceName+" area="+screen.WorkingArea+" bounds="+screen.Bounds);
        if(!drawer.IsOpen || drawer.Apps.Items.Count<30 || drawer.Recent.Items.Count!=6)throw new Exception("app grid");
        if(drawer.Apps.Items.Cast<Row>().Intersect(drawer.Recent.Items.Cast<Row>()).Any())throw new Exception("repeated tiles");
        int regular=drawer.Apps.Items.Count;
        drawer.ToolsButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if(drawer.Apps.Items.Count==0 || drawer.GroupTitle.Text!="系统工具")throw new Exception("tools folder");
        drawer.ToolsButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if(drawer.Apps.Items.Count!=regular)throw new Exception("back");
        await Task.Delay(200);
        Console.WriteLine("PASS system folder and back");
        var gesture=new DrawerGesture();
        gesture.Begin(new Point(0,300),100);
        if(gesture.Move(new Point(1,296))!=100 || !gesture.CanTap)throw new Exception("tap jitter");
        if(gesture.Move(new Point(4,210))!=190 || gesture.CanTap)throw new Exception("drag");
        gesture.Move(new Point(0,300));
        if(gesture.CanTap)throw new Exception("accidental tap after drag");
        var wheel=new DrawerWheel();
        double travel=0;
        for(int i=0;i<25;i++)travel+=wheel.Distance(-120,i*5);
        if(travel<100 || travel>230 || wheel.Distance(120,130)>=0)throw new Exception("wheel burst");
        if(drawer.ListScroll.ScrollableHeight<90)throw new Exception("no scroll area");
        for(int i=0;i<20;i++)
            drawer.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,-120)
                {RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent});
        await Task.Delay(480);
        double y=drawer.ListScroll.VerticalOffset;
        Console.WriteLine("PASS: bounded wheel burst, offset "+y+" of "+drawer.ListScroll.ScrollableHeight);
        if(y<80 || y>260)throw new Exception("scroll rate");
        if(dual && Forms.Screen.FromHandle(drawer.Handle).DeviceName!=other.DeviceName)throw new Exception("drawer location");
        drawer.ListScroll.ScrollToTop();
        await Task.Delay(120);
        Console.WriteLine("PASS taskbar, app grid and vertical gestures");
        drawer.CheckTouchTile(For(entry));
        await Wait(()=>Files().Length==1,"start");
        string first=Files()[0];
        if(dual)await OnScreen(first,other);
        bool observed=false;
        using var watcher=new WindowRouter((id,path)=>{
            if(string.Equals(path,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))observed=true;
            Console.WriteLine("observed fixture="+observed+" path resolved="+(path!=null));
            return Task.CompletedTask;
        }){Tracking=true};
        await Submit(false,primary);
        if(dual)await OnScreen(first,primary);
        await Wait(()=>File.ReadAllText(first)=="Normal True","reuse");
        await Wait(()=>observed,"foreground dwell");
        watcher.Tracking=false;
        Console.WriteLine("PASS: first launch, foreground reuse and external foreground tracking");
        File.WriteAllText(first+".min","");
        await Wait(()=>File.ReadAllText(first).StartsWith("Minimized"),"minimise");
        await Submit(false,other);
        if(dual)await OnScreen(first,other);
        await Wait(()=>File.ReadAllText(first)=="Normal True","restore");
        if(Files().Length!=1)throw new Exception("duplicate");
        Console.WriteLine("PASS: restored without duplicate");
        if(dual)
        {
            File.WriteAllText(first+".max","");
            await Wait(()=>File.ReadAllText(first).StartsWith("Maximized"),"maximize");
            await Submit(false,primary);
            await OnScreen(first,primary);
            await Wait(()=>File.ReadAllText(first)=="Maximized True","preserve maximized");
            Console.WriteLine("PASS preserved maximized");
        }
        await Submit(true,other);
        await Wait(()=>Files().Length==2,"new window");
        string second=Array.Find(Files(),x=>x!=first);
        if(dual)await OnScreen(second,other);
        await Wait(()=>File.ReadAllText(second)=="Normal True","second active");
        await Submit(false);
        await Wait(()=>File.ReadAllText(second)=="Normal True","most recent");
        if(Files().Length!=2)throw new Exception("third instance");
        Console.WriteLine("PASS: explicit new instance and last active window");
        shortcut.Arguments="--source-shortcut-location=startmenu";
        shortcut.Save();
        if((await router.FindAsync(link)).Handle==0)throw new Exception("source marker");
        shortcut.Arguments="--profile-directory=Other";
        shortcut.Save();
        if((await router.FindAsync(link)).Handle!=0)throw new Exception("profile mismatch");
        if((await router.FindAsync(@"shell:AppsFolder\KivoTest_Nonexistent!App")).Handle!=0)throw new Exception("package mismatch");
        Console.WriteLine("PASS: source marker, separate profile and packaged-app mismatch");
    }
}
public partial class TabletDrawer
{
    internal void CheckTouchTile(Row row)
    {
        Recent.ItemsSource=new[]{row};
        UpdateLayout();
        var tile=Recent.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
        var center=tile.TranslatePoint(new Point(tile.ActualWidth/2,tile.ActualHeight/2),this);
        if(Hit(center)?.DataContext!=row)throw new Exception("touch target");
        Begin(center);
        Drag(new Point(center.X,center.Y-70));
        Finish(center);
        if(!IsOpen)throw new Exception("drag launched app");
        Begin(center);
        Finish(new Point(center.X+2,center.Y+2));
        Console.WriteLine("PASS tap, cancel-on-drag");
    }
}
