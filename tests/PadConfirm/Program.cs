using System;
using System.Reflection;
using System.Threading;
using System.Windows;
using Kivo;

class Test
{
    [STAThread]
    static void Main(string[] args)
    {
        var app=new Application();
        var window=new Palette();
        var type=typeof(Palette);
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var field=type.GetField("pad",flags);
        var page=type.GetField("page",flags);
        var sessionType=field.FieldType;
        object Session()=>Activator.CreateInstance(sessionType,200,true);
        void Click(object session,string handler)
        {
            field.SetValue(window,session);
            page.SetValue(window,Enum.Parse(page.FieldType,"PadConfirm"));
            type.GetMethod(handler,flags).Invoke(window,new object[]{null,null});
            var stop=(CancellationTokenSource)sessionType.GetField("stop",flags).GetValue(session);
            if(stop.IsCancellationRequested!=(handler=="Back") || page.GetValue(window).ToString()!="Search")
                throw new Exception(handler+" changed session incorrectly");
            Console.WriteLine("PASS "+handler);
        }
        Click(Session(),"Back");
        Click(Session(),"Save");
        if(args is not ["--live-extend"]) return;
        var live=Session();
        sessionType.GetMethod("Run").Invoke(live,new object[]{(Action)(()=>{
            Click(live,"Save");
            Thread.Sleep(33000);
            try
            {
                var layout=sessionType.GetNestedType("Layout",BindingFlags.NonPublic);
                var current=Activator.CreateInstance(layout);
                if((int)layout.GetField("Count").GetValue(current)!=2) throw new Exception("Display lost");
                Console.WriteLine("PASS two displays after 33 seconds");
            }
            finally {sessionType.GetMethod("Stop").Invoke(live,null);}
        })});
    }
}
