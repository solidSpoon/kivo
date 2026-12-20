using System;
using System.Linq;
using Microsoft.Win32;
using Kivo;
class LayoutTest
{
    static void Main()
    {
        string tmp = @"Software\KivoTest-" + Guid.NewGuid().ToString("N");
        var expected="00-00-00-00-00-00-00-00-05-00-00-00-38-00-5B-E0-5B-E0-38-00-38-E0-5C-E0-1D-E0-38-E0-00-00-00-00";
        if(BitConverter.ToString(Layout.Preset())!=expected) throw new Exception("map");
        using(var k=Registry.CurrentUser.CreateSubKey(tmp))
        {
            Layout.Change(k,false);
            if(BitConverter.ToString((byte[])k.GetValue("Scancode Map"))!=expected) throw new Exception("write");
            Layout.Change(k,true);
            if(k.ValueCount!=0) throw new Exception("restore");
            k.SetValue("Scancode Map",new byte[]{1,2});
            foreach(bool restore in new[]{false,true})
            {
                try { Layout.Change(k,restore); throw new Exception("conflict"); }
                catch(InvalidOperationException){}
            }
            if(!((byte[])k.GetValue("Scancode Map")).SequenceEqual(new byte[]{1,2}))throw new Exception("changed");
        }
        Registry.CurrentUser.DeleteSubKey(tmp);
        Console.WriteLine("PASS: preset, apply, restore, conflict. System state: "+Layout.Read());
    }
}
