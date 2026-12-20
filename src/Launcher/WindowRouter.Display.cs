using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Kivo;

internal sealed partial class WindowRouter
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Rect Bounds,Work; public uint Flags; }
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint window,uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h,out Rect rect);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor,int type,out uint x,out uint y);

    internal static nint Destination(nint palette)=>Screen.AllScreens.Length>1?MonitorFromWindow(palette,0):0;
    internal static HashSet<Window> VisibleWindows()
    {
        var result=new HashSet<Window>();
        EnumWindows((h,_)=>{
            if(Candidate(h))
            {
                GetWindowThreadProcessId(h,out var pid);
                result.Add(new(h,pid));
            }
            return true;
        },0);
        return result;
    }

    internal static async Task PlaceNewAsync(string detail,int pid,HashSet<Window> before,nint destination,Func<bool> current)
    {
        try
        {
            // A browser may launch a second window inside an existing process.
            // Only consider newly visible windows from the launched process or a verified app identity.
            var previous=new HashSet<Window>();
            for(int i=0;i<60 && current();i++)
            {
                await Task.Delay(120);
                var h=GetForegroundWindow();
                GetWindowThreadProcessId(h,out uint owner);
                var candidate=new Window(h,owner);
                var fresh=await Task.Run(VisibleWindows);
                fresh.ExceptWith(before);
                if(fresh.Count==0 || (fresh.SetEquals(previous) && i%8!=0))continue;
                previous=fresh;
                Window match=default;
                if(pid!=0)foreach(var w in fresh)
                    if(w.Pid==pid && (w==candidate || match==default)) match=w;
                if(match==default)
                    match=await Task.Run(()=>Find(detail,new[]{candidate},fresh)).WaitAsync(TimeSpan.FromSeconds(2));
                if(match==default)continue;
                await Task.Delay(200);
                if(!Candidate(match.Handle)) continue;
                await PlaceAsync(match,destination,current);
                return;
            }
        }
        catch(Exception ex){Program.Log(ex);}
    }

    internal static async Task PlaceAsync(Window window,nint destination,Func<bool> current)
    {
        if(destination==0) return;
        var h=window.Handle;
        bool Valid()
        {
            GetWindowThreadProcessId(h,out var pid);
            return pid==window.Pid && Candidate(h) && !IsHungAppWindow(h);
        }
        bool maximize=false;
        try
        {
            for(int i=0;i<20 && IsIconic(h);i++) await Task.Delay(40);
            if(!current() || !Valid() || IsIconic(h) || !IsWindowEnabled(h)) return;
            var source=MonitorFromWindow(h,2);
            if(source==destination || source==0) return;
            var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
            if(!GetMonitorInfoW(destination,ref info)) return;
            if(IsZoomed(h))
            {
                maximize=true;
                ShowWindowAsync(h,9);
                for(int i=0;i<20 && IsZoomed(h);i++) await Task.Delay(40);
                if(IsZoomed(h))return;
            }
            if(!current() || !Valid() || !GetWindowRect(h,out var r) || !GetMonitorInfoW(destination,ref info))return;
            var area=info.Work;
            int width=area.Right-area.Left,height=area.Bottom-area.Top;
            if(width<=0 || height<=0 || r.Right<=r.Left || r.Bottom<=r.Top)return;
            double scale=1;
            if(GetDpiForMonitor(source,0,out uint from,out _)==0 && from>0 &&
               GetDpiForMonitor(destination,0,out uint to,out _)==0 && to>0) scale=(double)to/from;
            int w=Math.Clamp((int)Math.Round((r.Right-r.Left)*scale),1,width);
            int size=Math.Clamp((int)Math.Round((r.Bottom-r.Top)*scale),1,height);
            // Async position, no activation or Z-order change.
            if(!SetWindowPos(h,0,area.Left+(width-w)/2,area.Top+(height-size)/2,w,size,0x4014)) return;
            for(int i=0;i<20 && MonitorFromWindow(h,2)!=destination;i++) await Task.Delay(40);
        }
        catch(Exception ex){Program.Log(ex);}
        finally
        {
            if(maximize && Valid() && !IsIconic(h)) ShowWindowAsync(h,3);
        }
    }
}
