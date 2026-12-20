using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Kivo;

// Give Explorer the drawer's own group identity before the minimized window is shown.
internal static class TabletTaskbar
{
    internal const string Id="Kivo.Desktop.TabletMenu";
    internal static readonly string IconPath=Path.Combine(AppContext.BaseDirectory,"KivoPad.ico");

    [StructLayout(LayoutKind.Sequential,Pack=4)]
    struct PropertyKey
    {
        public Guid Format;
        public uint Index;
        public PropertyKey(uint index)
        {
            Format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
            Index=index;
        }
    }
    [StructLayout(LayoutKind.Explicit,Size=24)]
    struct Value
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Data;
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index,out PropertyKey key);
        void GetValue(ref PropertyKey key,out Value value);
        void SetValue(ref PropertyKey key,ref Value value);
        void Commit();
    }
    [DllImport("shell32.dll",PreserveSig=false)]
    static extern void SHGetPropertyStoreForWindow(nint hwnd,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IPropertyStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value value);

    static IPropertyStore Open(nint hwnd)
    {
        Guid guid=typeof(IPropertyStore).GUID;
        SHGetPropertyStoreForWindow(hwnd,ref guid,out var store);
        return store;
    }
    internal static void Configure(nint hwnd,bool clear=false)
    {
        var store=Open(hwnd);
        try
        {
            void Put(uint index,string text)
            {
                var key=new PropertyKey(index);
                var v=clear?default:new Value{Type=31,Data=Marshal.StringToCoTaskMemUni(text)};
                try{store.SetValue(ref key,ref v);}
                finally{PropVariantClear(ref v);}
            }
            Put(2,"\""+Environment.ProcessPath+"\"");
            Put(3,IconPath+",0");
            Put(4,"Kivo 平板菜单");
            Put(5,Id);
        }
        finally { Marshal.ReleaseComObject(store); }
    }
    internal static string Read(nint hwnd,uint index)
    {
        var store=Open(hwnd);
        try
        {
            var key=new PropertyKey(index);
            store.GetValue(ref key,out var v);
            try{return v.Type==31?Marshal.PtrToStringUni(v.Data):null;}
            finally{PropVariantClear(ref v);}
        }
        finally{Marshal.ReleaseComObject(store);}
    }
}
