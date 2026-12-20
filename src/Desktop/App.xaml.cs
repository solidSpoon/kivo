using Microsoft.UI.Xaml;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Kivo;
public partial class App : Application
{
    Palette window;
    EventWaitHandle wake, stop;

    public App()
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Length==2 && (args[1]=="--restore" || args[1]=="--apply"))
            Environment.Exit(Layout.Save(args[1]=="--restore"));
        if(args.Length==2 && args[1]=="--quit")
        {
            if(EventWaitHandle.TryOpenExisting(@"Local\Kivo.Quit.v2",out var handle)) handle.Set();
            Environment.Exit(0);
        }
        InitializeComponent();
        UnhandledException += (_,e) => Log(new Exception(e.Message,e.Exception));
    }
    public static void Log(Exception ex)
    {
        try { File.WriteAllText(Path.Combine(Path.GetTempPath(),"Kivo-error.txt"),ex.ToString()); } catch {}
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Kivo.Show.v1",out bool first);
        bool silent=Array.Exists(Environment.GetCommandLineArgs(),a=>a=="--background");
        if (!first) { if(!silent) wake.Set(); Exit(); return; }
        window = new Palette();
        if (!silent) window.Open();
        var queue = window.DispatcherQueue;
        stop=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Kivo.Quit.v2");
        ThreadPool.RegisterWaitForSingleObject(stop,(_,_)=>queue.TryEnqueue(()=>window.Close()),null,-1,true);
        ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>queue.TryEnqueue(window.Open),null,-1,false);
    }
}
