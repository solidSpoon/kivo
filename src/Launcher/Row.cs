using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kivo;

public sealed class Row : INotifyPropertyChanged
{
    static readonly SemaphoreSlim slots=new(3);
    public event PropertyChangedEventHandler PropertyChanged;
    public Entry Entry {get;}
    public string Title=>Entry.Title;
    public Visibility PinMark {get;set;}=Visibility.Collapsed;
    public string Kind {get;}
    public string Symbol=>icon!=null?"":Kind=="平板"?"\uE70A":Kind=="插件"?"\uE765":Kind=="设置"?"\uE713":"\uECAA";
    public string Initial=>icon==null && Title.Length>0?System.Globalization.StringInfo.GetNextTextElement(Title).ToUpperInvariant():"";
    ImageSource icon;
    bool requested;
    public ImageSource Icon
    {
        get
        {
            if(!requested && Kind==""){requested=true; _=Load();}
            return icon;
        }
    }
    public Row(Entry entry,string kind){Entry=entry;Kind=kind;}

    async Task Load()
    {
        try
        {
            icon=await Task.Run(async ()=>{
                await slots.WaitAsync();
                try
                {
                    BitmapSource source=null;
                    const string prefix=@"shell:AppsFolder\";
                    if(Entry.Detail.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                    {
                        var app=Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(Entry.Detail[prefix.Length..]);
                        using var stream=await app.DisplayInfo.GetLogo(new Windows.Foundation.Size(160,160)).OpenReadAsync();
                        using var input=stream.AsStreamForRead();
                        using var data=new MemoryStream();
                        await input.CopyToAsync(data);
                        data.Position=0;
                        source=BitmapFrame.Create(data,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                    }
                    else
                    {
                        if(!string.IsNullOrEmpty(Entry.IconPath) && Path.IsPathFullyQualified(Entry.IconPath))
                        {
                            try
                            {
                                using var native=System.Drawing.Icon.ExtractIcon(Entry.IconPath,Entry.IconIndex,128);
                                if(native!=null)source=Imaging.CreateBitmapSourceFromHIcon(native.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                            }
                            catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
                        }
                        if(source==null && Entry.Identity!=null && Path.IsPathFullyQualified(Entry.Identity))
                            source=ShellIcon(Entry.Identity);
                        source??=ShellIcon(Entry.Detail);
                        if(source==null && !Entry.Tool)
                        {
                            using var original=System.Drawing.Icon.ExtractAssociatedIcon(Entry.Detail);
                            if(original!=null)source=Imaging.CreateBitmapSourceFromHIcon(original.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                        }
                    }
                    return (ImageSource)Normalize(source)??ResourceIcon();
                }
                finally {slots.Release();}
            });
            PropertyChanged?.Invoke(this,new(nameof(Icon)));
            PropertyChanged?.Invoke(this,new(nameof(Symbol)));
            PropertyChanged?.Invoke(this,new(nameof(Initial)));
        }
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
    }

    ImageSource ResourceIcon()
    {
        if(!Entry.Tool)return null;
        var (color,mark)=Title.Split(' ')[0] switch
        {
            "Documentation"=>("#417CE6","M11,11 H20 L24,14 L28,11 H37 V36 H28 L24,39 L20,36 H11 Z M24,14 V38"),
            "Samples"=>("#7651D0","M18,15 L9,24 L18,33 M30,15 L39,24 L30,33 M27,10 L21,38"),
            "Tools"=>("#138477","M10,12 H38 V36 H10 Z M10,20 H38 M20,20 V36"),
            _=>("#386370","M11,14 L21,24 L11,34 M24,34 H37")
        };
        var drawing=new DrawingGroup();
        using(var ctx=drawing.Open())
        {
            ctx.DrawRoundedRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)),null,new Rect(0,0,48,48),11,11);
            var pen=new Pen(Brushes.White,3){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            ctx.DrawGeometry(null,pen,Geometry.Parse(mark));
        }
        var image=new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfoIcon
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string TypeName;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern nint SHGetFileInfoW(string path,uint attributes,out FileInfoIcon info,int size,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint h);
    [DllImport("comctl32.dll")] static extern nint ImageList_GetIcon(nint images,int index,uint flags);
    static BitmapSource ShellIcon(string path)
    {
        // Read the base image from the system list, without the .lnk overlay.
        var list=SHGetFileInfoW(path,0,out var info,Marshal.SizeOf<FileInfoIcon>(),0x4000);
        if(list==0 || info.Index==0)return null;
        var handle=ImageList_GetIcon(list,info.Index,1);
        if(handle==0)return null;
        try{return Imaging.CreateBitmapSourceFromHIcon(handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());}
        finally{DestroyIcon(handle);}
    }

    // Fit the visible artwork instead of scaling the transparent margins in package logos.
    internal static BitmapSource Normalize(BitmapSource source)
    {
        if(source==null)return null;
        int w=source.PixelWidth,h=source.PixelHeight;
        if(w<1 || h<1 || w>2048 || h>2048)return null;
        var rgba=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
        byte[] pixels=new byte[w*h*4];
        rgba.CopyPixels(pixels,w*4,0);
        int left=w,top=h,right=-1,bottom=-1,visible=0,white=0;
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int p=(y*w+x)*4;
            if(pixels[p+3]<30)continue;
            visible++;
            if(Math.Min(pixels[p],Math.Min(pixels[p+1],pixels[p+2]))>=pixels[p+3]*.92)white++;
            left=Math.Min(left,x);right=Math.Max(right,x);
            top=Math.Min(top,y);bottom=Math.Max(bottom,y);
        }
        if(right<=left || bottom<=top)return null;
        var result=new CroppedBitmap(rgba,new Int32Rect(left,top,right-left+1,bottom-top+1));
        result.Freeze();
        if(white>visible*.97)
        {
            var visual=new DrawingVisual();
            using(var ctx=visual.RenderOpen())
            {
                ctx.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(33,36,45)),null,new Rect(0,0,128,128),29,29);
                double factor=102d/Math.Max(result.PixelWidth,result.PixelHeight);
                double dw=result.PixelWidth*factor,dh=result.PixelHeight*factor;
                ctx.DrawImage(result,new Rect((128-dw)/2,(128-dh)/2,dw,dh));
            }
            var plate=new RenderTargetBitmap(128,128,96,96,PixelFormats.Pbgra32);
            plate.Render(visual);
            plate.Freeze();
            return plate;
        }
        return result;
    }
}
