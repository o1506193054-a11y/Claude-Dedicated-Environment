using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ClaudeEnvironment
{
    internal sealed class Session : IDisposable
    {
        internal const string Home = "https://claude.ai/";
        internal const string Diagnostic = "https://profile-check.invalid/";
        internal readonly WebView2 View;
        internal readonly Profile Route;
        internal CoreWebView2 Core { get { return View.CoreWebView2; } }
        internal bool Closed;
        internal bool AuthError;
        internal bool RegionUnavailable;
#if QA
        internal bool Simulate;
#endif
        internal int Challenges;
        internal string OfflineResult = "";
        internal string RequestLanguage = "";
        private bool checking=true;
        private DateTime lastAuth;
        private readonly TaskCompletionSource<bool> exited = new TaskCompletionSource<bool>();
        private CoreWebView2Environment env;
        private readonly string folder;
        private readonly bool ephemeral;
        private readonly bool updateOnly;

        internal Session(Form owner, Profile profile, string directory, bool temporary, bool updates=false)
        {
            Route=profile;
            folder=Path.Combine(Program.Root,directory);
            ephemeral=temporary;
            updateOnly=updates;
            View=new WebView2 { Visible=false, Bounds=new Rectangle(0,0,820,600), DefaultBackgroundColor=Color.White };
            owner.Controls.Add(View);
            View.SendToBack();
            View.Visible=true;
            var handle=View.Handle;
        }

        internal static bool IsWorkspace(Uri u)
        {
            if (u == null || !u.IsAbsoluteUri || !u.IsDefaultPort || u.Scheme!="https" || u.UserInfo!="") return false;
            switch (u.IdnHost) {
                case "claude.ai": case "www.claude.ai": case "auth.claude.ai":
                case "accounts.claude.ai": case "auth.anthropic.com":
                case "accounts.google.com": case "login.microsoftonline.com":
                case "login.live.com": case "appleid.apple.com": case "account.apple.com": return true;
                default: return false;
            }
        }
        internal static bool IsRegionNotice(Uri u)
        {
            return u.Scheme=="https" && u.IsDefaultPort && (u.IdnHost=="claude.com" || u.IdnHost=="www.claude.com")
                && u.AbsolutePath.TrimEnd('/')=="/app-unavailable-in-region";
        }
        internal async Task Prepare()
        {
            var options=new CoreWebView2EnvironmentOptions();
            options.Language="en-US";
            options.AdditionalBrowserArguments=Route.Arguments();
            options.ExclusiveUserDataFolderAccess=true;
            env=await CoreWebView2Environment.CreateAsync(null,folder,options);
            env.BrowserProcessExited+=(o,e)=>exited.TrySetResult(true);
            if(Closed) throw new OperationCanceledException();
            var controller=env.CreateCoreWebView2ControllerOptions();
            controller.ScriptLocale="en-US";
            controller.IsInPrivateModeEnabled=ephemeral;
            await View.EnsureCoreWebView2Async(env,controller);
            if(Closed) throw new OperationCanceledException();
            var c=Core;
            c.Settings.AreHostObjectsAllowed=false;
            c.Settings.IsWebMessageEnabled=false;
            c.Settings.IsGeneralAutofillEnabled=false;
            c.Settings.IsPasswordAutosaveEnabled=false;
            c.Settings.IsBuiltInErrorPageEnabled=false;
            c.Settings.AreDevToolsEnabled=false;
            c.Settings.AreDefaultContextMenusEnabled=false;
            c.Settings.IsStatusBarEnabled=false;
            View.AllowExternalDrop=false;
            c.BasicAuthenticationRequested+=Authenticate;
            c.LaunchingExternalUriScheme+=(o,e)=>e.Cancel=true;
            c.PermissionRequested+=delegate(object s,CoreWebView2PermissionRequestedEventArgs a) {
                if (a.PermissionKind!=CoreWebView2PermissionKind.Geolocation) return;
                a.SavesInProfile=false;
                Uri origin;
                bool allowed=Uri.TryCreate(a.Uri,UriKind.Absolute,out origin) &&
                    origin.Scheme=="https" && origin.IsDefaultPort &&
                    (checking ? origin.IdnHost=="profile-check.invalid" : origin.IdnHost=="claude.ai");
                a.State=allowed?CoreWebView2PermissionState.Allow:CoreWebView2PermissionState.Deny;
            };
            c.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            c.WebResourceRequested+=Resources;
            c.NavigationStarting+=delegate(object sender,CoreWebView2NavigationStartingEventArgs e){
                Uri u;
                if (checking) { e.Cancel=e.Uri!=Diagnostic; return; }
                if (updateOnly) { e.Cancel=e.Uri!=Integration.LatestUrl;return; }
                if (!Uri.TryCreate(e.Uri,UriKind.Absolute,out u)) { e.Cancel=true;return; }
                if (IsRegionNotice(u)) RegionUnavailable=true;
                if (!IsWorkspace(u)) e.Cancel=true;
            };
            await c.CallDevToolsProtocolMethodAsync("Emulation.setTimezoneOverride","{\"timezoneId\":\"America/New_York\"}");
            await c.CallDevToolsProtocolMethodAsync("Emulation.setLocaleOverride","{\"locale\":\"en_US\"}");
            await c.CallDevToolsProtocolMethodAsync("Emulation.setGeolocationOverride",
                "{\"latitude\":38.9072,\"longitude\":-77.0369,\"accuracy\":1000}");
            await Verify();
            checking=false;
        }

        // GitHub redirects the stable release link to its version tag. Stop
        // before rendering the release page. No downloaded code is executed.
        internal async Task<string> Latest()
        {
            if(!updateOnly)throw new InvalidOperationException();
            var result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Core.NavigationStarting+=delegate(object sender,CoreWebView2NavigationStartingEventArgs a) {
                if(a.Uri==Integration.LatestUrl && !a.IsRedirected)return;
                a.Cancel=true;
                Uri u;
                string tag;
                if(a.IsRedirected && Uri.TryCreate(a.Uri,UriKind.Absolute,out u) && Integration.TryTag(u,out tag))
                    result.TrySetResult(tag);
                else result.TrySetResult(null);
            };
            Core.NewWindowRequested+=(o,e)=>e.Handled=true;
            Core.DownloadStarting+=(o,e)=>e.Cancel=true;
            Core.NavigationCompleted+=(o,e)=>result.TrySetResult(null);
            Core.Navigate(Integration.LatestUrl);
            if(await Task.WhenAny(result.Task,Task.Delay(14000))!=result.Task)throw new TimeoutException();
            string version=await result.Task;
            if(version==null)throw new InvalidOperationException();
            return new Version(version.Substring(1))>new Version(Integration.VersionName)?version:"";
        }

        private void Authenticate(object sender, CoreWebView2BasicAuthenticationRequestedEventArgs a)
        {
            a.Cancel=true;
            Uri u;
            if (!Uri.TryCreate(a.Uri,UriKind.Absolute,out u) || !Route.Matches(u)) return;
            if ((DateTime.UtcNow-lastAuth).TotalSeconds>30) Challenges=0;
            lastAuth=DateTime.UtcNow;
            if (Route.Username=="" || ++Challenges>3) { AuthError=true;return; }
            a.Response.UserName=Route.Username;
            a.Response.Password=Route.Password;
            a.Cancel=false;
        }

        private void Resources(object sender,CoreWebView2WebResourceRequestedEventArgs a)
        {
            Uri u;
            if (!Uri.TryCreate(a.Request.Uri,UriKind.Absolute,out u)) return;
            if (u.Scheme=="http" || u.Scheme=="https")
                a.Request.Headers.SetHeader("Accept-Language","en-US");
#if QA
            if(Simulate && !checking) {
                const string sample="<!doctype html><html lang='en-US'><meta charset='utf-8'><title>Local navigation check</title><p>Offline fixture</p></html>";
                a.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(sample)),200,"OK",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                return;
            }
#endif
            if (checking && a.Request.Uri==Diagnostic) {
                RequestLanguage=a.Request.Headers.GetHeader("Accept-Language");
                const string page="<!doctype html><html lang='en-US'><meta charset='utf-8'><title>Checking profile</title><body></body></html>";
                a.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(page)),200,"OK",
                    "Content-Type: text/html; charset=utf-8\r\nContent-Security-Policy: default-src 'none'\r\nCache-Control: no-store");
            } else if (checking || u.IdnHost=="profile-check.invalid" || Route.Matches(u)) {
                // A page cannot navigate to the proxy itself to solicit its credentials.
                a.Response=env.CreateWebResourceResponse(null,403,"Blocked","");
            }
        }

        private async Task Verify()
        {
            var c=Core;
            var loaded=new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler=(o,a)=>loaded.TrySetResult(a.IsSuccess);
            c.NavigationCompleted+=handler;
            try {
                c.Navigate(Diagnostic);
                if (await Task.WhenAny(loaded.Task,Task.Delay(8500))!=loaded.Task || !await loaded.Task)
                    throw new InvalidOperationException("Local profile page failed.");
            } finally { if (!Closed) c.NavigationCompleted-=handler; }
            // The only script executed by the host runs on this bundled, offline page.
            if (c.Source!=Diagnostic) throw new InvalidOperationException("Local origin changed.");
            await c.ExecuteScriptAsync(@"(()=>{
              const zone=Intl.DateTimeFormat().resolvedOptions().timeZone;
              const locale=Intl.DateTimeFormat().resolvedOptions().locale;
              const langs=Array.from(navigator.languages);
              window.initial={zone,locale,langs,visibility:document.visibilityState,secure:window.isSecureContext,geo:!!navigator.geolocation};
              const ok=zone==='America/New_York' && locale==='en-US' && navigator.language==='en-US' &&
                langs.length===1 && langs[0]==='en-US';
              function finish(loc,point){
                window.completed={ok:ok&&loc,zone,locale,langs,point};
              }
              navigator.geolocation.getCurrentPosition(p=>{
                const {latitude,longitude}=p.coords;
                finish(Math.abs(latitude-38.9072)<.00001&&Math.abs(longitude+77.0369)<.00001,[latitude,longitude]);
              },e=>finish(false,e.code),{maximumAge:0,timeout:5000});
            })()");
            for (int i=0;i<65;i++) {
                if (Closed) throw new OperationCanceledException();
                OfflineResult=await c.ExecuteScriptAsync("window.completed || null");
                if (OfflineResult!="null") break;
                await Task.Delay(100);
            }
            if (OfflineResult=="null") OfflineResult=await c.ExecuteScriptAsync("window.initial || document.visibilityState");
            if (!OfflineResult.Contains("\"ok\":true") || RequestLanguage!="en-US")
                throw new InvalidOperationException("The browser did not confirm the profile.");
        }
        internal void DisposeView()
        {
            if (Closed) return;
            Closed=true;
            View.Dispose();
        }
        public void Dispose() { DisposeView(); }
        internal async Task Release()
        {
            DisposeView();
            if (env!=null) await Task.WhenAny(exited.Task,Task.Delay(4500));
        }
    }
}
