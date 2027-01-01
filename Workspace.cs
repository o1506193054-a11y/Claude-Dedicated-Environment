using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ClaudeEnvironment
{
    internal sealed partial class Workspace : Form
    {
        const string Origin="https://environment.invalid/";
        const string Index=Origin+"index.html";
        readonly WebView2 ui=new WebView2();
        readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=65536 };
        Session chat;
        Task releasing=Task.FromResult(false), endingTest=Task.FromResult(false);
        Profile active;
        bool closing, ready, busy, unreadable, displayChat, failed;
        Uri pendingLink;
        int barHeight=56;
        readonly Dictionary<string,string> files=new Dictionary<string,string> {
            {"index.html","text/html; charset=utf-8"},{"workspace.js","text/javascript; charset=utf-8"},
            {"style.css","text/css; charset=utf-8"},{"district.png","image/png"},
            {"WebView2-LICENSE.txt","text/plain; charset=utf-8"},{"WebView2-NOTICE.txt","text/plain; charset=utf-8"}
        };
        internal Workspace()
        {
            Text="Claude Dedicated Environment";
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor=Color.FromArgb(250,249,246);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.Manual;
            var screen=Screen.FromPoint(Cursor.Position).WorkingArea;
            Bounds=new Rectangle(screen.Left+12,screen.Top+12,800,620);
            float dpi;
            using (Graphics g=CreateGraphics()) dpi=g.DpiX/96f;
            MinimumSize=new Size(Math.Min(screen.Width,(int)(745*dpi)),Math.Min(screen.Height,(int)(520*dpi)));
            int w=Math.Min((int)(1176*dpi),screen.Width-(int)(40*dpi));
            int h=Math.Min((int)(810*dpi),screen.Height-(int)(46*dpi));
            Bounds=new Rectangle(screen.Left+(screen.Width-w)/2,screen.Top+(screen.Height-h)/2,w,h);
            ui.DefaultBackgroundColor=BackColor;
            ui.Dock=DockStyle.Fill;
            Controls.Add(ui);
            try { active=Profile.Read(); }
            catch { active=Profile.Empty();unreadable=true; }
            Shown+=Start;
            Resize+=delegate { Place(); };
            Activated+=delegate { if(ready) DesktopState(); };
            FormClosing+=delegate { closing=true;if(chat!=null)chat.Dispose(); };
#if QA
            ConfigureTests(dpi);
#endif
        }
        private void Send(object data)
        {
            if(ready && !closing) ui.CoreWebView2.PostWebMessageAsJson(json.Serialize(data));
        }
        private void DesktopState()
        {
            Send(new {type="desktop",version=Integration.DesktopVersion()});
        }
        private void ProfileState()
        {
            Send(new {type="profile",profile=active.PublicValues(),unreadable,version=Integration.VersionName});
        }
        private void Notice(string text)
        {
            Send(new {type="notice",text});
        }
        private async void Start(object sender,EventArgs e)
        {
            try {
                var options=new CoreWebView2EnvironmentOptions();
                options.Language="en-US";
                options.AdditionalBrowserArguments="--accept-lang=en-US";
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Root,"Interface"),options);
                if (closing) return;
                var ctrl=env.CreateCoreWebView2ControllerOptions();
                ctrl.ScriptLocale="en-US";
                ctrl.IsInPrivateModeEnabled=true;
                await ui.EnsureCoreWebView2Async(env,ctrl);
                if(closing)return;
                var c=ui.CoreWebView2;
                c.Settings.AreDefaultContextMenusEnabled=false;
                c.Settings.AreDevToolsEnabled=false;
                c.Settings.AreBrowserAcceleratorKeysEnabled=false;
                c.Settings.IsZoomControlEnabled=false;
                c.Settings.IsPinchZoomEnabled=false;
                c.Settings.IsSwipeNavigationEnabled=false;
                c.Settings.IsGeneralAutofillEnabled=false;
                c.Settings.IsPasswordAutosaveEnabled=false;
                c.Settings.IsStatusBarEnabled=false;
                c.Settings.AreHostObjectsAllowed=false;
                ui.AllowExternalDrop=false;
                c.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                c.WebResourceRequested+=delegate(object obj,CoreWebView2WebResourceRequestedEventArgs a) {
                    string path=a.Request.Uri.StartsWith(Origin,StringComparison.Ordinal)?a.Request.Uri.Substring(Origin.Length):"";
                    string type;
                    if(files.TryGetValue(path,out type)) {
                        a.Response=env.CreateWebResourceResponse(new MemoryStream(Program.Resource(path)),200,"OK",
                            "Content-Type: "+type+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n"+
                            "Content-Security-Policy: default-src 'none'; style-src 'self'; img-src 'self'; script-src 'self'; connect-src 'self'; form-action 'none'; frame-ancestors 'none'; base-uri 'none'");
                    }else a.Response=env.CreateWebResourceResponse(null,404,"Not Found","");
                };
                c.NavigationStarting+=(o,a)=>a.Cancel=ready||a.Uri!=Index;
                c.NewWindowRequested+=(o,a)=>a.Handled=true;
                c.PermissionRequested+=(o,a)=>a.State=CoreWebView2PermissionState.Deny;
                c.WebMessageReceived+=Receive;
                c.Navigate(Index);
            } catch(Exception ex) { if(!closing) { Program.Error(ex); Close(); } }
        }

        sealed class Command
        {
            public string op {get;set;}
            public string action {get;set;}
            public string server {get;set;}
            public string port {get;set;}
            public string user {get;set;}
            public string password {get;set;}
            public bool enabled {get;set;}
            public bool keep {get;set;}
            public int height {get;set;}
        }

        private async void Receive(object sender,CoreWebView2WebMessageReceivedEventArgs args)
        {
            if(closing || args.Source!=Index || ui.CoreWebView2.Source!=Index)return;
            Command m;
            try { m=json.Deserialize<Command>(args.WebMessageAsJson); }
            catch { return; }
            if(m==null)return;
            switch(m.op) {
                case "ready":
                    if(ready)return;
                    ready=true;
                    ProfileState();
                    DesktopState();
#if QA
                    BeginInvoke(new Action(Checks));
#endif
                    return;
                case "size": barHeight=Math.Max(42,Math.Min(320,m.height)); Place(); return;
                case "hide": Display(false);return;
                case "scan": DesktopState();return;
                case "external":
                    var link=pendingLink;
                    pendingLink=null;
                    if(link!=null && m.action=="open") {
                        try { Process.Start(new ProcessStartInfo(link.AbsoluteUri){UseShellExecute=true}); }
                        catch { Notice("Could not start your default browser."); }
                    }
                    Display(!failed && chat!=null);
                    return;
                case "launch":
                    try { Integration.Launch(m.action); }
                    catch { Notice("Could not open the app. Try the official download page."); }
                    return;
            }
            if(busy)return;
            busy=true;
            Send(new {type="busy",value=true});
            try {
                switch(m.op) {
                    case "save": case "test":
                        var route=Profile.Parse(m.enabled,m.server,m.port,m.user,m.password,m.keep,active);
                        if(m.op=="test") {
                            string result=await TestConnection(route);
                            Send(new {type="connection",ok=true,text=result});
                        } else {
                            route.Save();
                            active=route;unreadable=false;
                            await CloseChat();
                            ProfileState();
                            Send(new {type="saved"});
                        }
                        break;
                    case "update":
                        if(unreadable)throw new InvalidOperationException();
                        await endingTest;
                        using (var updater=new Session(this,active,"ConnectionTest",true,true)) {
                            try {
                                await updater.Prepare();
                                string update=await updater.Latest();
                                Send(new {type="update",tag=update,ok=true});
                            } finally { endingTest=updater.Release(); }
                        }
                        break;
                    case "open": case "retry":
                        if(unreadable) { Notice("Review and save your connection settings first.");return; }
                        await Open(m.op=="retry");
                        break;
                    case "clear":
                        if(unreadable) { Notice("Save a connection profile first.");return; }
                        await CloseChat();
                        using (var session=new Session(this,active,"Workspace",false)) {
                            try {
                                await session.Prepare();
                                await session.Core.Profile.ClearBrowsingDataAsync();
                                Notice("Local browsing data cleared. You are signed out of the workspace.");
                            } finally { releasing=session.Release(); }
                        }
                        break;
                    case "back":
                        if(chat!=null && chat.Core.CanGoBack)chat.Core.GoBack(); break;
                    case "reload":
                        if(chat!=null) chat.Core.Reload(); break;
                    case "home":
                        if(chat!=null) chat.Core.Navigate(Session.Home);break;
                }
            } catch (Exception ex) {
#if QA
                Record("Command " + m.op + " returned " + ex.GetType().Name);
#endif
                if (closing) return;
                if(m.op=="open"||m.op=="retry") {
                    CloseFailedSession();
                    Failure("The regional profile could not be verified. Check the WebView2 Runtime, then retry. Claude was not opened.");
                } else if(m.op=="update") Send(new {type="update",ok=false});
                else if(m.op=="save"||m.op=="test") Send(new {type="connection",ok=false,text=
                    ex is ProfileError ? ex.Message :
                    (m.op=="save"?"Could not save the connection. Check access to local application data.":
                    "Could not reach Claude. Check the server, port and credentials, then retry.")});
                else Notice("This operation did not finish. Please try again.");
            } finally {
                busy=false;
                Send(new {type="busy",value=false});
            }
        }

        private void Place()
        {
            if(closing || chat==null || chat.Closed)return;
            chat.View.Bounds=new Rectangle(0,barHeight,ClientSize.Width,Math.Max(1,ClientSize.Height-barHeight));
        }

        private void Display(bool show)
        {
            displayChat=show;
            if(closing || chat==null || chat.Closed)return;
            if(show) {
                Place();
                chat.View.Visible=true;
                chat.View.BringToFront();
                chat.View.Focus();
            } else {
                chat.View.Visible=false;
                ui.Focus();
            }
        }

        private void CloseFailedSession()
        {
            Display(false);
            var old=chat;
            chat=null;
            if(old!=null) releasing=old.Release();
            Send(new {type="closed"});
        }

        private async Task CloseChat()
        {
            await releasing;
            Display(false);
            var old=chat;
            chat=null;
            failed=false;
            if(old!=null) await old.Release();
            Send(new {type="closed"});
        }
        private void Failure(string message,bool regional=false)
        {
            failed=true;
            Display(false);
            Send(new {type="failure",text=message,regional});
        }
        private void External(Uri link)
        {
            if(!displayChat || link.Scheme!="https" || link.UserInfo!="" || !link.IsDefaultPort)return;
            pendingLink=link;
            Display(false);
            Send(new {type="external",host=link.IdnHost});
        }
        private async Task Open(bool retry)
        {
            await releasing;
            if(retry || failed) await CloseChat();
            if(chat!=null) {
                Send(new {type="chat",host=new Uri(chat.Core.Source).IdnHost,back=chat.Core.CanGoBack});
                Display(true);
                return;
            }
            var s=chat=new Session(this,active,"Workspace",false);
#if QA
            s.Simulate=localPage;
#endif
            await s.Prepare();
            if (closing)return;
            var c=s.Core;
            bool initial=true;
            ulong navigating=0;
            c.NavigationStarting+=delegate(object sender,CoreWebView2NavigationStartingEventArgs e) {
                Uri u;
                if (!Uri.TryCreate(e.Uri,UriKind.Absolute,out u)) { e.Cancel=true; return; }
#if QA
                Record("Navigation: "+u.IdnHost+" region notice="+Session.IsRegionNotice(u));
#endif
                if(Session.IsRegionNotice(u)) {
                    e.Cancel=true;
                    Failure("Check Anthropic’s list of supported countries. If the location reported by the service seems incorrect, contact Anthropic support.",true);
                    return;
                }
                if (e.Cancel || !Session.IsWorkspace(u)) {
                    e.Cancel=true;
                    if(e.IsRedirected && initial)Failure("Claude redirected to a page outside the workspace. Please review your sign-in method or try Claude Desktop.");
                    else if(e.IsUserInitiated)External(u);
                    return;
                }
                navigating=e.NavigationId;
                Send(new {type="loading",host=u.IdnHost});
            };
            c.NewWindowRequested+=delegate(object sender,CoreWebView2NewWindowRequestedEventArgs e) {
                e.Handled=true;
                Uri u;
                if(!e.IsUserInitiated || !Uri.TryCreate(e.Uri,UriKind.Absolute,out u)) return;
                if(Session.IsWorkspace(u)) BeginInvoke(new Action(()=>{if(chat==s)c.Navigate(u.AbsoluteUri);}));
                else External(u);
            };
            c.NavigationCompleted+=async delegate(object sender,CoreWebView2NavigationCompletedEventArgs e) {
                if(chat!=s || closing || failed || navigating!=e.NavigationId)return;
                if(!e.IsSuccess && e.WebErrorStatus==CoreWebView2WebErrorStatus.OperationCanceled)return;
                if(!e.IsSuccess || e.HttpStatusCode==407 || e.HttpStatusCode==502 || e.HttpStatusCode==503 || e.HttpStatusCode==504) {
                    Failure(s.AuthError || e.HttpStatusCode==407 || e.WebErrorStatus==CoreWebView2WebErrorStatus.ValidProxyAuthenticationRequired ? "The proxy refused the connection. Review its access policy and your credentials." :
                        (s.Route.Enabled ? "Could not reach Claude through the proxy. No direct connection was attempted." :
                        "Could not reach Claude. Check your connection and try again."));
                    return;
                }
                if(initial) {
                    initial=false;
                    try { await c.CallDevToolsProtocolMethodAsync("Page.resetNavigationHistory","{}"); }
                    catch { }
                }
                if(chat==s && !closing) Send(new {type="loaded",host=new Uri(c.Source).IdnHost,back=c.CanGoBack});
            };
            c.HistoryChanged+=(o,e)=>{if(chat==s)Send(new {type="history",back=c.CanGoBack});};
            c.ProcessFailed+=(o,e)=>{
                if(chat==s && !closing && (e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                   e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited))
                    BeginInvoke(new Action(()=>{ if(chat==s) Failure("The browser stopped. Reopen your workspace to continue."); }));
            };
            Send(new {type="chat",host="claude.ai",back=false});
            c.Navigate(Session.Home);
            Display(true);
        }

        private async Task<string> TestConnection(Profile route)
        {
            await endingTest;
            using(var s=new Session(this,route,"ConnectionTest",true)) {
                try {
                    await s.Prepare();
                    var done=new TaskCompletionSource<int>();
                    s.Core.NewWindowRequested+=(o,a)=>a.Handled=true;
                    s.Core.DownloadStarting+=(o,a)=>a.Cancel=true;
                    s.Core.PermissionRequested+=(o,a)=>a.State=CoreWebView2PermissionState.Deny;
                    s.Core.NavigationCompleted+=(o,e)=>done.TrySetResult(e.WebErrorStatus==CoreWebView2WebErrorStatus.ValidProxyAuthenticationRequired?407:e.IsSuccess?e.HttpStatusCode:0);
                    s.Core.Navigate(Session.Home);
                    if(await Task.WhenAny(done.Task,Task.Delay(18000))!=done.Task)
                        throw new TimeoutException();
                    int status=await done.Task;
                    if(s.RegionUnavailable)throw new ProfileError("Connected to Claude. Anthropic reports that the service is unavailable in this region.");
                    if(s.AuthError || status==407) throw new ProfileError("The proxy refused the connection. Check its access policy, username and password.");
                    if(status<200 || status>=400) {
                        if(status>=400 && status!=407)
                            throw new ProfileError("Claude returned HTTP "+status+". Access could not be verified.");
                        throw new InvalidOperationException();
                    }
                    return "Connected to claude.ai "+(route.Enabled?"through the proxy.":"directly.")+" Regional checks passed.";
                } finally { endingTest=s.Release(); }
            }
        }
    }
}
