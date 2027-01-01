using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ClaudeEnvironment
{
    internal sealed class ProfileError : Exception
    {
        internal ProfileError(string message) : base(message) {}
    }

    internal sealed class Profile
    {
        public bool Enabled { get; set; }
        public string Server { get; set; }
        public int Port { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        internal string Endpoint { get { return Server + ":" + Port; } }

        internal static Profile Empty()
        {
            return new Profile { Server = "", Username = "", Password = "" };
        }

        internal static Profile Parse(bool enabled, string server, string port, string user,
            string password, bool keepSecret, Profile previous)
        {
            server = (server ?? "").Trim();
            port = (port ?? "").Trim();
            user = (user ?? "").Trim();
            password = password ?? "";
            if (!enabled && server == "" && port == "" && user == "" && password == "")
                return Empty();
            // Only a parsed, canonical authority may enter the browser arguments.
            var match = Regex.Match(server, @"\A(?:(https?)://)?([A-Za-z0-9.-]+|\[[A-Fa-f0-9:]+\])/?\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (server.Length > 265 || !match.Success)
                throw new ProfileError("Enter an HTTP or HTTPS host without a path, port or credentials.");
            string scheme = match.Groups[1].Value.ToLowerInvariant() == "https" ? "https" : "http";
            string host = match.Groups[2].Value.ToLowerInvariant();
            if (host.StartsWith("[")) {
                IPAddress ip;
                if (!IPAddress.TryParse(host.Trim('[',']'), out ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
                    throw new ProfileError("Check the IPv6 address.");
                host = "[" + ip.ToString() + "]";
            } else if (host.Length > 253 || host.Split('.').Any(label =>
                   !Regex.IsMatch(label, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z")) ||
                   Uri.CheckHostName(host) == UriHostNameType.Unknown) {
                throw new ProfileError("Check the proxy server name or IP address.");
            }
            int p;
            if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out p) || p < 1 || p > 65535)
                throw new ProfileError("Enter a port from 1 to 65535.");
            string address = scheme + "://" + host;
            if (!String.Equals(new Uri(address).Host, host, StringComparison.OrdinalIgnoreCase))
                throw new ProfileError("Use the full server name or IP address.");
            if (user.Length > 256 || user.Contains(":") || user.Any(char.IsControl))
                throw new ProfileError("Use a username without colons or control characters.");
            if (keepSecret && previous != null && previous.Password.Length > 0 && password.Length == 0) {
                if (address != previous.Server || previous.Port != p || previous.Username != user)
                    throw new ProfileError("The server or username changed. Enter the password again or remove the saved password.");
                password = previous.Password;
            }
            if (password.Length > 1024 || password.Any(char.IsControl))
                throw new ProfileError("Check the length and characters in the password.");
            if (password.Length > 0 && user == "")
                throw new ProfileError("Enter a username for this password.");
            return new Profile { Enabled=enabled, Server=address, Port=p, Username=user, Password=password };
        }

        internal bool Matches(Uri u)
        {
            if (!Enabled || u == null || !u.IsAbsoluteUri || u.UserInfo.Length != 0) return false;
            Uri expected = new Uri(Endpoint);
            return u.Scheme == expected.Scheme && u.IdnHost == expected.IdnHost && u.Port == Port;
        }

        internal string Arguments()
        {
            return "--accept-lang=en-US " + (Enabled ?
                "--disable-quic --proxy-server=" + Endpoint : "--no-proxy-server");
        }

        internal object PublicValues()
        {
            return new { enabled=Enabled, server=Server, port=Port == 0 ? "" : Port.ToString(),
                         user=Username, saved=Password.Length > 0 };
        }

        internal static readonly string PathName = Path.Combine(Program.Root, "connection.bin");

        internal void Save()
        {
            byte[] raw = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
            string tmp = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                byte[] protectedBytes = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(tmp, protectedBytes);
                if (File.Exists(PathName)) File.Replace(tmp,PathName,null);
                else File.Move(tmp,PathName);
            } finally {
                Array.Clear(raw,0,raw.Length);
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        internal static Profile Read()
        {
            byte[] bytes;
            try { bytes = File.ReadAllBytes(PathName); }
            catch (FileNotFoundException) { return Empty(); }
            byte[] raw = ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
            try {
                var p = new JavaScriptSerializer().Deserialize<Profile>(Encoding.UTF8.GetString(raw));
                return Parse(p.Enabled,p.Server,p.Port == 0 ? "" : p.Port.ToString(),p.Username,p.Password,false,null);
            } finally { Array.Clear(raw,0,raw.Length); }
        }
    }
}
