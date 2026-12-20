using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Kivo;

internal static class Program
{
    static EventWaitHandle wake, stop;
    static RegisteredWaitHandle wakeRegistration,stopRegistration;
    static readonly object gate=new();
    public static void Log(Exception e)
    {
        try
        {
            lock(gate)
            {
                string file=Path.Combine(Path.GetTempPath(),"Kivo-stability.log");
                if(File.Exists(file)&&new FileInfo(file).Length>256000) File.Move(file,file+".old",true);
                File.AppendAllText(file,$"{DateTimeOffset.Now:O} {e}\n");
            }
        }
        catch(IOException){} catch(UnauthorizedAccessException){}
    }

    [STAThread]
    static int Main(string[] args)
    {
        if(args is ["--restore"] or ["--apply"]) return Layout.Save(args[0]=="--restore");
        if(args is ["--quit"])
        {
            if(EventWaitHandle.TryOpenExisting(@"Local\Kivo.Quit.v2",out var h)) h.Set();
            return 0;
        }
        AppDomain.CurrentDomain.UnhandledException+=(_,e)=>Log((Exception)e.ExceptionObject);
        var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
        bool silent=args is ["--background"];
        wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Kivo.Show.v1",out bool first);
        if(!first){ if(!silent) wake.Set();return 0; }
        stop=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Kivo.Quit.v2");
        var window=new Palette();
        app.MainWindow=window;
        wakeRegistration=ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>app.Dispatcher.InvokeAsync(window.Open),null,-1,false);
        stopRegistration=ThreadPool.RegisterWaitForSingleObject(stop,(_,_)=>app.Dispatcher.InvokeAsync(window.Close),null,-1,true);
        app.Startup+=(_,_)=>{
            window.Init();
            if(args is ["--stress"]) window.Stress();
            else if(!silent) window.Open();
        };
        app.Exit+=(_,_)=>{wakeRegistration.Unregister(null);stopRegistration.Unregister(null);};
        return app.Run();
    }
}
