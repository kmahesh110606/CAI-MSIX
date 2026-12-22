using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MdBlock=Markdig.Syntax.Block;
using MdSpan=Markdig.Syntax.Inlines.Inline;

namespace CaiDesktop {
    internal static class ChatOutput {
        internal static UIElement Render(string text){
            var document=new FlowDocument{FontFamily=new FontFamily("Segoe UI, Segoe UI Emoji"),Foreground=Desk.Brush("TextPrimary"),FontSize=15,PagePadding=new Thickness(0),TextAlignment=TextAlignment.Left};
            foreach(var block in Markdown.Parse(text??""))AddBlock(document.Blocks,block);
            var view=new RichTextBox{Document=document,IsDocumentEnabled=true,IsReadOnly=true,IsReadOnlyCaretVisible=false,BorderThickness=new Thickness(0),Padding=new Thickness(0),Margin=new Thickness(0,4,0,0),Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,SelectionBrush=Desk.Brush("AccentSelection"),Focusable=true};
            var host=new FrameworkElementFactory(typeof(Decorator));host.Name="PART_ContentHost";view.Template=new ControlTemplate(typeof(RichTextBox)){VisualTree=host};
            ColorEmoji.PreserveCopy(view);return view;
        }
        static void AddBlock(BlockCollection output,MdBlock block){
            if(block is ListBlock items){
                var list=new System.Windows.Documents.List{MarkerStyle=items.IsOrdered?TextMarkerStyle.Decimal:TextMarkerStyle.Disc,Margin=new Thickness(0,3,0,6),Padding=new Thickness(22,0,0,0)};
                if(items.IsOrdered&&int.TryParse(items.OrderedStart,out var start)&&start>0)list.StartIndex=start;
                foreach(var item in items.OfType<ListItemBlock>()){var entry=new ListItem();foreach(var child in item)AddBlock(entry.Blocks,child);list.ListItems.Add(entry);}
                output.Add(list);return;
            }
            if(block is ContainerBlock group){var section=new Section{Padding=new Thickness(block is QuoteBlock?14:0,0,0,0)};foreach(var child in group)AddBlock(section.Blocks,child);output.Add(section);return;}
            var p=new Paragraph{Margin=new Thickness(0,2,0,7)};
            if(block is CodeBlock code){p.FontFamily=new FontFamily("Consolas");p.FontSize=13;p.Padding=new Thickness(11);p.Background=Desk.Brush("Surface");p.Inlines.Add(new Run(code.Lines.ToString().TrimEnd()));}
            else if(block is LeafBlock leaf&&leaf.Inline!=null){
                if(block is HeadingBlock title){p.FontFamily=new FontFamily("Georgia");p.FontSize=title.Level<=2?30:23;p.FontWeight=FontWeights.SemiBold;if(title.Level==3){p.FontStyle=FontStyles.Italic;p.Foreground=Desk.Brush("TextAccent");}}
                AddInline(p.Inlines,leaf.Inline);
            }else if(block is ThematicBreakBlock){p.Inlines.Add(new Run("────────"){Foreground=Desk.Brush("BorderStrong")});}
            else return;
            output.Add(p);
        }
        static void AddInline(InlineCollection output,ContainerInline parent){
            foreach(MdSpan child in parent){
                if(child is LiteralInline literal)ColorEmoji.Inlines(output,literal.Content.ToString());
                else if(child is LineBreakInline br){if(br.IsHard)output.Add(new LineBreak());else output.Add(new Run(" "));}
                else if(child is CodeInline code)output.Add(new Run(code.Content){FontFamily=new FontFamily("Consolas"),Background=Desk.Brush("SurfaceRaised")});
                else if(child is LinkInline link&&Uri.TryCreate(link.Url,UriKind.Absolute,out var uri)&&(uri.Scheme=="https"||uri.Scheme=="http")){
                    var hot=new Hyperlink{Foreground=Desk.Brush("TextAccent"),ToolTip=uri.AbsoluteUri};AddInline(hot.Inlines,link);hot.Click+=(s,e)=>Device.Launch(uri.AbsoluteUri);output.Add(hot);
                }else if(child is ContainerInline nested){
                    Span span=new Span();if(child is EmphasisInline emph){if(emph.DelimiterCount>=2)span.FontWeight=FontWeights.Bold;if(emph.DelimiterCount%2==1)span.FontStyle=FontStyles.Italic;}
                    AddInline(span.Inlines,nested);output.Add(span);
                }
            }
        }
    }
}
