using System;
using Microsoft.Win32;

namespace Kivo;
internal static class Preferences
{
    const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Settings=@"Software\Kivo";
    static string Command => "\""+Environment.ProcessPath+"\" --background";
    public static bool Startup
    {
        get => string.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+Run,"Kivo",null) as string,Command,StringComparison.OrdinalIgnoreCase);
        set
        {
            using var k=Registry.CurrentUser.CreateSubKey(Run);
            if(value) k.SetValue("Kivo",Command);
            else if(Startup) k.DeleteValue("Kivo",false);
        }
    }
    public static string[] Pins
    {
        get=>Registry.GetValue(@"HKEY_CURRENT_USER\"+Settings,"Pins",null) as string[]??Array.Empty<string>();
        set=>Registry.SetValue(@"HKEY_CURRENT_USER\"+Settings,"Pins",value,RegistryValueKind.MultiString);
    }
    public static bool ObserveApps
    {
        get => !Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+Settings,"ObserveApps",1),0);
        set => Registry.SetValue(@"HKEY_CURRENT_USER\"+Settings,"ObserveApps",value?1:0);
    }
    public static bool KeyboardEnabled
    {
        get => !Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+Settings,"KeyboardEnabled",1),0);
        set => Registry.SetValue(@"HKEY_CURRENT_USER\"+Settings,"KeyboardEnabled",value?1:0);
    }
    public static bool PadEnabled
    {
        get
        {
            if(Registry.GetValue(@"HKEY_CURRENT_USER\"+Settings,"PadEnabled",null) is int value) return value!=0;
            try
            {
                using var driver=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Parsec\vdd");
                return driver!=null;
            }
            catch(UnauthorizedAccessException){return false;}
        }
        set => Registry.SetValue(@"HKEY_CURRENT_USER\"+Settings,"PadEnabled",value?1:0);
    }
    public static int TabletScale
    {
        get => Registry.GetValue(@"HKEY_CURRENT_USER\"+Settings,"TabletScale",200) is int n && n is 150 or 175 or 200 or 225?n:200;
        set => Registry.SetValue(@"HKEY_CURRENT_USER\"+Settings,"TabletScale",value);
    }
    public static int Shortcut
    {
        get => Registry.GetValue(@"HKEY_CURRENT_USER\"+Settings,"Shortcut",0) is int n && n>=0 && n<3 ? n : 0;
        set => Registry.SetValue(@"HKEY_CURRENT_USER\"+Settings,"Shortcut",value);
    }
    public static bool Pending
    {
        get
        {
            var stamp=Registry.GetValue(@"HKEY_CURRENT_USER\"+Settings,"LayoutChanged",null);
            return stamp is long t && t>DateTime.UtcNow.Ticks-TimeSpan.FromMilliseconds(Environment.TickCount64).Ticks;
        }
        set
        {
            using var k=Registry.CurrentUser.CreateSubKey(Settings);
            if(value) k.SetValue("LayoutChanged",DateTime.UtcNow.Ticks,RegistryValueKind.QWord);
            else k.DeleteValue("LayoutChanged",false);
        }
    }
}
