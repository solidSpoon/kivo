using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
namespace Kivo;
public partial class Palette
{
    // Runs in the local Kivo process. No synthetic system input or external launches.
    public async void Stress()
    {
        var log=Path.Combine(Path.GetTempPath(),"Kivo-stress.txt");
        try
        {
            Left=-30000;Top=-30000;ShowActivated=false;Opacity=0;
            Show();
            for(int w=0;loading && w<600;w++) await Task.Delay(50);
            if(loading || catalog.All.Count<3) throw new Exception("Index unavailable");
            string[] words={"w","wx","s","sz","k","ke","gj","j","jsq","c","a","z","no-match-kivo",""};
            var samples=new System.Collections.Generic.List<double>();
            for(int i=0;i<1000;i++)
            {
                var watch=Stopwatch.StartNew();
                if(i%10==0){Hide();Show();}
                Query.Text=words[i%words.Length];
                await Dispatcher.Yield(DispatcherPriority.Background);
                if(Results.Items.Count>0) SelectRow(i%Results.Items.Count);
                if(i%25==0){Settings(null,null);Back(null,null);}
                if(i%50==0 && catalog.KeyboardEnabled){Mapping(null,null);Back(null,null);}
                if(i%200==199) Refresh(null,null);
                if(i%50==0) File.WriteAllText(log,"progress "+i);
                samples.Add(watch.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            File.WriteAllText(log,$"PASS. 1000 queries, 100 visibility cycles, 40 settings, 5 refreshes. p95={samples[949]:F1}ms max={samples[^1]:F1}ms");
        }
        catch(Exception e){File.WriteAllText(log,e.ToString());}
        finally{Close();}
    }
}
