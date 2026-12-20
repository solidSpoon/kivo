using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Kivo;

public partial class Palette
{
    PadSession pad;
    void PadState(bool enabled)
    {
        catalog.PadEnabled=enabled;
        PadAccess.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
    }
    void PadOptions(object sender,RoutedEventArgs e)
    {
        if(!catalog.PadEnabled || busy) return;
        PadScale.ItemsSource=new[]{"150%","175%","200%","225%"};
        PadScale.SelectedIndex=(Preferences.TabletScale-150)/25;
        PadMode.IsEnabled=PadScale.IsEnabled=true;
        if(pad!=null)
            Panel(Page.PadRunning,pad.Extended?"扩展屏已开启":"仅平板模式已开启",pad.Extended?"关闭扩展屏":"恢复显示器","OPPO Pad Mini    ·    2520 × 1680    ·    60 Hz\n\n请在断开互联前恢复显示器。也可按 Ctrl + Alt + F10。");
        else
        {
            PadMode.SelectedIndex=0;
            Panel(Page.PadSetup,"OPPO Pad Mini","开启扩展屏");
            UpdateMode();
        }
    }
    void PadModeChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(page==Page.PadSetup && !busy) UpdateMode();
    }
    void UpdateMode()
    {
        bool extend=PadMode.SelectedIndex==0;
        Confirm.Content=extend?"开启扩展屏":"切换到平板";
        Info.Text="2520 × 1680    ·    60 Hz\n"+
            (extend?"电脑继续显示原桌面。请在 OPPO 互联选择第二块屏幕，再在平板上确认。":"电脑显示器会暂时黑屏。请先连接 OPPO 互联，再在平板上确认。")+
            "\n30 秒未确认将自动恢复。按 Ctrl + Alt + F10 退出。";
    }

    void StartPad()
    {
        int scale=150+25*PadScale.SelectedIndex;
        Preferences.TabletScale=scale;
        if(pad!=null || !RegisterHotKey(hwnd,2,0x4003,0x79))
        {
            Info.Text="恢复快捷键 Ctrl + Alt + F10 暂不可用，未切换显示器。";
            return;
        }
        PadMode.IsEnabled=PadScale.IsEnabled=false;
        var session=pad=new PadSession(scale,PadMode.SelectedIndex==0);
        busy=true;
        Confirm.IsEnabled=false;
        Info.Text="正在准备虚拟屏，按 Esc 可以取消。";
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
        void Countdown()=>Info.Text=$"{session.ScaleStatus}\n确认平板画面完整后，点击「保留画面」。\n{session.Seconds} 秒后自动恢复电脑显示器。\n\n随时按 Ctrl + Alt + F10 恢复显示器。";
        timer.Tick+=(_,_)=>{if(page==Page.PadConfirm) Countdown(); else timer.Stop();};
        void Ready()
        {
            if(closing || pad!=session) return;
            busy=false;
            drawer?.SetSession(true);
            Panel(Page.PadConfirm,session.Extended?"扩展屏画面正常吗？":"平板画面正常吗？","保留画面");
            Countdown();
            timer.Start();
            Open();
            Confirm.Focus();
        }
        void End(Exception error)
        {
            timer.Stop();
            pad=null;
            if(closing) return;
            drawer?.SetSession(false);
            UnregisterHotKey(hwnd,2);
            if(page is Page.PadSetup or Page.PadConfirm or Page.PadRunning)
            {
                busy=false;
                Back(null,null);
                Hide();
            }
            if(error!=null && page==Page.Search)
            {
                Panel(Page.PadError,"平板模式已停止","知道了",error is InvalidOperationException?error.Message:"显示切换未完成，请检查驱动或显示设置。\n"+error.Message);
                Open();
            }
        }
        // Keep the worker alive on normal app shutdown until the original layout is restored.
        new Thread(()=>{
            Exception error=null;
            try {session.Run(()=>Dispatcher.InvokeAsync(Ready));}
            catch(Exception ex){Program.Log(ex);error=ex;}
            if(!Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(()=>End(error));
        }){Name="Kivo Pad"}.Start();
    }
}
