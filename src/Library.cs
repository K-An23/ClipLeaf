using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ClipLeaf {
    public class Clip {
        public string Id, Time, Text, Tag, Color, Source, App, Url, Page;
        public string When { get { return Time.Substring(0,16).Replace("T","  ·  "); } }
        public string Label { get { return Tag; } }
        public string Body { get { return Text; } }
        public string Origin { get { return Source + (String.IsNullOrEmpty(Page) ? "" : "   ·   第 " + Page + " 页"); } }
        public string Detail { get { return Origin + (String.IsNullOrEmpty(Url) ? "" : "\n" + Url); } }
        public string Ink { get { return Color; } }
        public Clip WithTag(string tag, string color) {
            var copy = (Clip)MemberwiseClone();
            copy.Tag = tag;
            copy.Color = color;
            return copy;
        }
        public bool Matches(string q) {
            return String.IsNullOrWhiteSpace(q) ||
                (Text+"\n"+Detail+"\n"+Tag+"\n"+Time+"\n"+App).IndexOf(q.Trim(), StringComparison.CurrentCultureIgnoreCase)>=0;
        }
    }

    class Library {
        public static readonly string[] Palette = { "#168374", "#B77912", "#5671CA", "#C75D6E", "#8853B2", "#3483A8", "#758B36", "#BF622F" };
        public const string DefaultTag = "未分类";
        public readonly string Root;
        public readonly List<Clip> All = new List<Clip>();
        public int Unreadable;
        public string Current { get { return All.Count == 0 ? DefaultTag : All[0].Tag; } }
        public IEnumerable<Clip> Tags { get { return All.GroupBy(c=>c.Tag).Select(g=>g.First()); } }
        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength=Int32.MaxValue }; }

        public Library(string root) {
            Root = root;
            Directory.CreateDirectory(root);
            foreach (var path in Directory.EnumerateFiles(root, "*.json").OrderByDescending(x=>x,StringComparer.Ordinal)) {
                try {
                    var c = Json().Deserialize<Clip>(File.ReadAllText(path));
                    if (c.Id != Path.GetFileNameWithoutExtension(path) || String.IsNullOrWhiteSpace(c.Tag)
                        || String.IsNullOrWhiteSpace(c.Text) || c.Time == null || c.Time.Length<16
                        || !Palette.Contains(c.Color)) throw new InvalidDataException();
                    All.Add(c);
                } catch (Exception) { Unreadable++; }
            }
        }

        public string ColorFor(string tag) {
            var existing = All.FirstOrDefault(x=>x.Tag==tag);
            if(existing!=null) return existing.Color;
            return Palette.OrderBy(p=>Tags.Count(x=>x.Color==p)).First();
        }

        public Clip Add(Clip c) {
            var now = DateTimeOffset.Now;
            c.Id = now.UtcDateTime.ToString("yyyyMMddHHmmssfffffff") + "-" + Guid.NewGuid().ToString("N");
            c.Time = now.ToString("yyyy-MM-dd'T'HH:mm:sszzz");
            c.Tag = Current;
            c.Color = ColorFor(c.Tag);
            Save(c);
            All.Insert(0,c);
            return c;
        }
        public Clip Retag(Clip c,string tag) {
            if(String.IsNullOrWhiteSpace(tag) || tag.Trim()==c.Tag) return c;
            int i=All.IndexOf(c);
            if (i<0) throw new InvalidOperationException("这条摘录已被更改或移除。");
            var updated=c.WithTag(tag.Trim(),ColorFor(tag.Trim()));
            Save(updated);
            All[i]=updated;
            return updated;
        }
        public void Remove(Clip c) {
            var trash=Path.Combine(Root,"removed");
            Directory.CreateDirectory(trash);
            File.Move(Path.Combine(Root,c.Id+".json"), Path.Combine(trash,c.Id+".json"));
            All.Remove(c);
        }
        void Save(Clip c) {
            var path=Path.Combine(Root,c.Id+".json");
            var value=new { c.Id,c.Time,c.Text,c.Tag,c.Color,c.Source,c.App,c.Url,c.Page };
            Write(path,Json().Serialize(value));
        }
        public static void Write(string path,string content) {
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(tmp,content,new UTF8Encoding(false));
            if(File.Exists(path)) File.Replace(tmp,path,null);
            else File.Move(tmp,path);
        }
        public static string Markdown(IEnumerable<Clip> clips) {
            var b = new StringBuilder("# 阅读摘录\r\n");
            string date="";
            foreach(var c in clips) {
                if(date!=c.Time.Substring(0,10)) {
                    date=c.Time.Substring(0,10);
                    b.AppendLine().AppendLine("## "+date);
                }
                b.AppendLine().AppendLine("**"+c.Time.Substring(11,5)+" · "+Escape(c.Tag)+"**").AppendLine();
                foreach(var line in c.Text.Replace("\r\n","\n").Replace('\r','\n').Split('\n'))
                    b.AppendLine("> "+line.Replace("<","&lt;"));
                b.AppendLine().AppendLine(Escape(c.Origin));
                if(!String.IsNullOrEmpty(c.Url)) b.AppendLine().AppendLine("<"+c.Url.Replace(">","%3E")+">");
            }
            return b.ToString();
        }
        static string Escape(string text) {
            return (text??"").Replace("\\","\\\\").Replace("<","&lt;").Replace("*","\\*").Replace("[","\\[").Replace("_","\\_");
        }
    }
}
