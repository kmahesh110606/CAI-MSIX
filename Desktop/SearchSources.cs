using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;

namespace CaiDesktop {
    public partial class Desk {
        static string Plain(string s,int length=210){
            var value=Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(s??"","<[^>]*>"," ")),@"\s+"," ").Trim();
            return value.Substring(0,Math.Min(length,value.Length));
        }
        static async Task<string> SearchText(string uri){
            using(var req=new HttpRequestMessage(HttpMethod.Get,uri)){
                req.Headers.UserAgent.ParseAdd("CAIDesktop/1.0");using(var res=await WebClient.SendAsync(req)){res.EnsureSuccessStatusCode();return await res.Content.ReadAsStringAsync();}
            }
        }
        static JObject Source(string title,string url,string text)=>new JObject{["kind"]="web",["name"]=Plain(title,140),["path"]=url,["excerpt"]=Plain(text)};
        static async Task<JArray> TextHits(string engine,string query){
            var hits=new JArray();string q=Uri.EscapeDataString(query);
            try{
                if(engine=="Wikipedia"){
                    var data=JObject.Parse(await SearchText("https://en.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=5&srsearch="+q));
                    foreach(var item in data.SelectTokens("query.search[*]"))hits.Add(Source((string)item["title"],"https://en.wikipedia.org/?curid="+(long)item["pageid"],(string)item["snippet"]));
                }else if(engine=="DuckDuckGo"){
                    var data=JObject.Parse(await SearchText("https://api.duckduckgo.com/?format=json&no_html=1&q="+q));
                    if(!string.IsNullOrWhiteSpace((string)data["AbstractURL"]))hits.Add(Source((string)data["Heading"],(string)data["AbstractURL"],(string)data["AbstractText"]));
                    foreach(var item in data.SelectTokens("RelatedTopics..FirstURL").Take(5)){
                        var topic=item.Parent.Parent;var description=(string)topic["Text"];hits.Add(Source((description??"Related result").Split(new[]{" - "},StringSplitOptions.None)[0],(string)item,description));
                    }
                }else{
                    var doc=XDocument.Parse(await SearchText("https://www.bing.com/search?format=rss&q="+q));
                    foreach(var item in doc.Descendants("item").Take(5))hits.Add(Source((string)item.Element("title"),(string)item.Element("link"),(string)item.Element("description")));
                }
            }catch(Exception ex)when(ex is HttpRequestException||ex is TaskCanceledException||ex is System.Xml.XmlException||ex is Newtonsoft.Json.JsonException){}
            return hits;
        }
        static async Task<JArray> NewsHits(string query,bool google){
            var hits=new JArray();
            string encoded=Uri.EscapeDataString(query);
            try{
                string endpoint=google?"https://news.google.com/rss/search?hl=en-US&gl=US&ceid=US:en&q="+encoded
                    :"https://www.bing.com/news/search?format=rss&q="+encoded;
                var feed=XDocument.Parse(await SearchText(endpoint));
                foreach(var item in feed.Descendants("item").Take(16)){
                    var title=(string)item.Element("title");
                    var publisher=(string)item.Element("source");
                    var published=(string)item.Element("pubDate");
                    var excerpt=Plain((string)item.Element("description"));
                    if(google&&string.IsNullOrEmpty(publisher))publisher="Google News";
                    var text=string.Join(" · ",new[]{publisher,published,excerpt}.Where(part=>!string.IsNullOrWhiteSpace(part)));
                    var hit=Source(title,(string)item.Element("link"),text);
                    if(DateTimeOffset.TryParse(published,out var time))hit["date"]=time;
                    hits.Add(hit);
                }
            }catch(Exception ex) when(ex is HttpRequestException||ex is TaskCanceledException||ex is System.Xml.XmlException){}
            return hits;
        }
        static bool WikimediaPreview(Uri uri)=>uri.Scheme=="https"&&(uri.Host=="upload.wikimedia.org"||uri.Host=="thumb.wikimedia.org");
        static async Task<JArray> ImageHits(string query){
            var hits=new JArray();
            try{
                var data=JObject.Parse(await SearchText("https://commons.wikimedia.org/w/api.php?action=query&format=json&generator=search&gsrnamespace=6&gsrlimit=4&gsrsearch="+Uri.EscapeDataString(query+" filetype:bitmap")+"&prop=imageinfo&iiprop=url%7Cextmetadata&iiurlwidth=330&iiextmetadatafilter=Artist%7CLicenseShortName%7CLicenseUrl"));
                foreach(var page in data.SelectTokens("query.pages.*")){
                    var info=page.SelectToken("imageinfo[0]");if(info==null||!Uri.TryCreate((string)info["thumburl"],UriKind.Absolute,out var preview)||preview.Scheme!="https"||!WikimediaPreview(preview))continue;
                    var name=(string)page["title"]??"";var credit=Plain((string)info.SelectToken("extmetadata.Artist.value"),140);
                    hits.Add(new JObject{["kind"]="image",["name"]=Path.GetFileNameWithoutExtension(name.Replace("File:","")),["path"]=(string)info["descriptionurl"],["thumbnail"]=preview.AbsoluteUri,["credit"]=credit,["license"]=(string)info.SelectToken("extmetadata.LicenseShortName.value")});
                }
            }catch(Exception ex)when(ex is HttpRequestException||ex is TaskCanceledException||ex is Newtonsoft.Json.JsonException){}
            return hits;
        }
        static async Task LoadPreview(Image image,Uri uri){
            try{
                using(var req=new HttpRequestMessage(HttpMethod.Get,uri)){
                    req.Headers.UserAgent.ParseAdd("CAIDesktop/1.0");using(var res=await WebClient.SendAsync(req,HttpCompletionOption.ResponseHeadersRead)){
                        res.EnsureSuccessStatusCode();await res.Content.LoadIntoBufferAsync(3*1024*1024);
                        using(var data=await res.Content.ReadAsStreamAsync()){var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.DecodePixelWidth=330;bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=data;bitmap.EndInit();bitmap.Freeze();image.Source=bitmap;}
                    }
                }
            }catch(Exception){image.Visibility=Visibility.Collapsed;}
        }
        void PictureCard(WrapPanel gallery,JToken item){
            if(!Uri.TryCreate((string)item["path"],UriKind.Absolute,out var pageUri)||pageUri.Scheme!="https"||pageUri.Host!="commons.wikimedia.org")return;
            var stack=new StackPanel{Width=166};var image=new Image{Height=94,Stretch=Stretch.UniformToFill,ToolTip=(string)item["name"]};stack.Children.Add(image);
            if(state.AllowWeb&&Uri.TryCreate((string)item["thumbnail"],UriKind.Absolute,out var uri)&&WikimediaPreview(uri))_=LoadPreview(image,uri);else image.Visibility=Visibility.Collapsed;
            stack.Children.Add(new TextBlock{Text=(string)item["name"],FontFamily=new FontFamily("Georgia"),FontSize=14,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap});
            stack.Children.Add(new TextBlock{Text=string.Join(" · ",new[]{(string)item["credit"],(string)item["license"]}.Where(v=>!string.IsNullOrEmpty(v))),Foreground=Brush("TextMuted"),FontSize=10,TextWrapping=TextWrapping.Wrap,MaxHeight=32});
            var button=new Button{Content=stack,Padding=new Thickness(4),Margin=new Thickness(2),ToolTip=pageUri.AbsoluteUri};button.Click+=(s,e)=>Device.Launch(pageUri.AbsoluteUri);gallery.Children.Add(button);
        }
        async Task WebResults(string query,bool imagesOnly=false){
            if(!state.AllowWeb){Note("CAI","Enable web search in Settings › Chat and history.");return;}
            string engine=state.WebEngine??"Bing",q=Uri.EscapeDataString(query);
            string url=engine=="Wikipedia"?"https://en.wikipedia.org/w/index.php?search="+q:engine=="DuckDuckGo"?"https://duckduckgo.com/?q="+q:"https://www.bing.com/search?q="+q;
            var words=imagesOnly?Task.FromResult(new JArray()):TextHits(engine,query);var pictures=ImageHits(query);await Task.WhenAll(words,pictures);
            var results=await words;foreach(var image in await pictures)results.Add(image);
            bool any=results.Count!=0;
            results.Add(Source("Open search in "+engine,url,query));
            Note("CAI","# "+query+"\n*"+(imagesOnly?"Image search · Wikimedia Commons":engine+" · Web search")+"*"+(any?"":"\n\nInline results are unavailable."),results);
        }
    }
}
