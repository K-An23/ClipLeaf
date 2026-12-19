using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Automation;

namespace ClipLeaf {
    static class Capture {
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern uint SendInput(uint n,Input[] keys,int size);
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint prev);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint fmt);
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint fmt,IntPtr ptr);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string fmt);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);
        // x64 INPUT with the KEYBDINPUT union starting at offset 8.
        [StructLayout(LayoutKind.Explicit,Size=40)]
        struct Input {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public ushort key;
            [FieldOffset(12)] public uint flags;
        }
        public static bool Send(params ushort[] keys) {
            var input=new Input[keys.Length*2];
            for(int i=0;i<keys.Length;i++){
                input[i]=new Input{type=1,key=keys[i]};
                input[input.Length-1-i]=new Input{type=1,key=keys[i],flags=2};
            }
            return SendInput((uint)input.Length,input,40)==input.Length;
        }
        static bool ModifiersDown() {
            foreach(int key in new[]{16,17,18,91,92}) if(GetAsyncKeyState(key)<0) return true;
            return false;
        }
        static int Pid(IntPtr h) { int pid;GetWindowThreadProcessId(h,out pid);return pid; }
        static string Title(IntPtr h) {
            var b=new StringBuilder(2048);
            GetWindowText(h,b,b.Capacity);
            return b.ToString().Trim();
        }
        static byte[] Read(uint format,int limit) {
            IntPtr data=GetClipboardData(format);
            if(data==IntPtr.Zero) return null;
            ulong size=GlobalSize(data).ToUInt64();
            if(size==0 || size>(ulong)limit) return null;
            IntPtr ptr=GlobalLock(data);
            if(ptr==IntPtr.Zero) return null;
            try {
                var bytes=new byte[(int)size];
                Marshal.Copy(ptr,bytes,0,bytes.Length);
                return bytes;
            } finally {GlobalUnlock(data);}
        }
        // Keep raw clipboard bytes. Do not deserialize objects from other applications.
        static Dictionary<uint,byte[]> Snapshot() {
            var result=new Dictionary<uint,byte[]>();
            int remaining=64*1024*1024;
            for(uint f=EnumClipboardFormats(0);f!=0;f=EnumClipboardFormats(f)){
                if(f==2 || f==3 || f==9 || f==14 || (f>=0x80 && f<0xc000)) continue;
                if(f==13 || f==8 || f==15 || f==17) {
                    if(GlobalSize(GetClipboardData(f)).ToUInt64()>(ulong)remaining)
                        throw new Exception("剪贴板中有较大的内容，请先处理后再摘录。");
                }
                var bytes=Read(f,remaining);
                if(bytes==null) continue;
                result.Add(f,bytes);
                remaining-=bytes.Length;
            }
            return result;
        }
        static void Restore(Dictionary<uint,byte[]> old) {
            if(!EmptyClipboard()) return;
            foreach(var item in old){
                IntPtr h=GlobalAlloc(2,(UIntPtr)item.Value.Length);
                if(h==IntPtr.Zero) continue;
                var dest=GlobalLock(h);
                if(dest!=IntPtr.Zero) {
                    Marshal.Copy(item.Value,0,dest,item.Value.Length);
                    GlobalUnlock(h);
                    if(SetClipboardData(item.Key,h)!=IntPtr.Zero) continue;
                }
                GlobalFree(h);
            }
        }
        static async Task<bool> Open(IntPtr handle) {
            for(int i=0;i<12;i++) { if(OpenClipboard(handle)) return true; await Task.Delay(14); }
            return false;
        }
        public class Position { public int? pageIndex {get;set;} }
        public class Annotation {
            public string id {get;set;}
            public string text {get;set;}
            public string pageLabel {get;set;}
            public int attachmentItemID {get;set;}
            public Position position {get;set;}
        }
        // Gecko stores pairs of length-prefixed UTF-16 strings. Lengths are big endian, in bytes.
        static int Number(byte[] b,ref int at) {
            int n=(b[at]<<24)|(b[at+1]<<16)|(b[at+2]<<8)|b[at+3];at+=4;return n;
        }
        static string Field(byte[] b,ref int at) {
            int n=Number(b,ref at);
            string value=Encoding.Unicode.GetString(b,at,n);at+=n;return value;
        }
        public static Annotation Zotero(byte[] data) {
            if(data==null) return null;
            try {
                int at=0;
                while(Number(data,ref at)==1) {
                    string key=Field(data,ref at), value=Field(data,ref at);
                    if(key!="zotero/annotation") continue;
                    var rows=new JavaScriptSerializer().Deserialize<Annotation[]>(value);
                    if(rows.Length==1 && rows[0].attachmentItemID>0 && rows[0].position!=null && rows[0].position.pageIndex>=0)
                        return rows[0];
                }
            } catch(Exception) { /* Unsupported payload. The plain text remains usable. */ }
            return null;
        }
        static string WebSource() {
            byte[] html=Read(RegisterClipboardFormat("HTML Format"),8*1024*1024);
            if(html==null) return null;
            string head=Encoding.UTF8.GetString(html,0,Math.Min(html.Length,4096));
            var match=Regex.Match(head,@"(?im)^SourceURL:\s*(https?://[^\s<>]+)");
            Uri u;
            if(!match.Success || !Uri.TryCreate(match.Groups[1].Value,UriKind.Absolute,out u) || u.UserInfo!="") return null;
            return u.GetLeftPart(UriPartial.Path);
        }
        const string NoText="没有读到新文本，请选中可复制的文字后重试。";
        static string AccessibleSelection() {
            var el=AutomationElement.FocusedElement;
            object pattern;
            if(el==null || el.Current.IsPassword || !el.TryGetCurrentPattern(TextPattern.Pattern,out pattern)) return null;
            var ranges=((TextPattern)pattern).GetSelection();
            return ranges.Length>0 ? ranges[0].GetText(-1) : null;
        }
        public static async Task<Clip> Take(IntPtr owner,Library lib,bool mark) {
            IntPtr h=GetForegroundWindow();
            int pid=Pid(h);
            if(pid==0 || pid==Process.GetCurrentProcess().Id) throw new Exception("请先在阅读窗口中选中文字。");
            string app=Process.GetProcessById(pid).ProcessName;
            var c=new Clip{App=app,Source=Title(h)};
            if(c.Source=="") c.Source=app;
            for(int i=0;i<160 && ModifiersDown();i++) await Task.Delay(15);
            if(GetForegroundWindow()!=h || ModifiersDown()) throw new Exception("请松开快捷键，并保持阅读窗口在前台。");
            // Never send Ctrl+C into a terminal where it may terminate a running job.
            if(Regex.IsMatch(app,"^(WindowsTerminal|OpenConsole|conhost|powershell|pwsh|cmd|mintty|wezterm-gui|putty|alacritty|ConEmu64|Code|Cursor|VSCodium|idea64|pycharm64)$",RegexOptions.IgnoreCase)){
                var task=Task.Run(new Func<string>(AccessibleSelection));
                if(await Task.WhenAny(task,Task.Delay(1800))!=task) throw new Exception(NoText);
                c.Text=await task;
                if(String.IsNullOrWhiteSpace(c.Text) || GetForegroundWindow()!=h) throw new Exception(NoText);
                return lib.Add(c);
            }
            if(!await Open(owner)) throw new Exception("剪贴板正忙，请重试。");
            Dictionary<uint,byte[]> old;
            uint before;
            try { old=Snapshot(); before=GetClipboardSequenceNumber(); }
            finally { CloseClipboard(); }
            if(GetForegroundWindow()!=h || ModifiersDown() || GetClipboardSequenceNumber()!=before || !Send(17,67))
                throw new Exception("窗口或剪贴板已变化，请重新摘录。");
            Annotation a=null;
            for(int i=0;i<55;i++) {
                await Task.Delay(20);
                if(GetClipboardSequenceNumber()==before) continue;
                if(!await Open(owner)) break;
                try {
                    int writer=Pid(GetClipboardOwner());
                    if(writer!=pid && (writer==0 || Process.GetProcessById(writer).ProcessName!=app))
                        throw new Exception("剪贴板被其他应用更新，未保存。");
                    var bytes=Read(13,32*1024*1024);
                    if(bytes==null) { Restore(old); break; }
                    c.Text=Encoding.Unicode.GetString(bytes).TrimEnd('\0');
                    if(String.Equals(app,"zotero",StringComparison.OrdinalIgnoreCase)) {
                        a=Zotero(Read(RegisterClipboardFormat("application/x-moz-custom-clipdata"),2*1024*1024));
                        if(a!=null) c.Page=String.IsNullOrEmpty(a.pageLabel) ? (a.position.pageIndex.Value+1).ToString() : a.pageLabel;
                    } else c.Url=WebSource();
                    Restore(old);
                } finally { CloseClipboard(); }
                break;
            }
            if(String.IsNullOrWhiteSpace(c.Text)) throw new Exception(NoText);
            lib.Add(c);
            if(mark && a!=null && String.IsNullOrEmpty(a.id) && !String.IsNullOrEmpty(a.text) &&
                a.text.Trim()==c.Text.Trim() && GetForegroundWindow()==h && Title(h)==c.Source && !ModifiersDown()) {
                Send(17,18,49);
                await Task.Delay(105);
            }
            return c;
        }
    }
}
