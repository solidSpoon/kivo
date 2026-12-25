using Kivo;
using System;
using System.Linq;
var tmp=System.IO.Directory.CreateTempSubdirectory("KivoRank").FullName;
var c=new Catalog(tmp);
foreach(string title in new[]{"Calculator","微信","网易云音乐","重庆银行","AI 录音笔","Visual Studio Code"})
    c.All.Add(IndexTerms.Expand(new Entry(title,title)));
foreach(var (input,want) in new[]{("jsq","Calculator"),("ji suan qi","Calculator"),("计算器","Calculator"),
    ("weiXin","微信"),("wx","微信"),("wyyyY","网易云音乐"),("chongqingyinhang","重庆银行"),
    ("AIlyb","AI 录音笔"),("vsc","Visual Studio Code"),("gj","键盘映射"),("sz","Kivo 设置"),("chajianshezhi","Kivo 设置")})
{
    var result=c.Results(input).FirstOrDefault()?.Title;
    if(result!=want) throw new Exception(input+" returned "+result);
    Console.WriteLine(input+" -> "+result);
}
var real=Catalog.Discover();
var desktop=new Catalog(tmp);
desktop.All.AddRange(real);
var cindy=desktop.Results("cindy").ToList();
Console.WriteLine($"Apps {desktop.Grid(false).Count()}, tools {desktop.Grid(true).Count()}, Cindy {cindy.Count}, merged {cindy.FirstOrDefault()?.AlternatePaths.Length}");
Console.WriteLine(string.Join(", ", desktop.Grid(false).Take(16).Select(a=>a.Title)));
if(desktop.Grid(false).Any(a=>a.Title.StartsWith("Application Verifier")))throw new Exception("tool in apps");
var path=System.IO.Path.Combine(tmp,"Test.exe");
dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
Entry Link(string title,string args)
{
    var link=System.IO.Path.Combine(tmp,title+".lnk");
    dynamic shortcut=shell.CreateShortcut(link);
    shortcut.TargetPath=path;
    shortcut.Arguments=args;
    shortcut.Save();
    return new Entry(title,link);
}
var links=new[]{Link("Zebra",""),Link("ZebraAlias",""),Link("Profile","--profile=One"),Link("Profile2","--profile=one")};
links[1].DesktopShortcut=true;
var document=Link("Document","");
document.DesktopShortcut=true;
dynamic docLink=shell.CreateShortcut(document.Detail);
docLink.TargetPath=System.IO.Path.Combine(tmp,"notes.txt");
docLink.Save();
if(Catalog.Index(new[]{document,links[1]}).Single().Title!="ZebraAlias")throw new Exception("desktop shortcut filtering");
System.IO.File.Delete(document.Detail);
var indexed=Catalog.Index(links.Append(new Entry("Administrative Tools","test")));
var check=new Catalog(tmp);
check.All.AddRange(indexed);
if(indexed.Count!=4 || check.Results("ZebraAlias").Single().Title!="Zebra" || check.Grid(true).Single().Title!="Administrative Tools" ||
    check.Results("administrative").Count()!=1 || check.Results("").Any(x=>x.Tool))throw new Exception("index grouping");
await check.RecordAsync(links[1]);
if(check.Grid(false).First().Title!="Zebra")throw new Exception("history merge");
await check.ClearHistoryAsync();
await check.ObserveAsync(path);
await check.ObserveAsync(path);
if(check.Grid(false).First().Title!="Zebra" || System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(tmp,"usage.json"))).RootElement.GetArrayLength()!=1)
    throw new Exception("observed use");
await check.ClearHistoryAsync();
foreach(var item in links)System.IO.File.Delete(item.Detail);
Console.WriteLine("PASS dedup, alias and profile separation, folder, history and foreground ranking");
Console.WriteLine(real.Count+" indexed, "+real.Count(e=>e.Rank("jsq")<3)+" match jsq");
if(c.Results("").Any(e=>e==c.Settings||e==c.Keyboard)) throw new Exception("Pinned plugins");
var now=DateTimeOffset.UtcNow;
var legacy=System.IO.Path.Combine(tmp,"recent.txt");
System.IO.File.WriteAllLines(legacy,new[]{"微信","Calculator"});
var usage=new Usage(tmp);
if(new Catalog(tmp){All={new Entry("微信","微信"),new Entry("Calculator","Calculator")}}.Results("").First().Title!="微信") throw new Exception("Migration");
usage.Clear();
for(int i=0;i<18;i++) usage.Record("old",now.AddDays(-120));
for(int i=0;i<6;i++) usage.Record("frequent",now.AddMinutes(-30));
usage.Record("once",now.AddMinutes(-1));
usage.Record("latest",now);
var scores=new Usage(tmp).Scores(now);
if(!(scores["latest"]>scores["frequent"] && scores["frequent"]>scores["once"] && scores["once"]>scores["old"])) throw new Exception("Order");
var ranked=new Catalog(tmp);
ranked.All.AddRange(new[]{new Entry("Alpha","once"),new Entry("Alphabet","latest"),new Entry("Alpine","frequent")});
if(ranked.Results("Alpha").First().Title!="Alpha" || ranked.Results("Al").First().Title!="Alphabet") throw new Exception("Relevance");
usage.Clear();
if(new Usage(tmp).Scores(now).Count!=0) throw new Exception("Clear");
System.IO.Directory.Delete(tmp);
Console.WriteLine("PASS: home, migration, frequency, recency, decay, relevance, reload, clear");
c.KeyboardEnabled=false;
foreach(var term in new[]{"gj","键盘","改键","keyboard","gaijian","key","remap","jianpan","键盘映射"})
    if(c.Results(term).Contains(c.Keyboard)) throw new Exception("Hidden plugin returned for "+term);
if(!c.Results("sz").Contains(c.Settings)) throw new Exception("Settings inaccessible");
c.KeyboardEnabled=true;
if(!c.Results("gj").Contains(c.Keyboard)) throw new Exception("Plugin not restored");
Console.WriteLine("PASS: keyboard visibility and re-enable");
foreach(var query in new[]{"pad","oppo","xnp","pbms","xuniping","pingban"})
    if(!c.Results(query).Contains(c.Pad)) throw new Exception(query);
if(c.Results("").Contains(c.Pad)) throw new Exception("Pinned pad");
c.PadEnabled=false;
if(c.Results("pad").Contains(c.Pad)) throw new Exception("Pad visibility");
Console.WriteLine("PASS: Pad aliases, home and visibility");
