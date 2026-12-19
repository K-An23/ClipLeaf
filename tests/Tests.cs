using System;
using System.IO;
using System.Linq;
using System.Text;
using ClipLeaf;

class Tests {
    static int count;
    static void Check(bool value,string message) {
        if(!value) throw new Exception(message);
        Console.WriteLine("PASS "+message);count++;
    }
    static Clip Sample(string text) {
        return new Clip{Text=text,Source="论文标题 - Zotero",Page="12",App="zotero"};
    }
    static void Field(Stream s,string value) {
        var bytes=Encoding.Unicode.GetBytes(value);
        var size=BitConverter.GetBytes(bytes.Length);
        Array.Reverse(size);
        s.Write(size,0,size.Length);s.Write(bytes,0,bytes.Length);
    }
    static void Main(){
        var root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"check-"+Guid.NewGuid().ToString("N"));
        try {
            var lib=new Library(root);
            var a=lib.Add(Sample("第一句\r\nsecond line"));
            Check(a.Tag=="未分类","initial tag");
            a=lib.Retag(a," 动机 ");
            Check(a.Tag=="动机","edit and trim");
            var b=lib.Add(Sample("Another selection"));
            Check(a.Tag==b.Tag && a.Color==b.Color,"inherit tag and color");
            Check(lib.Retag(b,"   ")==b,"blank preserves tag");
            a=lib.Retag(a,"结果");
            Check(a.Color!=b.Color && lib.Current=="动机","retag old item keeps latest tag");
            lib=new Library(root);
            Check(lib.All.Count==2 && lib.Current=="动机" && lib.All[1].Text==a.Text,"reload and chronological order");
            Check(a.Matches("second") && b.Matches("SELECTION") && a.Matches("论文") && !a.Matches("unexpected"),"search");
            var md=Library.Markdown(lib.All.Where(c=>c.Tag=="结果"));
            Check(md.Contains("第 12 页") && md.Contains("> 第一句\r\n> second line") && !md.Contains("Another"),"filtered Markdown");
            lib.Remove(lib.All[0]);
            Check(new Library(root).Current=="结果" && Directory.GetFiles(Path.Combine(root,"removed")).Length==1,"recoverable removal");
            File.WriteAllText(Path.Combine(root,"broken.json"),"{");
            lib=new Library(root);
            Check(lib.Unreadable==1 && lib.All.Count==1,"preserve malformed files");
            using(var s=new MemoryStream()){
                s.Write(new byte[]{0,0,0,1},0,4);
                Field(s,"zotero/annotation");
                Field(s,"[{\"attachmentItemID\":55,\"pageLabel\":\"vii\",\"text\":\"原文\",\"position\":{\"pageIndex\":6}}]");
                var x=Capture.Zotero(s.ToArray());
                Check(x!=null && x.pageLabel=="vii" && x.text=="原文" && x.position.pageIndex==6,"Zotero page labels");
            }
            Check(Capture.Zotero(new byte[]{0,0,0,1,0,1})==null,"malformed metadata");
            Console.WriteLine(count+" checks passed");
        } finally {
            if(Directory.Exists(root)) Directory.Delete(root,true);
        }
    }
}
