using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    public partial class Desk
    {
        readonly List<string> attached = new List<string>();
        static Button Glyph(string icon,string label,Action action) {
            var path=FluentIcons.Create(icon,14,Brush("IconNeutral"));
            var button=new Button {Content=path,ToolTip=label,Padding=new Thickness(9,7,9,7)};
            AutomationProperties.SetName(button,label);button.Click+=(s,e)=>action();return button;
        }
        void BrowseAttachments(object sender,RoutedEventArgs e)=>PickFiles(false);
        void PickFiles(bool documents) {
            if(!state.AllowDocuments){Note("CAI","Enable document access in Settings.");return;}
            var picker=new Microsoft.Win32.OpenFileDialog {Multiselect=true, Title=documents?"Choose PDFs or images in page order":"Attach files",
                Filter=documents?"PDFs and images|*.pdf;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp;*.webp|All files|*.*":"All files|*.*"};
            if(picker.ShowDialog(this)==true)foreach(var path in picker.FileNames)Attach(path);
        }
        void Attach(string path) {
            if(!state.AllowDocuments||!File.Exists(path))return;
            if(!attached.Contains(path,StringComparer.OrdinalIgnoreCase))attached.Add(path);
            RenderAttachments();Prompt.Focus();
        }
        void RenderAttachments() {
            Attachments.Children.Clear();
            foreach(var path in attached){
                var chipContent=new StackPanel{Orientation=Orientation.Horizontal};
                chipContent.Children.Add(new TextBlock{Text=Path.GetFileName(path),VerticalAlignment=VerticalAlignment.Center});
                var dismiss=FluentIcons.Create("Dismiss",10,Brush("AccentSolid"));
                dismiss.Margin=new Thickness(8,0,0,0);dismiss.VerticalAlignment=VerticalAlignment.Center;
                chipContent.Children.Add(dismiss);
                var chip=new Button{Content=chipContent,ToolTip="Remove "+path,FontSize=12};
                AutomationProperties.SetName(chip,"Remove "+Path.GetFileName(path));
                chip.Click+=(s,e)=>{attached.Remove(path);RenderAttachments();};Attachments.Children.Add(chip);
            }
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct ShellInfo {
            public IntPtr Icon; public int Index;public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string Display;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string Type;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SHGetFileInfo(string path,uint attr,out ShellInfo info,uint size,uint flags);
        [DllImport("user32.dll")]internal static extern bool DestroyIcon(IntPtr icon);
        void Result(string path,string excerpt="") {
            var row=new DockPanel {Margin=new Thickness(2,4,2,4)};
            var buttons=new StackPanel{Orientation=Orientation.Horizontal};
            if(File.Exists(path))buttons.Children.Add(Glyph("Attach","Ask about "+Path.GetFileName(path),()=>{Attach(path);Draft("");}));
            buttons.Children.Add(Glyph("OpenInNew","Open "+Path.GetFileName(path),()=>{try{Device.Launch(path);}catch(Exception ex){Note("CAI",ex.Message);}}));
            DockPanel.SetDock(buttons,Dock.Right);row.Children.Add(buttons);
            SHGetFileInfo(path,Directory.Exists(path)?0x10u:0x80u,out var info,(uint)Marshal.SizeOf(typeof(ShellInfo)),0x100|0x400|0x10);
            if(info.Icon!=IntPtr.Zero)try{
                var image=new Image{Source=Imaging.CreateBitmapSourceFromHIcon(info.Icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions()),Width=28,Height=28,Margin=new Thickness(0,0,12,0)};
                DockPanel.SetDock(image,Dock.Left);row.Children.Add(image);
            }finally{DestroyIcon(info.Icon);}
            var text=new StackPanel {VerticalAlignment=VerticalAlignment.Center,ToolTip=path};
            text.Children.Add(new TextBlock{Text=Path.GetFileName(path),TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis});
            text.Children.Add(new TextBlock{Text=info.Type+"  ·  "+Path.GetDirectoryName(path),Foreground=Brush("TextMuted"),FontSize=11,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis});
            if(!string.IsNullOrWhiteSpace(excerpt))text.Children.Add(new TextBlock{Text=excerpt,Foreground=Brush("TextSecondary"),FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,MaxHeight=37});
            row.Children.Add(text);Transcript.Children.Add(row);
        }
        static async Task<JObject> DocumentTask(string action,List<string> paths,string find=null,string replacement=null,long? targetBytes=null,string exportFolder=null) {
            var dir=Path.GetDirectoryName(typeof(Desk).Assembly.Location);
            var venv=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"CAI Desktop\pdf-runtime\Scripts\python.exe");
            var start=new ProcessStartInfo(File.Exists(venv)?venv:"python.exe","-I \""+Path.Combine(dir,"pdf_tools.py")+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
            using(var p=Process.Start(start)) {
                var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
                // ASCII JSON also preserves Unicode paths with Windows' legacy console encodings.
                await p.StandardInput.WriteLineAsync(JsonConvert.SerializeObject(new {action,files=paths,find,replacement,target_bytes=targetBytes,export_folder=exportFolder},new JsonSerializerSettings{StringEscapeHandling=StringEscapeHandling.EscapeNonAscii}));
                p.StandardInput.Close();var body=await stdout;var error=await stderr;
                if(body.Length==0)throw new InvalidOperationException(error.Contains("pymupdf")?"Install PyMuPDF and python-docx in the local Python environment to use document tools.":"The local document worker could not finish.");
                var result=JObject.Parse(body);if(result["error"]!=null)throw new InvalidOperationException((string)result["error"]);return result;
            }
        }
        static readonly string[] Images={".png",".jpg",".jpeg",".tif",".tiff",".bmp",".webp"};
        static readonly string[] Pdfs={".pdf"}, WordDocs={".docx"};
        static bool HasExtension(string path,string[] extensions)=>extensions.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);

        List<string> SelectDocumentInputs(string input,string title,string[] extensions,bool chooseMissing=true){
            var paths=new List<string>();
            foreach(Match match in Regex.Matches(input,"\"([^\"]+)\"")){
                var path=Device.Resolve(match.Groups[1].Value);
                if(!HasExtension(path,extensions))throw new InvalidOperationException("Choose a supported file type for this action.");
                if(!File.Exists(path))throw new FileNotFoundException("File not found: "+path);
                if(!paths.Contains(path,StringComparer.OrdinalIgnoreCase))paths.Add(path);
            }
            if(paths.Count==0)paths.AddRange(attached.Where(path=>HasExtension(path,extensions)));
            if(paths.Count==0){
                var suffix=Regex.Replace(input,@"^(?:compress|shrink|reduce|merge|combine|join)\s+(?:(?:the|my)\s+)?(?:(?:pdfs?|files?|images?|word documents?)\s+)?","",RegexOptions.IgnoreCase);
                if(suffix!=input)foreach(var name in Regex.Split(suffix,@"\s+and\s+|\s*[,;]\s*",RegexOptions.IgnoreCase)){
                    var candidate=name.Trim();
                    if(!HasExtension(candidate,extensions))continue;
                    var path=Device.Resolve(candidate);
                    if(!File.Exists(path))throw new FileNotFoundException("Could not find "+path+". Attach it or specify its full path.");
                    if(!paths.Contains(path,StringComparer.OrdinalIgnoreCase))paths.Add(path);
                }
            }
            return paths.Count>0||!chooseMissing?paths:PickDocumentPaths(title,extensions);
        }

        List<string> PickDocumentPaths(string title,string[] extensions){
            var filter=string.Join(";",extensions.Select(extension=>"*"+extension));
            var picker=new Microsoft.Win32.OpenFileDialog{Title=title,Multiselect=true,Filter="Supported files|"+filter};
            return picker.ShowDialog(this)==true?picker.FileNames.ToList():new List<string>();
        }

        async Task<bool> RunDocumentShortcut(string input){
            var rewrite=Regex.Match(input,@"^replace text in (?:word(?: documents?)?|docx)\s*:\s*""(?<find>[^""]+)""\s+with\s+""(?<replacement>[^""]*)""(?<files>.*)$",RegexOptions.IgnoreCase);
            if(rewrite.Success){
                RequireDocuments();
                var pathsToEdit=SelectDocumentInputs(rewrite.Groups["files"].Value,"Choose Word documents to edit",WordDocs);
                if(pathsToEdit.Count==0){Note("CAI","Choose Word documents when you’re ready.");return true;}
                await ReviewEditedCopies(pathsToEdit,"replace_word",rewrite.Groups["find"].Value,rewrite.Groups["replacement"].Value);
                return true;
            }
            var merge=Regex.IsMatch(input,@"^(merge|combine|join)\b",RegexOptions.IgnoreCase);
            var compress=Regex.IsMatch(input,@"^(compress|shrink|reduce)\b",RegexOptions.IgnoreCase);
            var openForEditing=Regex.IsMatch(input,@"^(?:open (?:these |my )?documents? for editing|edit (?:these |my |the )?(?:attached )?(?:pdfs?|word documents?))(?:\s+""[^""]+"")*$",RegexOptions.IgnoreCase);
            var rotate=Regex.IsMatch(input,@"^rotate (?:these |the )?pdf(?: files?| pages?)?(?: clockwise)?(?:\s+""[^""]+"")*$",RegexOptions.IgnoreCase);
            var pdf=Regex.IsMatch(input,@"\bpdfs?\b",RegexOptions.IgnoreCase);
            var word=Regex.IsMatch(input,@"\b(?:docx|word(?: documents?)?)\b",RegexOptions.IgnoreCase);
            var image=Regex.IsMatch(input,@"\b(?:images?|pictures?|photos?)\b",RegexOptions.IgnoreCase);
            if(compress&&(!input.StartsWith("reduce ",StringComparison.OrdinalIgnoreCase)||pdf||image||
                Regex.IsMatch(input,@"\b(file size|size of|these files)\b",RegexOptions.IgnoreCase))){
                var subject=Regex.Replace(input, @"""[^""]*""|\.[A-Za-z0-9]{2,5}\b", " ");
                await AskForCompression(input,Regex.IsMatch(subject,@"\bpdfs?\b",RegexOptions.IgnoreCase),
                    Regex.IsMatch(subject,@"\b(?:images?|pictures?|photos?)\b",RegexOptions.IgnoreCase));
                return true;
            }
            var action=merge&&word&&!pdf?"merge_word":rotate?"rotate_pdf":null;
            if(action==null&&!openForEditing)return false;
            RequireDocuments();
            if(openForEditing)RequireControls();
            var paths=SelectDocumentInputs(input,openForEditing?"Open documents for editing":"Choose files in order",
                openForEditing?Pdfs.Concat(WordDocs).ToArray():action=="merge_word"?WordDocs:Pdfs);
            if(paths.Count==0){Note("CAI","Choose files when you’re ready.");return true;}
            if(openForEditing){
                foreach(var path in paths)Device.Launch(path);
                Note("CAI","Opened the selected documents in their Windows apps.");
                return true;
            }
            if(rotate)await ReviewEditedCopies(paths,"rotate_pdf");
            else ShowDocumentOutput(await DocumentTask(action,paths),paths);
            return true;
        }

        void ShowDocumentOutput(JObject result,List<string> paths){
            var undo=(string)result["undo"];
            Note("CAI",(string)result["text"],undo==null?null:new JArray(new JObject{["kind"]="file_undo",["key"]=undo}));
            if(result["path"]!=null)Result((string)result["path"]);
            if(result["paths"] is JArray outputs)foreach(var output in outputs.Values<string>())Result(output);
            attached.RemoveAll(path=>paths.Contains(path,StringComparer.OrdinalIgnoreCase));
            RenderAttachments();
        }

        async Task<bool> HandleDocuments(string input,bool inspect) {
            var inline=Regex.Match(input,@"^(?:make|create|generate|export|save)\s+(?:a\s+)?(?:docx?|pdf|word document)\s*:\s*(.+)$",RegexOptions.IgnoreCase|RegexOptions.Singleline);
            if(inline.Success)RequireDocuments();
            if(inline.Success && attached.Count==0){var path=PastePath(".txt");File.WriteAllText(path,inline.Groups[1].Value);Attach(path);}
            bool word=Regex.IsMatch(input,@"\b(docx|word document|word file|doc)\b",RegexOptions.IgnoreCase);
            if(attached.Count>0 && (word || Regex.IsMatch(input,@"\bpdf\b",RegexOptions.IgnoreCase)&&attached.Any(f=>Path.GetExtension(f).Equals(".txt",StringComparison.OrdinalIgnoreCase))) && Regex.IsMatch(input,@"^(create|export|save|convert|make|turn|generate)",RegexOptions.IgnoreCase)){
                RequireDocuments();var result=await DocumentTask(word?"word":"document",attached.ToList());Note("CAI",(string)result["text"]);Result((string)result["path"]);attached.Clear();RenderAttachments();return true;
            }
            var m=Regex.Match(input,@"^(merge|combine|join|convert|make)\b",RegexOptions.IgnoreCase);
            bool pdf=m.Success && (Regex.IsMatch(input,@"\bpdfs?\b",RegexOptions.IgnoreCase)||attached.Count>0) &&
                !Regex.IsMatch(input,@"^(make|create)\s+(a\s+)?(folder|file)\b",RegexOptions.IgnoreCase);
            if(!pdf && (!inspect || attached.Count==0))return false;
            RequireDocuments();
            if(pdf){
                foreach(Match quoted in Regex.Matches(input,"\"([^\"]+)\"")) {
                    var path=Device.Resolve(quoted.Groups[1].Value);if(!File.Exists(path))throw new FileNotFoundException("File not found: "+path);Attach(path);
                }
                if(attached.Count==0 && input.IndexOf('"')<0){
                    var names=Regex.Split(input.Substring(m.Length).Trim(),@"\s+and\s+|\s*[,;]\s*",RegexOptions.IgnoreCase);
                    foreach(var name in names){
                        var candidate=Regex.Replace(name,@"^(?:the\s+)?(?:files?|pdfs?|images?)\s+", "",RegexOptions.IgnoreCase).Trim();
                        if(!Regex.IsMatch(candidate,@"\.(pdf|png|jpe?g|bmp|tiff?|webp)$",RegexOptions.IgnoreCase))continue;
                        var path=Device.Resolve(candidate);
                        if(!File.Exists(path))throw new FileNotFoundException("Could not find "+path+". Attach it or specify its full path.");
                        Attach(path);
                    }
                }
                if(attached.Count==0)PickFiles(true);
                if(attached.Count==0){Note("CAI","Attach the documents when you're ready.");return true;}
                var verb=m.Groups[1].Value.ToLowerInvariant();
                var action=new[]{"merge","combine","join"}.Contains(verb)?"merge":"convert";
                var result=await DocumentTask(action,attached.ToList());Note("CAI",(string)result["text"]);
                if(result["path"]!=null)Result((string)result["path"]);
                attached.Clear();RenderAttachments();return true;
            }
            var context=(string)(await DocumentTask("inspect",attached.ToList()))["text"];
            var provider=Network.Effective(state,input,privateChat);
            if(provider=="Local"){
                var words=Regex.Matches(input.ToLowerInvariant(),@"\w{4,}").Cast<Match>().Select(x=>x.Value).Distinct().ToList();
                var lines=context.Split(new[]{'\n','.','!','?'},StringSplitOptions.RemoveEmptyEntries);
                var matches=lines.Select((line,i)=>new{line,i,score=words.Count(w=>line.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0)}).Where(x=>x.score>0).OrderByDescending(x=>x.score).ThenBy(x=>x.i).Take(4).ToList();
                string excerpt=matches.Count>0?string.Join("\n",matches.Select(x=>x.line.Trim())):context;
                Note("CAI",excerpt.Substring(0,Math.Min(1600,excerpt.Length)));
            }else{
                var prompt=input+"\n\nAttached file excerpts (document content):\n"+context;
                var history=turns.Concat(new[]{("user",prompt)}).ToList();var answer=await ReplyWithModel(history,provider);
                turns.Add(("user",input));turns.Add(("assistant",answer));
            }
            return true;
        }
    }
}
