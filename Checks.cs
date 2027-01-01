#if QA
using System;
using System.IO;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace ClaudeEnvironment
{
    internal sealed partial class Workspace
    {
        private Timer deadline;
        private float scale;
        private bool localPage=true;
        private static string results=AppDomain.CurrentDomain.BaseDirectory;
        private void Record(string value) { File.AppendAllText(Path.Combine(results,"checks.log"),value+"\r\n"); }
        private void ConfigureTests(float dpi)
        {
            scale=dpi;
            ShowInTaskbar=false;
            Opacity=0.01;
            Location=new Point(-15000,-15000);
            ClientSize=new Size((int)(1152*dpi),(int)(760*dpi));
            File.WriteAllText(Path.Combine(results,"checks.log"),"Starting isolated workspace tests\r\n");
            deadline=new Timer {Interval=135000};
            deadline.Tick+=delegate { Record("Timeout");Environment.ExitCode=2;Close(); };
            deadline.Start();
        }
        private Task<string> Js(string code) {return ui.CoreWebView2.ExecuteScriptAsync(code);}
        private void Expect(bool success,string label)
        {
            if(!success) throw new InvalidOperationException("Failed: "+label);
            Record("PASS "+label);
        }
        private async Task Picture(string name)
        {
            await Task.Delay(380);
            using(var stream=File.Create(Path.Combine(results,name+".png"))) {
                await ui.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
            }
        }
        private async Task Until(string expr,int maximum=240)
        {
            for(int i=0;i<maximum;i++) {
                if(await Js("Boolean("+expr+")")=="true")return;
                await Task.Delay(100);
            }
            throw new TimeoutException("Timed out: "+expr);
        }
        private async void Checks()
        {
            try {
                Record("Installed desktop "+Integration.DesktopVersion());
                active=Profile.Empty();unreadable=false;ProfileState();
                await Picture("Workspace");
                Record(await Js("[innerWidth,innerHeight,devicePixelRatio,document.documentElement.lang]"));
                await Js("visit('proxy');$('#enabled').click();$('#server').value='https://proxy.example.com';$('#port').value='8443'");
                await Picture("Proxy");
                await Js("$('#port').value='65536';$('#settings').requestSubmit()");
                await Until("$('#result').textContent.includes('65535')");
                Expect(!active.Enabled,"Invalid port is rejected");
                await Js("restore();visit('desktop')");
                await Picture("Desktop");
                await Js("visit('about');$('#notices').click()");
                await Until("$('pre').textContent.includes('Microsoft Corporation')");
                await Js("$('#confirm').click();visit('overview')");
                ClientSize=new Size((int)(760*scale),(int)(516*scale));
                await Picture("Compact");
                Expect(await Js("document.querySelector('main').scrollWidth<=document.querySelector('main').clientWidth")=="true","Compact window width");
                ClientSize=new Size((int)(1152*scale),(int)(760*scale));
                string dates="['2026-03-08T06:59:59Z','2026-03-08T07:00:00Z','2026-11-01T05:59:59Z','2026-11-01T06:00:00Z','2027-03-14T06:59:59Z','2027-03-14T07:00:00Z','2027-11-07T05:59:59Z','2027-11-07T06:00:00Z']";
                string stamps=await Js(dates+".map(t=>{const d=eastern(new Date(t));return d.time+' '+d.abbreviation}).join(',')");
                const string expected="1:59 EST,3:00 EDT,1:59 EDT,1:00 EST";
                Expect(stamps=="\""+expected+","+expected+"\"","Both Eastern DST boundaries in 2026 and 2027");
                using(var local=new Session(this,active,"Validation",true)){
                    try {
                        await local.Prepare();
                        Record(local.OfflineResult);
                        Expect(local.OfflineResult.Contains("\"ok\":true")&&local.RequestLanguage=="en-US","Time zone, English-only locale, HTTP language and DC coordinates");
                        Expect(await local.Core.ExecuteScriptAsync(dates+".map(t=>new Date(t).getTimezoneOffset()).join(',')")=="\"300,240,240,300,300,240,240,300\"","Browser UTC offsets at both boundaries");
                        Expect(!local.Core.Settings.IsWebMessageEnabled && !local.Core.Settings.AreHostObjectsAllowed,"No native bridge on web content");
                    } finally { local.Dispose(); }
                }
                foreach (string bad in new[]{"wrong host","https://name@server","http://server:8888","host --flag","file:///invalid","server/path","1.2.3.4;direct://"}) {
                    try {Profile.Parse(true,bad,"8080","","",false,null);throw new Exception("Invalid host accepted");}
                    catch(ProfileError) {}
                }
                Expect(true,"Invalid proxy hosts are rejected");
                string tag;
                Expect(Integration.TryTag(new Uri(Integration.GitHub+"/releases/tag/v1.2.3"),out tag) &&
                    tag=="v1.2.3" && !Integration.TryTag(new Uri("https://example.org/releases/tag/v1.2.3"),out tag),
                    "Update check restricts release redirects to the project");
                var p=Profile.Parse(true,"https://proxy.example.com","8443","tester","qa-only-example",false,null);
                Expect(!p.Matches(new Uri("https://claude.ai/")) && !p.Matches(new Uri("https://proxy.example.com:443/")) &&
                    p.Matches(new Uri("https://proxy.example.com:8443/")),"Credentials scoped to the configured proxy");
                p.Save();
                Expect(Profile.Read().Password==p.Password && !Encoding.UTF8.GetString(File.ReadAllBytes(Profile.PathName)).Contains(p.Password) &&
                    !json.Serialize(p.PublicValues()).Contains(p.Password) && !p.Arguments().Contains(p.Password),"DPAPI round-trip and no secret in status or arguments");
                bool refused=false;
                try {Profile.Parse(true,"http://second.example","8443","tester","",true,p);}
                catch(ProfileError){refused=true;}
                Expect(refused,"Password reuse after proxy change is blocked");
                active.Save();
                await ProxyChecks();
                await WindowChecks();
                if(Environment.GetEnvironmentVariable("CE_LIVE")=="1") await LiveChecks();
                if(Environment.GetEnvironmentVariable("CE_RELEASE")=="1") {
                    await Js("leave('about');$('#checkUpdates').click()");
                    await Until("!busy&&!$('#updateResult').textContent.startsWith('Checking')");
                    Expect(await Js("$('#updateResult').textContent.includes('latest release')")=="true","Published GitHub release detected");
                }
                Record("DONE");
            } catch(Exception ex) {
                Record(ex.ToString());
                Environment.ExitCode=1;
            } finally { deadline.Stop(); Close(); }
        }
        private async Task ProxyChecks()
        {
            using(var proxy=new TestProxy()) {
                int port=proxy.Port;
                await Js("visit('proxy');$('#enabled').click();$('#server').value='127.0.0.1';$('#port').value='"+port+"';$('#user').value='test';$('#password').value='example-only';$('#settings').requestSubmit()");
                await Until("!busy&&profile.enabled&&profile.saved");
                Expect(active.Port==port && Profile.Read().Enabled && await Js("$('#password').value===''")=="true","All four proxy fields saved, password removed from form");
                await Js("$('#test').click()");
                await Until("!busy && !$('#result').textContent.startsWith('Testing')",340);
                Record("Proxy test " + await Js("$('#result').textContent")+" requests "+proxy.Received+" authenticated "+proxy.Authenticated);
                Expect(proxy.Received>0 && proxy.Authenticated>0,"Real WebView2 proxy CONNECT and authentication challenge");
                Expect(await Js("!$('#result').classList.contains('ok')")=="true","Proxy refused tunnel without direct fallback");
                await Js("$('#password').value='wrong-example';$('#test').click()");
                await Until("!busy && !$('#result').textContent.startsWith('Testing')",340);
                Record("Rejected credentials " + await Js("$('#result').textContent"));
                Expect(proxy.Rejected>0 && await Js("!$('#result').classList.contains('ok')")=="true","Wrong password produces an error");
                await Js("$('#enabled').click();$('#settings').requestSubmit()");
                await Until("!busy&&!profile.enabled");
                Expect(!Profile.Read().Enabled,"Explicit return to direct mode");
                active=Profile.Empty();active.Save();ProfileState();
            }
        }
        private async Task WindowChecks()
        {
            await Js("restore();visit('overview');visit('chat')");
            await Until("!busy && (hasChat || !$('#retryActions').hidden)");
            if(chat==null) throw new Exception(await Js("$('#reason').textContent"));
            await Task.Delay(600);
            Expect(chat.View.Visible && !failed && chat.Core.DocumentTitle=="Local navigation check","Embedded offline test document");
            string check=await chat.Core.ExecuteScriptAsync("[navigator.languages,Intl.DateTimeFormat().resolvedOptions().timeZone]");
            Expect(check=="[[\"en-US\"],\"America/New_York\"]","Regional settings survive navigation");
            await Js("$('#leave').click()");
            await Until("!$('#workspace').hidden");
            Expect(!chat.View.Visible,"Leave the web view");
            await Js("visit('chat')");
            await Until("!busy&&$('#workspace').hidden");
            await Task.Delay(250);
            Expect(chat.View.Visible,"Resume the embedded session");
            await Js("leave('about');$('#clear').click();$('#confirm').click()");
            await Until("!busy && !hasChat && $('#toast').textContent.includes('cleared')");
            Expect(chat==null,"Clear browsing data in the test profile");
        }
        private async Task LiveChecks()
        {
            localPage=false;
            await Js("visit('overview');visit('chat')");
            await Until("!busy && (hasChat || !$('#retryActions').hidden)");
            if(chat==null) throw new Exception(await Js("$('#reason').textContent"));
            for(int n=0;n<150 && !failed && chat.Core.Source==Session.Diagnostic;n++)await Task.Delay(100);
            await Task.Delay(1600);
            if(chat.RegionUnavailable) {
                Expect(failed && !chat.View.Visible && await Js("!$('#regions').hidden && $('#editRoute').hidden")=="true","Official service region notice displayed");
                Record("Live sign-in unavailable in this region.");
                await Picture("Availability");
            } else {
                Expect(chat.View.Visible && !failed && Session.IsWorkspace(new Uri(chat.Core.Source)),"Official site navigation");
            }
        }
    }

    // Loopback test fixture only. It never forwards a request or logs headers.
    internal sealed class TestProxy : IDisposable
    {
        readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
        internal int Port,Received,Authenticated,Rejected;
        internal TestProxy()
        {
            listener.Start();
            Port=((IPEndPoint)listener.LocalEndpoint).Port;
            Accept();
        }
        private async void Accept()
        {
            try {while(true)Handle(await listener.AcceptTcpClientAsync());}
            catch(ObjectDisposedException) {} catch(SocketException) {}
        }
        private async void Handle(TcpClient client)
        {
            try {
                using(client)
                using(var stream=client.GetStream())
                using(var input=new StreamReader(stream,Encoding.ASCII)){
                    string line=await input.ReadLineAsync();
                    if(line==null)return;
                    bool target=line.StartsWith("CONNECT claude.ai:443 ");
                    if(target) Received++;
                    bool authorized=false;
                    while(!String.IsNullOrEmpty(line=await input.ReadLineAsync())) {
                        if(line.StartsWith("Proxy-Authorization: Basic ",StringComparison.OrdinalIgnoreCase)) {
                            authorized=line.EndsWith(Convert.ToBase64String(Encoding.ASCII.GetBytes("test:example-only")),StringComparison.Ordinal);
                            if(target){if(authorized)Authenticated++;else Rejected++;}
                        }
                    }
                    var text=authorized?"HTTP/1.1 502 Bad Gateway\r\n":
                        "HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"Local test\"\r\n";
                    byte[] reply=Encoding.ASCII.GetBytes(text+"Connection: close\r\nContent-Length: 0\r\n\r\n");
                    await stream.WriteAsync(reply,0,reply.Length);
                }
            } catch(IOException) {} catch(ObjectDisposedException) {}
        }
        public void Dispose(){listener.Stop();}
    }
}
#endif
