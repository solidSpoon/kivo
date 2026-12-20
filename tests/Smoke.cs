using System;
using System.Linq;
using Kivo;
class Tests
{
    static void Main()
    {
        var plugins = new IPlugin[] { new KeyboardPlugin() };
        foreach (var q in new[] { "改键", "键盘", " KEY ", "gaijian", "remap" })
            if (Search.Find(plugins, q).Single().Title != "键盘映射") throw new Exception(q);
        if (Search.Find(plugins, " ").Any() || Search.Find(plugins, "xyz").Any()) throw new Exception();
        var apps = new ApplicationsPlugin();
        var first = apps.Entries().First();
        if (Search.Find(new[] { apps }, first.Title).First().Title != first.Title) throw new Exception();
        Console.WriteLine("PASS / shortcuts: " + apps.Entries().Count());
    }
}
