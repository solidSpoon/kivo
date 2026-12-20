using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Kivo;

// Only track foreground changes, never window titles or typed input.
// Keep the last 64 window handles in memory so minimising a window does not
// move it to the end of the app's recency order.
internal sealed partial class WindowRouter : IDisposable
{
    internal readonly record struct Window(nint Handle,uint Pid);
    readonly List<Window> recent=new();
    readonly EventProc foreground;
    readonly nint hook;
    const string AppsFolder=@"shell:AppsFolder\";
    const uint Foreground=3;
    readonly System.Windows.Threading.DispatcherTimer dwell=new(){Interval=TimeSpan.FromMilliseconds(1500)};
    readonly Func<string,string,Task> observe;
    Window pending;
    bool tracking;
    public bool Tracking
    {
        get=>tracking;
        set {tracking=value;dwell.Stop();pending=default;if(value)Remember(GetForegroundWindow());}
    }
    public WindowRouter(Func<string,string,Task> observer=null)
    {
        observe=observer;
        dwell.Tick+=Observe;
        foreground=Changed;
        hook=SetWinEventHook(Foreground,Foreground,0,foreground,0,0,2);
        Remember(GetForegroundWindow());
    }
    async void Observe(object sender,EventArgs args)
    {
        dwell.Stop();
        try
        {
            var w=pending;
            if(!tracking || observe==null || w.Handle==0 || GetForegroundWindow()!=w.Handle || !Candidate(w.Handle))return;
            using var proc=OpenProcess(0x1000,false,w.Pid);
            if(proc.IsInvalid)return;
            var text=new StringBuilder(1024);
            int length=text.Capacity;
            string appId=GetApplicationUserModelId(proc,ref length,text)==0?AppsFolder+text:null;
            text.Clear();
            length=text.Capacity;
            string path=QueryFullProcessImageNameW(proc,0,text,ref length)?text.ToString():null;
            await observe(appId,path);
        }
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
    }
    public void Dispose(){Tracking=false;if(hook!=0) UnhookWinEvent(hook);}
    void Changed(nint h,uint ev,nint window,int obj,int child,uint thread,uint time)=>Remember(window);
    void Remember(nint window)
    {
        if(window==0) return;
        GetWindowThreadProcessId(window,out uint pid);
        if(pid==0 || pid==Environment.ProcessId) return;
        var candidate=new Window(window,pid);
        if(tracking && observe!=null)
        {
            dwell.Stop();
            pending=candidate;
            dwell.Start();
        }
        recent.Remove(candidate);
        recent.Insert(0,candidate);
        if(recent.Count>64) recent.RemoveAt(64);
    }
    internal Task<Window> FindAsync(string detail)
    {
        var order=recent.ToArray();
        return Task.Run(()=>Find(detail,order));
    }

    static string ResolveShortcut(string link)
    {
        if(!link.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase) || !File.Exists(link)) return null;
        object shell=null,shortcut=null;
        try
        {
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            shortcut=((dynamic)shell).CreateShortcut(link);
            string path=Environment.ExpandEnvironmentVariables((string)((dynamic)shortcut).TargetPath);
            string args=((string)((dynamic)shortcut).Arguments)?.Trim();
            if(!Path.IsPathFullyQualified(path) || !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
            // Distinct profiles, URLs, documents, shell hosts and command lines
            // must not be conflated with another window of the same executable.
            if(!string.IsNullOrEmpty(args) &&
               !System.Text.RegularExpressions.Regex.IsMatch(args,@"^--source-shortcut-location=\S+$")) return null;
            switch(Path.GetFileName(path).ToLowerInvariant())
            {
                case "explorer.exe": case "rundll32.exe": case "cmd.exe": case "powershell.exe":
                case "pwsh.exe": case "mmc.exe": case "wscript.exe": case "cscript.exe":
                case "applicationframehost.exe": case "update.exe": return null;
            }
            return Path.GetFullPath(path);
        }
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);return null;}
        finally
        {
            if(shortcut!=null && Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
            if(shell!=null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }
    }

    static bool Candidate(nint h)
    {
        if(!IsWindowVisible(h)) return false;
        long style=GetWindowLongPtrW(h,-20).ToInt64();
        if((style&0x08000080)!=0 || (GetWindow(h,4)!=0 && (style&0x40000)==0)) return false;
        if(DwmGetWindowAttribute(h,14,out int cloaked,sizeof(int))==0 && cloaked!=0) return false;
        return true;
    }
    static Window Find(string detail,Window[] order,HashSet<Window> eligible=null)
    {
        bool packaged=detail.StartsWith(AppsFolder,StringComparison.OrdinalIgnoreCase);
        var target=packaged?detail[AppsFolder.Length..]:ResolveShortcut(detail);
        if(string.IsNullOrEmpty(target))return default;
        var identities=new Dictionary<uint,(bool match,bool frame)>();
        (bool match,bool frame) Identify(uint pid)
        {
            if(identities.TryGetValue(pid,out var cached))return cached;
            using var proc=OpenProcess(0x1000,false,pid);
            if(proc.IsInvalid)return identities[pid]=default;
            var buf=new StringBuilder(1024);
            int len=buf.Capacity;
            if(packaged && GetApplicationUserModelId(proc,ref len,buf)==0)
                return identities[pid]=(string.Equals(target,buf.ToString(),StringComparison.OrdinalIgnoreCase),false);
            len=buf.Capacity;
            if(!QueryFullProcessImageNameW(proc,0,buf,ref len))return identities[pid]=default;
            string path=buf.ToString();
            return identities[pid]=(!packaged && path.Equals(target,StringComparison.OrdinalIgnoreCase),
                packaged && path.EndsWith(@"\ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase));
        }
        var windows=new List<Window>();
        EnumWindows((h,_)=>{
            if(!Candidate(h))return true;
            GetWindowThreadProcessId(h,out uint pid);
            if(pid!=0 && pid!=Environment.ProcessId)windows.Add(new(h,pid));
            return true;
        },0);
        // EnumWindows already supplies a sensible stacking order for windows
        // that were open before Kivo started.
        foreach(var window in order.Where(windows.Contains).Concat(windows).Distinct())
        {
            if(eligible!=null && !eligible.Contains(window)) continue;
            var identity=Identify(window.Pid);
            if(identity.match) return window;
            if(identity.frame)
            {
                bool found=false;
                EnumChildWindows(window.Handle,(child,_)=>{
                    GetWindowThreadProcessId(child,out uint pid);
                    found=pid!=window.Pid && Identify(pid).match;
                    return !found;
                },0);
                if(found)return window;
            }
        }
        return default;
    }
    internal enum Activation { Missing, Activated, Denied }
    internal static Activation Activate(Window window)
    {
        var h=window.Handle;
        if(h==0 || !Candidate(h))return Activation.Missing;
        GetWindowThreadProcessId(h,out uint pid);
        if(pid!=window.Pid)return Activation.Missing;
        if(IsHungAppWindow(h))return Activation.Denied;
        if(IsIconic(h)) ShowWindowAsync(h,9);
        var popup=GetLastActivePopup(h);
        if(popup!=0 && popup!=h && IsWindowVisible(popup) && !IsWindowEnabled(h)) h=popup;
        return GetForegroundWindow()==h || SetForegroundWindow(h)?Activation.Activated:Activation.Denied;
    }
    delegate bool EnumProc(nint window,nint arg);
    delegate void EventProc(nint hook,uint ev,nint window,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint min,uint max,nint module,EventProc callback,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback,nint arg);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint parent,EnumProc callback,nint arg);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window,out uint pid);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint window,int index);
    [DllImport("user32.dll")] static extern nint GetWindow(nint window,int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll")] static extern nint GetLastActivePopup(nint window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint window,int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint window,int attribute,out int value,int size);
    [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern bool QueryFullProcessImageNameW(SafeProcessHandle process,int flags,StringBuilder file,ref int length);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int GetApplicationUserModelId(SafeProcessHandle process,ref int length,StringBuilder id);
}
