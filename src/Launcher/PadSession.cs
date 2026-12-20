using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Kivo;

internal sealed class PadSession
{
    readonly int scale;
    public bool Extended {get;}
    public string ScreenName {get;private set;}
    public PadSession(int scale,bool extended)
    {
        this.scale=scale;
        Extended=extended;
    }
    public string ScaleStatus {get;private set;}
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo([In]byte[] info);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_List_SizeW(out uint size,ref Guid type,string device,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_ListW(ref Guid type,string device,[Out] char[] list,uint size,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,int share,nint security,int open,int flags,nint template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle h,int code,byte[] data,int len,[Out] byte[] result,int size,out int bytes,nint ov);
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(int f,out int paths,out int modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(int f,ref int paths,[Out]byte[] p,ref int modes,[Out]byte[] m,nint n);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(int paths,byte[] p,int modes,byte[] m,int flags);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In,Out]byte[] info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplaySettings(string device,int i,[In,Out]byte[] mode);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device,byte[] mode,nint h,int flags,nint l);

    static int Read(byte[] data,int offset)=>BitConverter.ToInt32(data,offset);
    static void Write(byte[] data,int offset,int value)=>BitConverter.TryWriteBytes(data.AsSpan(offset),value);
    static void Check(int error){if(error!=0) throw new Win32Exception(error);}

    // Win32 DISPLAYCONFIG_PATH_INFO and DISPLAYCONFIG_MODE_INFO without virtual mode awareness.
    const int PathSize=72, ModeSize=64, Apply=0x4a0, Validate=0x460;
    sealed class Layout
    {
        readonly byte[] paths,modes;
        readonly int modeCount;
        public readonly int Count;
        public Layout()
        {
            Check(GetDisplayConfigBufferSizes(2,out Count,out modeCount));
            paths=new byte[PathSize*Count];
            modes=new byte[ModeSize*modeCount];
            Check(QueryDisplayConfig(2,ref Count,paths,ref modeCount,modes,0));
        }
        string Device(int index,bool target)
        {
            var info=new byte[target?420:84];
            Write(info,0,target?2:1);
            Write(info,4,info.Length);
            Buffer.BlockCopy(paths,index*PathSize+(target?20:0),info,8,12);
            Check(DisplayConfigGetDeviceInfo(info));
            return Encoding.Unicode.GetString(info,20,info.Length-20).TrimEnd('\0');
        }
        public string Name(int i)=>Device(i,false);
        public bool IsPad(int i)
        {
            var id=Device(i,true);
            return id.Contains("PSCCDD",StringComparison.OrdinalIgnoreCase)||id.Contains("Parsec",StringComparison.OrdinalIgnoreCase);
        }
        int Source(int i)=>Read(paths,i*PathSize+12)*ModeSize;
        public bool CorrectSize(int i)=>Read(modes,Source(i)+16)==2520 && Read(modes,Source(i)+20)==1680;
        public void Restore()=>Check(SetDisplayConfig(Count,paths,modeCount,modes,Apply));
        // Per-source DPI packets are undocumented. Refuse unknown ranges or custom scaling.
        public bool SetScale(int percent,int index)
        {
            if(index<0 || index>=Count || !IsPad(index) || !CorrectSize(index)) return false;
            var query=new byte[32];
            Write(query,0,-3);
            Write(query,4,query.Length);
            Buffer.BlockCopy(paths,index*PathSize,query,8,12);
            if(DisplayConfigGetDeviceInfo(query)!=0) return false;
            int min=Read(query,20), current=Read(query,24), max=Read(query,28);
            if(min is < -11 or > 0 || max is < 0 or > 11 || current<min || current>max) return false;
            if(percent is not (150 or 175 or 200 or 225)) return false;
            int desired=min+(percent-100)/25;
            if(desired>max) return false;
            if(current==desired) return true;
            var request=query.AsSpan(0,24).ToArray();
            Write(request,0,-4);
            Write(request,4,request.Length);
            Write(request,20,desired);
            if(DisplayConfigSetDeviceInfo(request)!=0) return false;
            Thread.Sleep(600);
            return DisplayConfigGetDeviceInfo(query)==0 && Read(query,24)==desired;
        }
        public void Only(int i)
        {
            var path=paths.AsSpan(i*PathSize,PathSize).ToArray();
            var pair=new byte[ModeSize*2];
            Buffer.BlockCopy(modes,Source(i),pair,0,ModeSize);
            Buffer.BlockCopy(modes,Read(path,32)*ModeSize,pair,ModeSize,ModeSize);
            Write(pair,28,0); Write(pair,32,0); // primary at (0,0)
            Write(path,12,0); Write(path,32,1); // reindex source and target
            Check(SetDisplayConfig(1,path,2,pair,Validate));
            Check(SetDisplayConfig(1,path,2,pair,Apply));
        }
    }

    static void SetResolution(string name)
    {
        for(int i=0;i<2000;i++)
        {
            var mode=new byte[220]; // DEVMODEW
            Write(mode,68,mode.Length);
            if(!EnumDisplaySettings(name,i,mode)) break;
            if(Read(mode,172)!=2520 || Read(mode,176)!=1680 || Read(mode,184)!=60) continue;
            Write(mode,72,0x580000);
            Check(ChangeDisplaySettingsEx(name,mode,0,2,0));
            Check(ChangeDisplaySettingsEx(name,mode,0,0,0));
            return;
        }
        throw new InvalidOperationException("Parsec VDD 缺少 2520 × 1680、60 Hz 模式。");
    }

    static SafeFileHandle OpenDriver()
    {
        Guid type=new("00b41627-04c4-429e-a26e-0265cf50c8fa");
        Check(CM_Get_Device_Interface_List_SizeW(out var size,ref type,null,0));
        var buffer=new char[size];
        Check(CM_Get_Device_Interface_ListW(ref type,null,buffer,size,0));
        var devices=new string(buffer).Split('\0',StringSplitOptions.RemoveEmptyEntries);
        if(devices.Length!=1 || !devices[0].StartsWith(@"\\?\ROOT#DISPLAY#",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("未找到唯一可用的 Parsec 虚拟显示驱动。");
        var handle=CreateFile(devices[0],0xc0000000,3,0,3,0,0);
        if(handle.IsInvalid) throw new Win32Exception();
        return handle;
    }

    readonly CancellationTokenSource stop=new();
    long deadline=Environment.TickCount64+30000;
    public void Stop()=>stop.Cancel();
    public void Keep()=>Interlocked.Exchange(ref deadline,long.MaxValue);
    public int Seconds=>(int)Math.Max(0,(Interlocked.Read(ref deadline)-Environment.TickCount64+999)/1000);
    volatile bool done;
    Exception failure;
    void Pulse(SafeFileHandle driver)
    {
        try
        {
            var data=new byte[32];
            while(!done)
            {
                if(!DeviceIoControl(driver,0x22a00c,data,32,null,0,out _,0)) throw new Win32Exception();
                if(Environment.TickCount64>=Interlocked.Read(ref deadline)) Stop();
                Thread.Sleep(70);
            }
        }
        catch(Exception ex){failure=ex;Stop();}
    }
    (Layout layout,int index) WaitForScreen(string original,bool resized)
    {
        for(int retry=0;retry<40;retry++)
        {
            if(stop.Token.WaitHandle.WaitOne(200)) stop.Token.ThrowIfCancellationRequested();
            try
            {
                var current=new Layout();
                if(current.Count!=2) continue;
                int i=current.Name(0)==original?1:0;
                if(current.Name(1-i)==original && current.Name(i)!=original && current.IsPad(i)
                    && (!resized || current.CorrectSize(i))) return (current,i);
            }
            catch(Win32Exception) when(retry<39){}
        }
        throw new InvalidOperationException("虚拟屏未就绪，请检查显示器连接和驱动配置。");
    }
    public void Run(Action ready)
    {
        using var driver=OpenDriver();
        var original=new Layout();
        if(original.Count!=1 || original.IsPad(0))
            throw new InvalidOperationException("请先只保留一台活动的实体显示器。");
        string name=original.Name(0);
        var data=new byte[32];
        var result=new byte[4];
        var pulse=new Thread(()=>Pulse(driver)){IsBackground=true};
        if(!DeviceIoControl(driver,0x22e004,data,32,result,4,out _,0)) throw new Win32Exception();
        try
        {
            pulse.Start();
            var first=WaitForScreen(name,false);
            SetResolution(first.layout.Name(first.index));
            var next=WaitForScreen(name,true);
            stop.Token.ThrowIfCancellationRequested();
            if(!Extended) next.layout.Only(next.index);
            Thread.Sleep(800);
            var active=new Layout();
            int index=Extended && active.Count==2 && active.Name(0)==name?1:0;
            if(active.Count!=(Extended?2:1) || !active.IsPad(index) || !active.CorrectSize(index)
                || (Extended && (active.Name(1-index)!=name || active.Name(index)==name)))
                throw new InvalidOperationException("未能切换到平板分辨率。");
            stop.Token.ThrowIfCancellationRequested();
            ScreenName=active.Name(index);
            ScaleStatus=active.SetScale(scale,index)?$"平板缩放 {scale}%":"无法应用所选比例，使用 Windows 当前缩放。";
            stop.Token.ThrowIfCancellationRequested();
            Interlocked.Exchange(ref deadline,Environment.TickCount64+30000);
            ready();
            stop.Token.WaitHandle.WaitOne();
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        finally
        {
            try {original.Restore();}
            finally
            {
                done=true;
                if(pulse.IsAlive) pulse.Join(1000);
                data[1]=result[0];
                if(!DeviceIoControl(driver,0x22a008,data,32,null,0,out _,0)) throw new Win32Exception();
            }
        }
        if(failure!=null) throw failure;
    }
}
