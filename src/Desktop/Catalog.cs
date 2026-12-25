using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Kivo;

internal sealed class Catalog
{
    public bool KeyboardEnabled { get; set; } = true;
    public readonly Entry Keyboard = IndexTerms.Expand(new KeyboardPlugin().Entries().Single());
    public bool PadEnabled {get;set;}=true;
    public readonly Entry Pad=IndexTerms.Expand(new Entry("平板模式 · OPPO Pad Mini","虚拟屏 · 2520 × 1680","pad","oppo","平板","虚拟屏","xnp","pbms","恢复显示器"));
    public readonly Entry Settings=IndexTerms.Expand(new Entry("Kivo 设置","启用或隐藏插件","设置","插件设置","偏好设置","settings"));
    public readonly List<Entry> All = new();
    readonly Usage usage;
    public void ClearHistory()=>usage.Clear();
    Task pending=Task.CompletedTask;
    public async Task ClearHistoryAsync()
    {
        await pending;
        usage.Clear();
    }
    public async Task<int> LaunchAsync(Entry entry)
    {
        if(!All.Contains(entry) || entry==Keyboard || entry==Settings || entry==Pad) return 0;
        int pid=await Task.Run(()=>{
            using var process=Process.Start(new ProcessStartInfo(entry.Detail){UseShellExecute=true});
            return process?.Id??0;
        });
        await RecordAsync(entry);
        return pid;
    }
    public async Task RecordAsync(Entry entry)
    {
        var write=usage.Snapshot(entry.Detail,DateTimeOffset.UtcNow);
        pending=pending.ContinueWith(_=>{
            try {write();}
            catch(Exception ex) {Debug.WriteLine(ex);}
        },TaskScheduler.Default);
        await pending;
    }
    public Catalog(string directory=null)
    {
        All.Add(Keyboard); All.Add(Settings); All.Add(Pad);
        usage=new Usage(directory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Kivo"));
    }

    public static List<Entry> Discover()
    {
        var apps = new ApplicationsPlugin().Entries(includeDesktop:true).ToList();
        var titles = apps.Where(x=>!x.DesktopShortcut).Select(x=>x.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach(dynamic item in shell.NameSpace("shell:AppsFolder").Items())
            {
                string name = item.Name, id = item.Path;
                if (!string.IsNullOrEmpty(id) && id.Contains('!') && !id.Contains('"') && titles.Add(name))
                    apps.Add(new Entry(name, @"shell:AppsFolder\" + id, id.Split('_')[0]));
            }
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        return Index(apps);
    }

    static readonly HashSet<string> toolNames=new(StringComparer.OrdinalIgnoreCase)
    {
        "Administrative Tools","Windows Tools","Character Map","Computer Management","Component Services",
        "Disk Cleanup","dfrgui","Event Viewer","iSCSI Initiator","Memory Diagnostics Tool","Performance Monitor",
        "Print Management","RecoveryDrive","Registry Editor","Resource Monitor","Run","Security Configuration Management",
        "services","Steps Recorder","System Configuration","System Information","Task Scheduler",
        "Windows Defender Firewall with Advanced Security","Windows App Cert Kit","Windows Software Development Kit",
        "Get Help","Get Started","Feedback Hub","Windows Backup","WiX Home Page","系统信息","注册表编辑器","事件查看器",
        "任务计划程序","磁盘清理","计算机管理","字符映射表","系统配置","管理工具","服务","组件服务","帮助和支持"
    };
    static readonly string[] prefixes={"Application Verifier","ODBC Data Sources","Developer Command Prompt",
        "Developer PowerShell","Tools for Windows Store Apps","Tools for Desktop Apps","Samples for ",
        "Uninstall ","卸载","Windows PowerShell ISE"};
    internal static bool IsTool(string title,string link)=>
        toolNames.Contains(title) || link.Contains(@"\Administrative Tools\",StringComparison.OrdinalIgnoreCase) ||
        prefixes.Any(p=>title.StartsWith(p,StringComparison.OrdinalIgnoreCase)) ||
        new[]{" Documentation","Documentation for "," Release Notes"," Module Docs"," Manuals "," Tools Command Prompt for VS"," 帮助文档"}
            .Any(p=>title.Contains(p,StringComparison.OrdinalIgnoreCase));

    // Some shell links store a PIDL but expose no WScript TargetPath.
    static string ShellTargetIcon(string link)
    {
        object shell=null,folder=null,item=null,shortcut=null,target=null;
        try
        {
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            folder=((dynamic)shell).NameSpace(Path.GetDirectoryName(link));
            item=((dynamic)folder).ParseName(Path.GetFileName(link));
            shortcut=((dynamic)item).GetLink;
            target=((dynamic)shortcut).Target;
            string path=((dynamic)target).Path;
            return !string.IsNullOrEmpty(path) && path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?path:null;
        }
        catch(Exception ex){Debug.WriteLine(ex.Message);return null;}
        finally
        {
            foreach(var value in new[]{target,shortcut,item,folder,shell})
                if(value!=null && System.Runtime.InteropServices.Marshal.IsComObject(value))
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(value);
        }
    }

    internal static List<Entry> Index(IEnumerable<Entry> source)
    {
        var groups=new Dictionary<(string,string),List<Entry>>();
        var result=new List<Entry>();
        object shell=null;
        try {shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));}
        catch(Exception ex){Debug.WriteLine(ex.Message);}
        try
        {
            foreach(var item in source)
            {
                if(item.Title.Equals("Kivo",StringComparison.OrdinalIgnoreCase))continue;
                string target=null,args="";
                if(item.Detail.StartsWith(@"shell:AppsFolder\",StringComparison.OrdinalIgnoreCase))item.Identity=item.Detail;
                else if(shell!=null && item.Detail.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
                {
                    object shortcut=null;
                    try
                    {
                        shortcut=((dynamic)shell).CreateShortcut(item.Detail);
                        string location=((string)((dynamic)shortcut).IconLocation)??"";
                        int comma=location.LastIndexOf(',');
                        if(comma>0 && int.TryParse(location[(comma+1)..],out var iconIndex))
                        {
                            item.IconPath=Environment.ExpandEnvironmentVariables(location[..comma].Trim().Trim('"'));
                            item.IconIndex=iconIndex;
                        }
                        var path=Environment.ExpandEnvironmentVariables((string)((dynamic)shortcut).TargetPath);
                        if(!item.DesktopShortcut && string.IsNullOrWhiteSpace(path) && item.IconPath==null)
                            item.IconPath=ShellTargetIcon(item.Detail);
                        args=((string)((dynamic)shortcut).Arguments??"").Trim();
                        if(Path.IsPathFullyQualified(path) && path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                        {
                            target=Path.GetFullPath(path);
                            item.IconPath??=target;
                            if((args.Length==0 || args.StartsWith("--source-shortcut-location=",StringComparison.Ordinal))
                                && Path.GetFileName(target).ToLowerInvariant() is not ("explorer.exe" or "rundll32.exe" or "mmc.exe" or "update.exe" or "applicationframehost.exe"))
                                item.Identity=target;
                        }
                    }
                    catch(Exception ex){Debug.WriteLine(ex.Message);}
                    finally {if(shortcut!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut);}
                }
                if(item.DesktopShortcut && target==null)continue;
                var key=((target??item.Detail).ToUpperInvariant(),args);
                if(!groups.TryGetValue(key,out var list))groups[key]=list=new();
                list.Add(item);
            }
        }
        finally {if(shell!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);}
        foreach(var list in groups.Values)
        {
            var first=list[0];
            var app=IndexTerms.Expand(new Entry(first.Title,first.Detail,list.SelectMany(x=>x.Terms).Distinct().ToArray()));
            app.Identity=first.Identity;
            app.IconPath=first.IconPath;
            app.IconIndex=first.IconIndex;
            app.Tool=IsTool(first.Title,first.Detail);
            app.AlternatePaths=list.Skip(1).Select(x=>x.Detail).ToArray();
            result.Add(app);
        }
        return result;
    }

    bool App(Entry x)=>x!=Keyboard && x!=Pad && x!=Settings;
    Dictionary<string,double> Scores()
    {
        var aliases=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var x in All)foreach(var path in x.AlternatePaths)aliases[path]=x.Detail;
        return usage.Scores(DateTimeOffset.UtcNow,aliases);
    }
    public IEnumerable<Entry> Grid(bool tools)
    {
        var scores=Scores();
        return All.Where(x=>App(x) && x.Tool==tools)
            .OrderByDescending(x=>scores.GetValueOrDefault(x.Detail))
            .ThenBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase);
    }
    public Task ObserveAsync(string identity,string fallback=null)
    {
        Entry[] Lookup(string key)=>string.IsNullOrEmpty(key)?Array.Empty<Entry>():
            All.Where(a=>key.Equals(a.Identity,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        var matches=Lookup(identity);
        if(matches.Length==0)matches=Lookup(fallback);
        if(matches.Length!=1 || usage.JustRecorded(matches[0].Detail,DateTimeOffset.UtcNow))return Task.CompletedTask;
        return RecordAsync(matches[0]);
    }

    public IEnumerable<Entry> Results(string text)
    {
        var query = IndexTerms.Compact(text);
        if(query.Length==0) query=text.Trim();
        var scores=Scores();
        double Score(Entry e)=>scores.GetValueOrDefault(e.Detail);
        if (query.Length == 0)
            return All.Where(e=>App(e) && (!e.Tool || Score(e)>0)).OrderByDescending(Score).ThenBy(e=>e.Title).Take(6);
        return All.Where(e=>(KeyboardEnabled || e!=Keyboard) && (PadEnabled || e!=Pad)).Select(e=>(Item:e, Score:e.Rank(query))).Where(x=>x.Score<3)
            .OrderBy(x=>x.Score).ThenByDescending(x=>Score(x.Item)).ThenBy(x=>x.Item.Tool).ThenBy(x=>x.Item.Title)
            .Select(x=>x.Item).Take(32);
    }
    public void Launch(Entry entry)
    {
        if (!All.Contains(entry) || entry==Keyboard || entry==Settings || entry==Pad) return;
        Process.Start(new ProcessStartInfo(entry.Detail){UseShellExecute=true});
        try { usage.Record(entry.Detail,DateTimeOffset.UtcNow); }
        catch(Exception ex) { Debug.WriteLine(ex); }
    }
}
