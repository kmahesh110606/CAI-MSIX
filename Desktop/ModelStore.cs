using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace CaiDesktop {
    public partial class Desk {
        sealed class StoreEntry {
            public string Id, Title, Publisher, Symbol, Description, Size, Url;
            public int Ram;
            public bool Cloud;
            public StoreEntry(string id,string title,string publisher,string symbol,string description,string size,int ram,string url,bool cloud=false) {
                Id=id;Title=title;Publisher=publisher;Symbol=symbol;Description=description;Size=size;Ram=ram;Url=url;Cloud=cloud;
            }
        }

        static readonly StoreEntry[] ModelShelf={
            // DeepSeek quantized reasoning models
            new StoreEntry("deepseek-r1:1.5b","DeepSeek R1 1.5B","DeepSeek","D","Reasoning model designed for math, code, and structured problem-solving on low-memory devices.","1.1 GB",4,"https://ollama.com/library/deepseek-r1:1.5b"),
            new StoreEntry("deepseek-r1:7b","DeepSeek R1 7B","DeepSeek","D","Higher-capacity reasoning and chain-of-thought model for complex coding and in-depth analysis.","4.7 GB",16,"https://ollama.com/library/deepseek-r1:7b"),

            // Kimi / Qwen models
            new StoreEntry("qwen2.5:1.5b","Qwen 2.5 1.5B","Alibaba Cloud / Moonshot","Q","Multilingual lightweight model optimized for fast responses, knowledge queries, and low memory systems.","986 MB",4,"https://ollama.com/library/qwen2.5:1.5b"),
            new StoreEntry("qwen2.5-coder:1.5b","Qwen 2.5 Coder 1.5B","Qwen","Q","A compact model for code, debugging, and explanations.","986 MB",4,"https://ollama.com/library/qwen2.5-coder:1.5b"),
            new StoreEntry("qwen2.5:3b","Qwen 2.5 3B","Alibaba Cloud / Moonshot","Q","Strong conversational and instruction-following capability balanced for everyday productivity.","1.9 GB",6,"https://ollama.com/library/qwen2.5:3b"),
            new StoreEntry("qwen3:4b-instruct","Qwen3 4B Instruct","Qwen Team","Q","Follow detailed instructions, draft code and work through questions about your workspace.","2.5 GB",12,"https://ollama.com/library/qwen3:4b-instruct"),

            // Lambda / Hermes models
            new StoreEntry("hermes3:3b","Hermes 3 3B","Nous Research / Lambda","H","Fine-tuned for steering, agentic function calling, creative writing, and role-playing scenarios.","2.1 GB",6,"https://ollama.com/library/hermes3:3b"),

            // Open GPT alternatives
            new StoreEntry("llama3.2:1b","Llama 3.2 1B","Meta","L","Ultra-compact open GPT alternative fine-tuned for edge devices, summarizing, and rapid tool use.","1.3 GB",4,"https://ollama.com/library/llama3.2:1b"),
            new StoreEntry("llama3.2:3b","Llama 3.2 3B","Meta","L","Open GPT alternative with multilingual text generation, document understanding, and rewriting.","2.0 GB",6,"https://ollama.com/library/llama3.2:3b"),
            new StoreEntry("phi3:mini","Phi-3 Mini 3.8B","Microsoft","P","Highly capable small language model with state-of-the-art reasoning on math and science benchmarks.","2.2 GB",8,"https://ollama.com/library/phi3"),
            new StoreEntry("mistral:7b","Mistral 7B","Mistral AI","M","General-purpose 7B foundation model offering balanced speed and quality across open-ended tasks.","4.1 GB",16,"https://ollama.com/library/mistral:7b"),

            // Google Gemma series
            new StoreEntry("gemma3:270m","Gemma 3 270M","Google DeepMind","G","Rewrite a short passage or classify text with a compact local model.","292 MB",4,"https://ollama.com/library/gemma3:270m"),
            new StoreEntry("gemma3:1b","Gemma 3 1B","Google DeepMind","G","Handle everyday conversation, text summaries and lightweight desktop requests.","806 MB",8,"https://ollama.com/library/gemma3:1b"),
            new StoreEntry("gemma3:4b","Gemma 3 4B","Google DeepMind","G","Explore longer writing and coding tasks. CAI uses the model’s text interface.","3.4 GB",16,"https://ollama.com/library/gemma3:4b"),

            // Cloud providers
            new StoreEntry("OpenAI","OpenAI","OpenAI","O","Use an OpenAI API key and a chat model ID available to your account.",null,0,"https://platform.openai.com/api-keys",true),
            new StoreEntry("Gemini","Gemini","Google","G","Connect a Google AI Studio key and choose a Gemini model for conversations.",null,0,"https://aistudio.google.com/apikey",true),
            new StoreEntry("Claude","Claude","Anthropic","C","Connect your Anthropic API key and a Claude model ID for writing and code.",null,0,"https://console.anthropic.com/settings/keys",true)
        };
        string storeTab="",storeNotice="",transferStatus="",removingModel;
        StoreEntry transfer;
        CancellationTokenSource transferRequest;
        bool pauseRequested,cancelRequested;
        long layerBytes,layerTotal;
        double transferSpeedMb;
        string transferEtaStr="";
        ProgressBar transferBar;
        TextBlock transferCaption;

        static TextBlock StoreText(string value,double size,string color) => new TextBlock {
            Text=value,FontSize=size,Foreground=Brush(color),TextWrapping=TextWrapping.Wrap
        };

        static StoreEntry LocalEntry(string id) => ModelShelf.FirstOrDefault(m=>m.Id==id) ??
            new StoreEntry(id,id,"Local Ollama model","M","Installed in your runtime and available in the chat model selector.",null,0,null);

        FrameworkElement CapItem(string iconName,string text){
            var sp=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,2,18,4)};
            var icon=FluentIcons.Create(iconName,13,Brush("TextMuted"));
            icon.VerticalAlignment=VerticalAlignment.Center;
            icon.Margin=new Thickness(0,0,6,0);
            sp.Children.Add(icon);
            var tb=StoreText(text,12,"#BCB8C2");
            tb.VerticalAlignment=VerticalAlignment.Center;
            sp.Children.Add(tb);
            return sp;
        }

        void RenderModelStore(){
            Page("Models");SettingsFields.Children.Clear();
            if(storeTab=="")Heading("Models",36);
            else Breadcrumb("Models",storeTab,()=>{storeTab="";RenderModelStore();});
            // Query host capabilities via SystemProfiler (TotalPhysicalMemory)
            var caps=SystemProfiler.Profile();
            var banner=new Border{
                Background=Brush("Surface"),
                BorderBrush=Brush("SurfaceRaised"),
                BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(10),
                Padding=new Thickness(14,10,14,10),
                Margin=new Thickness(0,6,0,16)
            };
            var bannerStack=new StackPanel();
            var headerRow=new DockPanel{LastChildFill=false,Margin=new Thickness(0,0,0,8)};
            var title=StoreText("Host System Capabilities",13,"#E8E4EB");
            title.FontWeight=FontWeights.SemiBold;
            DockPanel.SetDock(title,Dock.Left);
            headerRow.Children.Add(title);

            if(caps.IsLowMemoryDevice){
                var optBadge=new Border{
                    Background=Brush("SurfaceTint"),
                    BorderBrush=Brush("#F2C811"),
                    BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(5),
                    Padding=new Thickness(7,2,7,2)
                };
                var optText=new TextBlock{
                    Text="8GB memory optimization active",
                    FontSize=11,
                    FontWeight=FontWeights.SemiBold,
                    Foreground=Brush("#F2C811")
                };
                optBadge.Child=optText;
                DockPanel.SetDock(optBadge,Dock.Right);
                headerRow.Children.Add(optBadge);
            }
            bannerStack.Children.Add(headerRow);

            var detailsWrap=new WrapPanel();
            detailsWrap.Children.Add(CapItem("Cpu",$"{caps.CpuName} ({caps.CpuLogicalCores} cores)"));
            detailsWrap.Children.Add(CapItem("Chip",$"{caps.AvailableRamGb:F1} GB free / {caps.TotalRamGb:F1} GB total RAM"));
            detailsWrap.Children.Add(CapItem("Laptop",caps.GpuVramGb>0?$"{caps.GpuName} ({caps.GpuVramGb:F1} GB VRAM)":caps.GpuName));
            detailsWrap.Children.Add(CapItem("Folder",$"{caps.DiskFreeGb:F1} GB free / {caps.DiskTotalGb:F1} GB disk"));
            bannerStack.Children.Add(detailsWrap);
            banner.Child=bannerStack;
            SettingsFields.Children.Add(banner);

            if(storeTab!="Cloud"&&!pulling&&LocalRuntime.EndpointFor(LocalRuntime.DefaultModel)==null){
                Setting("Offline AI", "Set up CAI’s local runtime and Gemma 3 1B. Setup downloads files once so you can chat without a server or internet connection.",
                    "Set up offline AI",()=>_ = DownloadModel(LocalEntry(LocalRuntime.DefaultModel)));
            }
            if(transfer!=null)RenderTransfer();
            if(storeNotice!="")Line(storeNotice);
            if(storeTab==""){
                StoreSection("Installed","Folder","Choose a local model or free up space.",Network.Installed.Length);
                StoreSection("Available","Download","Find a model that fits this PC.",ModelShelf.Count(m=>!m.Cloud&&!Network.Installed.Contains(m.Id)));
                StoreSection("Cloud","Cloud","Manage API keys and provider models.",ModelShelf.Count(m=>m.Cloud));
                return;
            }
            IEnumerable<StoreEntry> entries;
            if(storeTab=="Installed")entries=Network.Installed.Select(LocalEntry);
            else if(storeTab=="Available")entries=ModelShelf.Where(m=>!m.Cloud&&!Network.Installed.Contains(m.Id));
            else entries=ModelShelf.Where(m=>m.Cloud);
            var shelf=new UniformGrid{Columns=1,Margin=new Thickness(0,0,-8,0)};
            shelf.SizeChanged+=(s,e)=>{int columns=shelf.ActualWidth>=1040?3:shelf.ActualWidth>=650?2:1;if(shelf.Columns!=columns)shelf.Columns=columns;};
            SettingsFields.Children.Add(shelf);
            foreach(var entry in entries)shelf.Children.Add(ModelCard(entry,caps));
            if(shelf.Children.Count==0){
                Line(storeTab=="Installed"?"Your local runtime has no installed models.":"All catalog models are installed on this PC.");
                if(storeTab=="Installed")Link("Browse available models",()=>{storeTab="Available";RenderModelStore();});
            }
        }

        void StoreSection(string name,string glyph,string description,int count){
            var row=new DockPanel{LastChildFill=true};
            var icon=FluentIcons.Create(glyph,22,Brush("TextSecondary"));
            icon.VerticalAlignment=VerticalAlignment.Center;icon.Margin=new Thickness(0,0,17,0);row.Children.Add(icon);
            var next=FluentIcons.Create("ChevronRight",14,Brush("TextSecondary"));
            next.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(next,Dock.Right);row.Children.Add(next);
            var copy=new StackPanel();copy.Children.Add(StoreText(name+"   ·   "+count,16,"#F7F4F6"));copy.Children.Add(StoreText(description,12,"#BCB8BF"));row.Children.Add(copy);
            var button=new Button{Content=row,Background=Brush("Surface"),Margin=new Thickness(0,0,0,5),Padding=new Thickness(18,13,18,13),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(button,name+" models");button.Click+=(s,e)=>{storeTab=name;RenderModelStore();};SettingsFields.Children.Add(button);
        }
        void RenderTransfer(){
            var panel=new StackPanel{Margin=new Thickness(0,0,0,14)};
            panel.Children.Add(StoreText(transfer.Title,19,"#F0ECF0"));
            transferCaption=StoreText("",12,"#CCC4CA");panel.Children.Add(transferCaption);
            transferBar=new ProgressBar{Minimum=0,Maximum=100,Height=5,Margin=new Thickness(0,8,0,5),Background=Brush("SurfaceRaised"),Foreground=Brush("TextAccent"),BorderThickness=new Thickness(0)};
            panel.Children.Add(transferBar);UpdateTransfer();
            var controls=new WrapPanel();panel.Children.Add(controls);
            var pause=new Button{Content=pulling?"Pause":"Resume",IsEnabled=!pauseRequested&&!cancelRequested||!pulling};
            AutomationProperties.SetName(pause,(pulling?"Pause ":"Resume ")+transfer.Title);
            pause.Click+=async(s,e)=>{
                if(!pulling){await DownloadModel(transfer);return;}
                pauseRequested=true;StopTransferRequest();
            };
            var cancel=new Button{Content="Cancel",IsEnabled=!cancelRequested};AutomationProperties.SetName(cancel,"Cancel download");
            cancel.Click+=(s,e)=>{
                if(pulling){pauseRequested=false;cancelRequested=true;StopTransferRequest();}
                else{transfer=null;storeNotice="Download cancelled.";RenderModelStore();}
            };
            controls.Children.Add(pause);controls.Children.Add(cancel);SettingsFields.Children.Add(panel);
        }
        void StopTransferRequest(){
            transferRequest?.Cancel();
            if(page=="Models")RenderModelStore();
        }
        void UpdateTransfer(){
            if(page!="Models"||transferBar==null||transferCaption==null)return;
            double percent=layerTotal>0?Math.Min(100,100d*layerBytes/layerTotal):0;
            transferBar.IsIndeterminate=pulling&&layerTotal==0&&!pauseRequested&&!cancelRequested;transferBar.Value=percent;
            string phase=cancelRequested?"Cancelling…":pauseRequested&&pulling?"Pausing…":!pulling?"Paused":layerTotal>0&&!transferStatus.StartsWith("Downloading local runtime",StringComparison.Ordinal)?"Downloading model layer":transferStatus;
            if(layerTotal>0){
                double doneMB=layerBytes/1048576d;
                double totalMB=layerTotal/1048576d;
                string speedText=transferSpeedMb>0?$"{transferSpeedMb:F1} MB/s":"0.0 MB/s";
                string etaText=string.IsNullOrEmpty(transferEtaStr)?"0s":transferEtaStr;
                transferCaption.Text=$"{phase} · {percent:F0}% · {doneMB:F1} / {totalMB:F1} MB · {speedText} · ETA {etaText}";
            }else{
                transferCaption.Text=phase;
            }
        }
        async Task DownloadModel(StoreEntry entry){
            if(pulling||entry==null)return;
            if(transfer==null||transfer.Id!=entry.Id){layerBytes=0;layerTotal=0;transferSpeedMb=0;transferEtaStr="";}
            transfer=entry;pauseRequested=cancelRequested=false;pulling=true;storeNotice="";transferStatus="Connecting…";
            using(var request=new CancellationTokenSource()){
                transferRequest=request;RenderModelStore();
                try{
                    await Network.Pull(entry.Id,(phase,done,total,speedMb,etaStr)=>{
                        transferStatus=phase;layerBytes=done;layerTotal=total;transferSpeedMb=speedMb;transferEtaStr=etaStr;UpdateTransfer();
                    },request.Token);
                    await Network.RefreshModels();transfer=null;storeNotice=entry.Title+" installed.";
                }catch(Exception) when(request.IsCancellationRequested){
                    if(cancelRequested){transfer=null;storeNotice="Download cancelled.";}
                }catch(Exception ex){storeNotice=ex.GetBaseException().Message;}
                finally{transferRequest=null;pulling=false;pauseRequested=cancelRequested=false;if(page=="Models")RenderModelStore();}
            }
        }
        async Task UninstallModel(StoreEntry entry){
            if(removingModel!=null||busy)return;
            if(!CaiDialog.Confirm(this,"Uninstall model","Remove "+entry.Title+" from this PC?","Uninstall","Delete",destructive:true))return;
            removingModel=entry.Id;storeNotice="";RenderModelStore();
            try{
                await Network.DeleteModel(entry.Id);await Network.RefreshModels();
                if(state.Selection==entry.Id)Choose("Auto");
                storeNotice=entry.Title+" uninstalled.";
            }catch(Exception ex){storeNotice=ex.GetBaseException().Message;}
            finally{removingModel=null;if(page=="Models")RenderModelStore();}
        }
        FrameworkElement ModelCard(StoreEntry m, SystemCapabilities caps = null){
            if(caps==null)caps=SystemProfiler.Profile();
            var panel=new Grid();
            panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            panel.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var heading=new DockPanel();
            var sigil=StoreText(m.Symbol,29,"#EDE8EE");sigil.FontFamily=new FontFamily("Georgia");sigil.FontStyle=FontStyles.Italic;
            sigil.HorizontalAlignment=HorizontalAlignment.Center;sigil.VerticalAlignment=VerticalAlignment.Center;
            var emblem=new Border{Child=sigil,CornerRadius=new CornerRadius(13),Width=45,Height=45,Background=Brush("SurfaceRaised"),Margin=new Thickness(0,0,12,0)};
            heading.Children.Add(emblem);
            var title=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            var publisher=StoreText(m.Publisher,11,"#C4ACB5");title.Children.Add(publisher);
            var model=StoreText(m.Title,23,"#FAF7F9");model.FontFamily=new FontFamily("Georgia");title.Children.Add(model);
            heading.Children.Add(title);panel.Children.Add(heading);
            var desc=StoreText(m.Description,13,"#C4C0C7");desc.Margin=new Thickness(0,13,0,13);desc.LineHeight=20;
            Grid.SetRow(desc,1);panel.Children.Add(desc);

            var metaStack=new StackPanel();
            string spec=m.Cloud?"Internet connection  ·  Provider API key":m.Ram>0?$"{m.Size} download  ·  {m.Ram} GB RAM suggested":"Local runtime";
            var meta=StoreText(spec,12,"#C5BFC8");
            metaStack.Children.Add(meta);

            if(!m.Cloud && m.Ram>0){
                var eval=SystemProfiler.Evaluate(m.Ram, caps);
                var badgePanel=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,6,0,0)};
                string badgeBg=eval.hexColor=="#107C41"?"#1B3B2B":eval.hexColor=="#F2C811"?"#3A3318":"#3D1C1C";
                var badgePill=new Border{
                    Background=Brush(badgeBg),
                    BorderBrush=Brush(eval.hexColor),
                    BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(5),
                    Padding=new Thickness(7,2,7,2),
                    Margin=new Thickness(0,0,8,0),
                    VerticalAlignment=VerticalAlignment.Center
                };
                var badgeText=new TextBlock{
                    Text=$"{eval.tier} · {eval.speed}",
                    FontSize=11,
                    FontWeight=FontWeights.SemiBold,
                    Foreground=Brush(eval.hexColor),
                    VerticalAlignment=VerticalAlignment.Center
                };
                badgePill.Child=badgeText;
                badgePanel.Children.Add(badgePill);

                var badgeDesc=StoreText(eval.badge,11,"#AFAAB5");
                badgeDesc.VerticalAlignment=VerticalAlignment.Center;
                badgePanel.Children.Add(badgeDesc);

                metaStack.Children.Add(badgePanel);
            }
            Grid.SetRow(metaStack,2);panel.Children.Add(metaStack);

            bool installed=Network.Installed.Contains(m.Id),selected=state.Selection==m.Id;
            var actions=new WrapPanel{Margin=new Thickness(0,14,0,0)};Grid.SetRow(actions,3);panel.Children.Add(actions);
            string verb=m.Cloud?"Configure":installed?(selected?"Selected":"Use in chat"):"Get model";
            var action=new Button{Content=verb,Background=Brush("SurfaceRaised"),FontWeight=FontWeights.SemiBold,
                Padding=new Thickness(13,7,13,7),Margin=new Thickness(0,0,6,3),IsEnabled=m.Cloud||installed&&!selected&&removingModel!=m.Id||!installed&&transfer==null};
            AutomationProperties.SetName(action,verb+" "+m.Title);actions.Children.Add(action);
            action.Click+=async(s,e)=>{
                if(m.Cloud){ConfigureStoreProvider(m.Id);RenderModelStore();return;}
                if(installed){Choose(m.Id);storeNotice=m.Title+" selected for chat.";RenderModelStore();return;}
                await DownloadModel(m);
            };
            if(installed){
                string label=removingModel==m.Id?"Removing…":"Uninstall";
                var remove=new Button{Content=FluentIcons.Labeled("Delete",label),IsEnabled=removingModel==null&&!busy};
                AutomationProperties.SetName(remove,label+" "+m.Title);
                AutomationProperties.SetName(remove,"Uninstall "+m.Title);remove.Click+=async(s,e)=>await UninstallModel(m);actions.Children.Add(remove);
            }
            if(m.Url!=null){
                var detailsContent=new StackPanel{Orientation=Orientation.Horizontal};
                detailsContent.Children.Add(new TextBlock{Text=m.Cloud?"Get API key":"Model card",Foreground=Brush("TextSecondary"),VerticalAlignment=VerticalAlignment.Center});
                var ext=FluentIcons.Create("OpenInNew",11,Brush("TextSecondary"));
                ext.Margin=new Thickness(5,0,0,0);ext.VerticalAlignment=VerticalAlignment.Center;
                detailsContent.Children.Add(ext);
                var details=new Button{Content=detailsContent,Foreground=Brush("TextSecondary"),Padding=new Thickness(7),Margin=new Thickness(0,0,0,3)};
                AutomationProperties.SetName(details,(m.Cloud?"Get API key for ":"Model card for ")+m.Title);
                details.Click+=(s,e)=>Device.Launch(m.Url);actions.Children.Add(details);
            }
            var layers=new Grid{Background=Brushes.Transparent};
            layers.Children.Add(new RevealLight());
            panel.Margin=new Thickness(19,18,19,15);
            layers.Children.Add(panel);
            return new Border{Child=layers,Margin=new Thickness(0,0,8,9),
                CornerRadius=new CornerRadius(16),Background=Brush("Surface")};
        }
    }
}
