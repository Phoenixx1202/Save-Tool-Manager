using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SaveToolManager
{
    public static class SaveToolLanguage
    {
        [Serializable] public class Entry {public string pt,en,es;}
        [Serializable] public class Catalog {public Entry[] entries;}
        static readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>(StringComparer.Ordinal);
        static readonly List<Tuple<Regex,Entry>> templates=new List<Tuple<Regex,Entry>>();
        static bool loaded;
        public static string Override;
        public static string Language {get;private set;}="pt-BR";
        public static CultureInfo Culture {get{return CultureInfo.GetCultureInfo(Language);}}
        public static string Resolve(SystemLanguage language){return language==SystemLanguage.Portuguese?"pt-BR":language==SystemLanguage.Spanish?"es-ES":"en-US";}
        public static void Initialize()
        {
            Language=Override??Resolve(Application.systemLanguage);
            if(loaded)return;
            var resource=Resources.Load<TextAsset>("SaveToolTranslations");if(resource==null)throw new InvalidOperationException("Missing SaveToolTranslations");
            foreach(var entry in JsonUtility.FromJson<Catalog>(resource.text).entries){
                entries.Add(entry.pt,entry);
                if(entry.pt.Contains("{0}")){
                    string pattern=Regex.Escape(entry.pt);
                    pattern=Regex.Replace(pattern,@"\\\{\d+}","(.+?)");
                    templates.Add(Tuple.Create(new Regex("^"+pattern+"$",RegexOptions.CultureInvariant),entry));
                }
            }
            loaded=true;
            templates.Sort((a,b)=>b.Item2.pt.Length.CompareTo(a.Item2.pt.Length));
        }
        public static string Text(string source,params object[] args)
        {
            if(source==null)return "";if(!loaded)Initialize();
            string format=source;Entry entry;
            if(Language!="pt-BR"){
                if(entries.TryGetValue(source,out entry))format=Language=="es-ES"?entry.es:entry.en;
                else if(args.Length==0){
                    foreach(var template in templates){var match=template.Item1.Match(source);if(!match.Success)continue;
                        var captures=match.Groups.Cast<Group>().Skip(1).Select(g=>(object)TextAtom(g.Value)).ToArray();
                        return string.Format(Culture,Language=="es-ES"?template.Item2.es:template.Item2.en,captures);
                    }
                    // Composed metadata keeps values intact while translating known UI atoms.
                    if(source.Contains(" · "))return string.Join(" · ",source.Split(new[]{" · "},StringSplitOptions.None).Select(TextAtom));
                    if(source.EndsWith("  ⌄",StringComparison.Ordinal))return TextAtom(source.Substring(0,source.Length-3))+"  ⌄";
                }
            }
            return args.Length==0?format:string.Format(Culture,format,args.Select(a=>a is string?TextAtom((string)a):a).ToArray());
        }
        static string TextAtom(string value){Entry e;return entries.TryGetValue(value,out e)?(Language=="es-ES"?e.es:Language=="en-US"?e.en:e.pt):value;}
        public static string Date(string value)
        {
            DateTime time;return DateTime.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out time)&&value!=null&&value.Contains("-")?time.ToLocalTime().ToString("g",Culture):value??"—";
        }
    }
}
