using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Kivo
{
    public sealed class Entry
    {
        public readonly string Title, Detail;
        public readonly string[] Terms;
        internal string IconPath {get;set;}
        internal int IconIndex {get;set;}
        internal string Identity {get;set;}
        internal string[] AlternatePaths {get;set;}=Array.Empty<string>();
        internal bool Tool {get;set;}

        public Entry(string title, string detail, params string[] aliases)
        {
            Title = title;
            Detail = detail;
            Terms = new[] { title }.Concat(aliases).ToArray();
        }

        public int Rank(string query)
        {
            if (Terms.Any(t => string.Equals(t, query, StringComparison.OrdinalIgnoreCase))) return 0;
            if (Terms.Any(t => t.StartsWith(query, StringComparison.OrdinalIgnoreCase))) return 1;
            return Terms.Any(t => t.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ? 2 : 3;
        }
    }

    public interface IPlugin
    {
        IEnumerable<Entry> Entries();
    }

    public sealed class KeyboardPlugin : IPlugin
    {
        public IEnumerable<Entry> Entries()
        {
            yield return new Entry("键盘映射", "预设预览 · 左 Win → 左 Alt，左 Alt → 左 Win，右 Win → 右 Alt，右 Alt → 右 Ctrl",
                "改键", "键盘", "key", "keyboard", "remap", "gaijian", "jianpan");
        }
    }

    public sealed class ApplicationsPlugin : IPlugin
    {
        public IEnumerable<Entry> Entries()
        {
            var roots = new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in roots)
            {
                var root = Environment.GetFolderPath(folder);
                if (!Directory.Exists(root)) continue;
                foreach (var path in Shortcuts(root))
                    if (seen.Add(path)) yield return new Entry(Path.GetFileNameWithoutExtension(path), path);
            }
        }

        static IEnumerable<string> Shortcuts(string root)
        {
            var dirs = new Stack<string>();
            dirs.Push(root);
            while (dirs.Count > 0)
            {
                var dir = dirs.Pop();
                string[] files;
                try
                {
                    files = Directory.GetFiles(dir, "*.lnk");
                    foreach (var sub in Directory.GetDirectories(dir))
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0) dirs.Push(sub);
                }
                catch (UnauthorizedAccessException) { continue; }
                catch (IOException) { continue; }
                foreach (var file in files) yield return file;
            }
        }
    }

    public static class Search
    {
        public static IEnumerable<Entry> Find(IEnumerable<IPlugin> plugins, string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return Enumerable.Empty<Entry>();
            return plugins.SelectMany(p => p.Entries())
                .Select(e => new { Item = e, Score = e.Rank(query.Trim()) })
                .Where(r => r.Score < 3).OrderBy(r => r.Score).ThenBy(r => r.Item.Title)
                .Select(r => r.Item);
        }
    }
}
