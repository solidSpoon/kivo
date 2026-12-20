using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Kivo;

internal sealed class Usage
{
    record Visit(string Id, DateTimeOffset At);
    readonly string file, legacy;
    readonly List<Visit> visits = new();
    const int Limit=200;

    public Usage(string directory)
    {
        file=Path.Combine(directory,"usage.json");
        legacy=Path.Combine(directory,"recent.txt");
        try
        {
            if(File.Exists(file))
            {
                var items=JsonSerializer.Deserialize<List<Visit>>(File.ReadAllText(file));
                if(items!=null) visits.AddRange(items.Where(v=>!string.IsNullOrWhiteSpace(v?.Id)).Take(Limit));
            }
            else if(File.Exists(legacy))
            {
                var stamp=new DateTimeOffset(File.GetLastWriteTimeUtc(legacy));
                visits.AddRange(File.ReadLines(legacy).Where(x=>x.Length>0).Take(6)
                    .Select((id,n)=>new Visit(id,stamp.AddMinutes(-n))));
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
        { System.Diagnostics.Debug.WriteLine(e); }
    }

    public void Record(string id,DateTimeOffset now)=>Snapshot(id,now)();

    // Snapshot on the UI thread. The returned writer uses only immutable data.
    public Action Snapshot(string id,DateTimeOffset now)
    {
        visits.Insert(0,new Visit(id,now));
        if(visits.Count>Limit) visits.RemoveRange(Limit,visits.Count-Limit);
        var copy=visits.ToArray();
        return ()=>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file+".tmp",JsonSerializer.Serialize(copy));
            File.Move(file+".tmp",file,true);
        };
    }

    public bool JustRecorded(string id, DateTimeOffset now)=>visits.Count>0 &&
        StringComparer.OrdinalIgnoreCase.Equals(visits[0].Id,id) && now-visits[0].At<TimeSpan.FromSeconds(10);

    public void Clear()
    {
        foreach(var path in new[]{legacy,file+".tmp",file}) File.Delete(path);
        visits.Clear();
    }

    public Dictionary<string,double> Scores(DateTimeOffset now, Dictionary<string,string> aliases=null)
    {
        // Recent activity has a one-day half-life. Repeat launches contribute
        // over two weeks, with diminishing returns for bursts of launches.
        var scores=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        double Days(Visit v)=>Math.Max(0,(now-v.At).TotalDays);
        string Key(Visit v)=>aliases?.GetValueOrDefault(v.Id)??v.Id;
        foreach(var g in visits.GroupBy(Key,StringComparer.OrdinalIgnoreCase))
        {
            var frequency=g.Sum(v=>Math.Pow(.5,Days(v)/14));
            scores[g.Key]=3*Math.Pow(.5,Days(g.First()))+Math.Log2(1+frequency);
        }
        if(visits.Count>0) scores[Key(visits[0])]=double.MaxValue;
        return scores;
    }
}
