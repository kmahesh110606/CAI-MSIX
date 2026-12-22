using System;
using System.Windows.Media;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;

namespace CaiDesktop
{
    internal sealed class Preferences : Window
    {
        readonly State state;
        readonly StackPanel fields=new StackPanel{Margin=new Thickness(24)};
        readonly TextBlock status=new TextBlock{Margin=new Thickness(0,12,0,0),TextWrapping=TextWrapping.Wrap};
        string verifier;
        public Preferences(Window owner,State current,bool account,string initialProvider=null){
            Owner=owner;state=current;Width=425;Height=475;Title=account?"CAI Account":"CAI Connectors";
            WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=Desk.Brush("Surface");Foreground=Desk.Brush("TextPrimary");
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResizeWithGrip;Background=Desk.Brush("WindowSurface");
            var shell=new DockPanel();var header=new DockPanel{Background=Desk.Brush("SurfaceSunken"),LastChildFill=false};
            header.MouseLeftButtonDown+=(s,e)=>{if(e.ButtonState==System.Windows.Input.MouseButtonState.Pressed)DragMove();};
            header.Children.Add(new BrandMark{Width=56,Height=40,Margin=new Thickness(12,4,0,4)});
            var close=new Button{Content=FluentIcons.Create("Dismiss",12,Desk.Brush("IconNeutral")),ToolTip="Close"};close.Click+=(s,e)=>Close();DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
            DockPanel.SetDock(header,Dock.Top);shell.Children.Add(header);shell.Children.Add(new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});Content=shell;
            if(account)Account();else Connectors(initialProvider);
        }
        void Heading(string title){
            fields.Children.Clear();
            fields.Children.Add(new TextBlock{Text=title,Foreground=Desk.Brush("TextAccent"),FontStyle=FontStyles.Italic,FontSize=32,FontFamily=new System.Windows.Media.FontFamily("Georgia"),FontWeight=FontWeights.Normal,Margin=new Thickness(0,0,0,12)});
        }
        void Label(string value)=>fields.Children.Add(new TextBlock{Text=value,Margin=new Thickness(0,9,0,5),TextWrapping=TextWrapping.Wrap});
        Button Action(string label,Func<Task> click){
            var button=new Button{Content=label,Margin=new Thickness(0,8,0,0)};
            button.Click+=async(s,e)=>{fields.IsEnabled=false;try{await click();}catch(Exception ex){status.Text=ex.GetBaseException().Message;}finally{fields.IsEnabled=true;}};
            fields.Children.Add(button);return button;
        }
        void Connectors(string initialProvider=null){
            Heading("Connectors");Label("Chat provider");
            var choice=new Button{Content=Desk.DropLabel(initialProvider??state.Provider),HorizontalContentAlignment=HorizontalAlignment.Left};string chosen=initialProvider??state.Provider;fields.Children.Add(choice);
            Label("Model");var model=new TextBox();InputHints.SetPlaceholder(model,"Enter a model ID");fields.Children.Add(model);
            Label("API key");var secret=new PasswordBox{Padding=new Thickness(10,8,10,8)};
            InputHints.SetPlaceholder(secret,"Enter your API key");secret.PasswordChanged+=(s,e)=>{using(var password=secret.SecurePassword)InputHints.SetHasInput(secret,password.Length>0);};fields.Children.Add(secret);
            void Select(){
                var name=chosen;bool cloud=name!="Local";
                model.IsEnabled=secret.IsEnabled=cloud;
                model.Text=name=="Claude"?state.ClaudeModel:name=="Gemini"?state.GeminiModel:name=="OpenAI"?state.OpenAIModel:"CAI offline commands";
                secret.Password=name=="Claude"?state.ClaudeKey:name=="Gemini"?state.GeminiKey:name=="OpenAI"?state.OpenAIKey:"";
            }
            choice.Click+=(s,e)=>{
                var menu=new ContextMenu();
                foreach(var provider in new[]{"Local","OpenAI","Gemini","Claude"}){
                    var item=new MenuItem{Header=provider,IsChecked=provider==chosen};item.Click+=(a,b)=>{chosen=provider;choice.Content=Desk.DropLabel(provider);Select();};menu.Items.Add(item);
                }
                menu.PlacementTarget=choice;menu.IsOpen=true;
            };Select();
            Label("Device commands run locally. General chat goes to the provider you select.");
            Action("Save connector",()=>{
                var name=chosen;
                if(name!="Local"&&(string.IsNullOrWhiteSpace(secret.Password)||string.IsNullOrWhiteSpace(model.Text)))throw new InvalidOperationException("Enter a model ID and API key.");
                state.Provider=name;state.Selection=name=="Local"?"CAI AI":name;
                if(name=="Claude"){state.ClaudeKey=secret.Password.Trim();state.ClaudeModel=model.Text.Trim();}
                if(name=="Gemini"){state.GeminiKey=secret.Password.Trim();state.GeminiModel=model.Text.Trim();}
                if(name=="OpenAI"){state.OpenAIKey=secret.Password.Trim();state.OpenAIModel=model.Text.Trim();}
                state.Save();Close();return Task.CompletedTask;
            });
            fields.Children.Add(status);
        }
        static string Hex(byte[] bytes)=>BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
        void Account(){
            Heading("CAI account");
            if(!HostedService.HasSession(state)){
                Label("CAI server HTTPS address");
                var address=new TextBox{Text=HostedService.Origin?.AbsoluteUri??""};fields.Children.Add(address);
                Action("Save server address",()=>{
                    var origin=HostedService.ParseOrigin(address.Text);
                    if(origin==null)throw new InvalidOperationException("Enter the public HTTPS address of your CAI server.");
                    state.HostedOrigin=origin.AbsoluteUri;HostedService.Configure(state);state.Save();verifier=null;Account();return Task.CompletedTask;
                });
            }
            if(HostedService.Origin==null){
                Label("Add your hosted address when the server is ready. Local chat and device actions are available now.");
            }else if(HostedService.HasSession(state)){
                Label(state.Email);
                Action("Manage linked accounts and sessions",()=>{Device.Launch(HostedService.Url("/accounts/sessions/"));return Task.CompletedTask;});
                Label("Account conversations sync in History when sync is enabled in Settings.");
                Action("Sign out of desktop",async()=>{
                    await HostedService.Disconnect(state);Close();
                });
            }else{
                Label("Sign in at "+HostedService.Origin.Authority+" with email or a linked Google account. Enter the pairing code here to connect this PC.");
                Action("Sign in or create account",()=>{
                    var nonce=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(nonce);verifier=Hex(nonce);
                    using(var sha=SHA256.Create())Device.Launch(HostedService.Url("/api/auth/desktop/approve/?challenge="+Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(verifier)))));
                    status.Text="Waiting for your browser pairing code.";return Task.CompletedTask;
                });
                Label("Desktop pairing code");var code=new TextBox();InputHints.SetPlaceholder(code,"Paste the pairing code");fields.Children.Add(code);
                Action("Connect account",async()=>{
                    if(verifier==null)throw new InvalidOperationException("Start sign-in from this window first.");
                    var result=await HostedService.Request("/api/auth/desktop/exchange/",new{verifier,code=code.Text.Trim()});
                    state.Refresh=(string)result["refresh"];state.Email=(string)result["email"];state.AccountServer=HostedService.Origin.AbsoluteUri;state.Save();Close();
                });
            }
            fields.Children.Add(status);
        }
    }
}
