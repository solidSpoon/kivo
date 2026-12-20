using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TinyPinyin;

namespace Kivo;

internal static class IndexTerms
{
    static readonly Dictionary<string,string> translations=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Calculator"]="计算器", ["Notepad"]="记事本", ["Paint"]="画图",
        ["Settings"]="设置", ["File Explorer"]="文件资源管理器", ["Snipping Tool"]="截图工具",
        ["Terminal"]="终端", ["Task Manager"]="任务管理器", ["Microsoft Store"]="微软商店",
        ["Camera"]="相机", ["Photos"]="照片", ["Clock"]="时钟", ["Calendar"]="日历",
        ["Google Chrome"]="谷歌浏览器", ["Microsoft Edge"]="浏览器",
        ["WeChat"]="微信", ["Weixin"]="微信", ["DingTalk"]="钉钉", ["Feishu"]="飞书"
    };
    public static string Compact(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray());

    public static Entry Expand(Entry entry)
    {
        var terms=new HashSet<string>(entry.Terms,StringComparer.OrdinalIgnoreCase);
        if(translations.TryGetValue(entry.Title,out string localized)) terms.Add(localized);
        foreach(var name in terms.ToArray())
        {
            string cleaned=Compact(name);
            if(cleaned.Length>0) terms.Add(cleaned);
            if(!cleaned.Any(PinyinHelper.IsChinese))
            {
                string acronym=string.Concat(name.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(word=>word[0]));
                if(acronym.Length>1) terms.Add(acronym);
                continue;
            }
            var full=new StringBuilder();
            var initials=new StringBuilder();
            for(int i=0;i<cleaned.Length;i++)
            {
                char c=cleaned[i];
                string syllable=PinyinHelper.IsChinese(c)?PinyinHelper.GetPinyin(c):c.ToString();
                if(c=='乐' && i>0 && cleaned[i-1]=='音') syllable="yue";
                if(c=='行' && i>0 && cleaned[i-1]=='银') syllable="hang";
                if(c=='重' && i+1<cleaned.Length && cleaned[i+1]=='庆') syllable="chong";
                if(string.IsNullOrEmpty(syllable)) continue;
                full.Append(syllable);
                initials.Append(syllable[0]);
            }
            terms.Add(full.ToString());
            terms.Add(initials.ToString());
        }
        return new Entry(entry.Title,entry.Detail,terms.Where(x=>x.Length>0 && x!=entry.Title).ToArray());
    }
}
