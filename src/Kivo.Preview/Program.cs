using System;
using System.Linq;
namespace Kivo
{
    static class Program
    {
        static void Main(string[] args)
        {
            var plugins = new IPlugin[] { new KeyboardPlugin(), new ApplicationsPlugin() };
            string query = args.Length == 0 ? "改键" : string.Join(" ", args);
            Console.WriteLine("Kivo / " + query);
            foreach (var result in Search.Find(plugins, query).Take(8))
                Console.WriteLine("{0}    {1}", result.Title, result.Detail);
        }
    }
}
