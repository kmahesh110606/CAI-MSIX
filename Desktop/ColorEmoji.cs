using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaiDesktop {
    internal static class ColorEmoji {
        sealed class Node {
            internal readonly Dictionary<char,Node> Next=new Dictionary<char,Node>();
            internal ZipArchiveEntry Image;
        }
        sealed class Library {
            internal readonly Node Root=new Node();
            internal readonly Dictionary<string,BitmapSource> Decoded=new Dictionary<string,BitmapSource>();
            internal readonly Queue<string> Order=new Queue<string>();
            readonly ZipArchive archive;
            internal Library(){
                var resource=typeof(ColorEmoji).Assembly.GetManifestResourceStream("CaiDesktop.Twemoji");
                if(resource==null)throw new InvalidDataException("Missing emoji artwork.");
                archive=new ZipArchive(resource,ZipArchiveMode.Read);
                foreach(var entry in archive.Entries){
                    string name=Path.GetFileNameWithoutExtension(entry.Name);
                    var sequence=string.Concat(name.Split('-').Select(n=>char.ConvertFromUtf32(int.Parse(n,NumberStyles.HexNumber,CultureInfo.InvariantCulture))));
                    var node=Root;
                    foreach(char c in sequence){
                        if(c=='\uFE0F')continue;
                        if(!node.Next.TryGetValue(c,out var child))node.Next.Add(c,child=new Node());
                        node=child;
                    }
                    node.Image=entry;
                }
            }
            internal BitmapSource Load(ZipArchiveEntry entry){
                if(Decoded.TryGetValue(entry.Name,out var cached))return cached;
                var bitmap=new BitmapImage();
                using(var compressed=entry.Open())using(var pixels=new MemoryStream()){
                    compressed.CopyTo(pixels);pixels.Position=0;
                    bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=pixels;bitmap.EndInit();bitmap.Freeze();
                }
                if(Order.Count>=160)Decoded.Remove(Order.Dequeue());
                Decoded.Add(entry.Name,bitmap);Order.Enqueue(entry.Name);return bitmap;
            }
        }
        static readonly Lazy<Library> Art=new Lazy<Library>(()=>new Library());

        static ZipArchiveEntry Match(string text,int start,out int length){
            length=0;var node=Art.Value.Root;ZipArchiveEntry image=null;
            for(int i=start;i<text.Length;i++){
                var c=text[i];
                if(c=='\uFE0F'&&i>start){if(image!=null && length==i-start)length++;continue;}
                if(c=='\uFE0E')return null;
                if(!node.Next.TryGetValue(c,out node))break;
                if(node.Image!=null){image=node.Image;length=i-start+1;}
            }
            // Keep copyright and trademark signs in ordinary prose unless explicitly marked as emoji.
            if(length==1&&(text[start]=='\u00A9'||text[start]=='\u00AE'||text[start]=='\u2122'))return null;
            return image;
        }
        static Image ImageFor(string text,ZipArchiveEntry entry,double size){
            var image=new Image{Source=Art.Value.Load(entry),Width=size,Height=size,Stretch=Stretch.Uniform,Tag=text,Focusable=false};
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(image,text);return image;
        }
        internal static UIElement Glyph(string text){
            var icon=Match(text,0,out int count);
            if(icon!=null&&count==text.Length)return ImageFor(text,icon,20);
            return new TextBlock{Text=text,FontFamily=new FontFamily("Segoe UI Emoji"),FontSize=18};
        }
        internal static void Inlines(InlineCollection target,string text){
            if(string.IsNullOrEmpty(text))return;
            int from=0;
            for(int i=0;i<text.Length;){
                var entry=Match(text,i,out int length);
                if(entry==null){i++;continue;}
                if(i>from)target.Add(new Run(text.Substring(from,i-from)));
                string raw=text.Substring(i,length);
                var container=new InlineUIContainer(ImageFor(raw,entry,17)){BaselineAlignment=BaselineAlignment.Center,Tag=raw};
                target.Add(container);from=i+=length;
            }
            if(from<text.Length)target.Add(new Run(text.Substring(from)));
        }
        internal static void PreserveCopy(RichTextBox box){
            DataObject.AddCopyingHandler(box,(sender,args)=>{
                var selection=box.Selection;var end=selection.End;
                var position=selection.Start;var result=new StringBuilder();bool containsEmoji=false;
                while(position!=null&&position.CompareTo(end)<0){
                    var context=position.GetPointerContext(LogicalDirection.Forward);
                    if(context==TextPointerContext.Text){
                        var run=position.GetTextInRun(LogicalDirection.Forward);
                        result.Append(run,0,Math.Min(run.Length,position.GetOffsetToPosition(end)));
                    }else if(context==TextPointerContext.EmbeddedElement&&position.GetAdjacentElement(LogicalDirection.Forward) is Image img&&img.Tag is string original){
                        containsEmoji=true;result.Append(original);
                    }else if(context==TextPointerContext.ElementEnd&&position.Parent is Paragraph){
                        result.AppendLine();
                    }else if(context==TextPointerContext.ElementStart&&position.GetAdjacentElement(LogicalDirection.Forward) is LineBreak){
                        result.AppendLine();
                    }
                    position=position.GetNextContextPosition(LogicalDirection.Forward);
                }
                if(containsEmoji)args.DataObject.SetData(DataFormats.UnicodeText,result.ToString());
            });
        }
    }
}
