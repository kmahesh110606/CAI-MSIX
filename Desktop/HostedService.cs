using System;
using System.Configuration;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    internal static class HostedService
    {
        static readonly HttpClient Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(20) };
        static readonly Uri DefaultOrigin = ParseOrigin(Environment.GetEnvironmentVariable("CAI_SERVER_URL")
            ?? ConfigurationManager.AppSettings["CaiServerUrl"]);
        internal static Uri Origin { get; private set; } = DefaultOrigin;

        internal static void Configure(State state) => Origin = ParseOrigin(state.HostedOrigin) ?? DefaultOrigin;

        internal static async Task Disconnect(State state)
        {
            string token;
            await TokenGate.WaitAsync();
            try
            {
                token = state.Refresh;
                state.Email = state.Refresh = state.AccountServer = "";
                access = refreshForAccess = null;
                state.Save();
            }
            finally { TokenGate.Release(); }
            if (string.IsNullOrWhiteSpace(token)) return;
            try { await Request("/api/auth/desktop/logout/", new { refresh = token }); }
            catch (Exception error) when (error is Network.RequestFailed || error is HttpRequestException || error is TaskCanceledException)
            { System.Diagnostics.Trace.TraceInformation("CAI signed out locally. Server sign-out is unavailable."); }
        }

        internal static Uri ParseOrigin(string value)
        {
            if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.IsLoopback || uri.HostNameType != UriHostNameType.Dns ||
                uri.Host.IndexOf('.') < 0 || uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0) return null;
            return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
        }

        internal static string Url(string path)
        {
            if (Origin == null) throw new InvalidOperationException("This build needs a hosted CAI website address for online services.");
            return Origin.GetLeftPart(UriPartial.Authority) + path;
        }

        internal static bool HasSession(State state) =>
            Origin != null && !string.IsNullOrWhiteSpace(state.Refresh) &&
            string.Equals(state.AccountServer, Origin.AbsoluteUri, StringComparison.OrdinalIgnoreCase);

        internal static Task<JObject> Request(string path, object payload = null, string accessToken = null,string deviceKey=null) =>
            Network.SendJson(Client, Url(path), payload, accessToken == null ? null : "Authorization",
                accessToken == null ? null : "Bearer " + accessToken,deviceKey:deviceKey);

        static readonly SemaphoreSlim TokenGate=new SemaphoreSlim(1);
        static string access, refreshForAccess;
        static DateTime expires;
        internal static async Task<JObject> AccountRequest(State state,string path,object payload=null,string deviceKey=null){
            string token;
            await TokenGate.WaitAsync();
            try{
                if(!HasSession(state))throw new InvalidOperationException("Sign in to your CAI account first.");
                if(refreshForAccess!=state.Refresh||DateTime.UtcNow>=expires){
                    var initial=state.Refresh;
                    var result=await Request("/api/auth/token/refresh/",new{refresh=initial});
                    if(state.Refresh!=initial)throw new InvalidOperationException("The account changed.");
                    state.Refresh=(string)result["refresh"]??initial;
                    access=(string)result["access"]??throw new InvalidOperationException("Sign-in expired.");
                    refreshForAccess=state.Refresh;expires=DateTime.UtcNow.AddMinutes(3);state.Save();
                }
                token=access;
            }finally{TokenGate.Release();}
            try{return await Request(path,payload,token,deviceKey);}
            catch(Network.RequestFailed error) when(error.Status==System.Net.HttpStatusCode.Unauthorized){expires=DateTime.MinValue;throw;}
        }
    }
}
