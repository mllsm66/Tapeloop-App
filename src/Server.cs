using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Tapeloop
{
    static class Server
    {
        public const int Port = 47811;
        const string CsrfHeader = "X-Tapeloop";
        const string Csp = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; media-src 'self'; " +
                           "connect-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        static readonly string[] LocalOnly = { "/pair.html", "/pair.js", "/pair.css", "/qrcode.js" };
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
        static HttpListener listener;

        public static bool LanEnabled { get; private set; }

        public static void Start()
        {
            var asm = Assembly.GetExecutingAssembly();
            foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("web/")))
                using (var s = asm.GetManifestResourceStream(name))
                using (var ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    Files["/" + name.Substring(4)] = ms.ToArray();
                }

            // LAN binding needs the URL reservation the installer creates; else fall back to this PC only.
            LanEnabled = TryListen("http://+:" + Port + "/");
            if (!LanEnabled) TryListen("http://localhost:" + Port + "/");
            if (listener == null) throw new InvalidOperationException("Port " + Port + " ist belegt.");
            Task.Run(Loop);
        }

        static bool TryListen(string prefix)
        {
            var l = new HttpListener();
            l.Prefixes.Add(prefix);
            try { l.Start(); listener = l; return true; }
            catch (HttpListenerException e) { Log.Write("Listen " + prefix + " failed: " + e.Message); l.Close(); return false; }
        }

        static async Task Loop()
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); }
                catch (Exception) { if (!listener.IsListening) return; continue; }
                System.Threading.ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
        }

        public static string LanUrl()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var props = ni.GetIPProperties();
                    if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
                    var ip = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
                    if (ip != null) return "http://" + ip.Address + ":" + Port + "/";
                }
            }
            catch (Exception e) { Log.Write("LAN address failed: " + e.Message); }
            return "http://localhost:" + Port + "/";
        }

        // True when a connected network is "Public" in Windows (the firewall rule then blocks the iPhone).
        static bool? PublicNetwork()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null; // COM only on Windows (tests run on Mono)
            try
            {
                var t = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")); // NetworkListManager
                var nlm = Activator.CreateInstance(t);
                var nets = (System.Collections.IEnumerable)t.InvokeMember("GetNetworks", BindingFlags.InvokeMethod, null, nlm, new object[] { 1 });
                foreach (var n in nets)
                    if (Convert.ToInt32(n.GetType().InvokeMember("GetCategory", BindingFlags.InvokeMethod, null, n, null)) == 0) return true;
                return false;
            }
            catch (Exception e) { Log.Error("Network category failed", e); return null; }
        }

        static void Handle(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            try
            {
                res.Headers["X-Content-Type-Options"] = "nosniff";
                res.Headers["Referrer-Policy"] = "no-referrer";
                res.Headers["X-Frame-Options"] = "DENY";
                res.Headers["Content-Security-Policy"] = Csp;
                res.Headers["Cache-Control"] = "no-store";

                // DNS rebinding: a website must not reach us under its own domain name (only IPs or localhost).
                IPAddress hostIp;
                var host = req.Url.Host.Trim('[', ']');
                if (host != "localhost" && !IPAddress.TryParse(host, out hostIp)) { Status(res, 421); return; }

                var path = req.Url.AbsolutePath;
                var local = IPAddress.IsLoopback(req.RemoteEndPoint.Address);
                var get = req.HttpMethod == "GET";
                var post = req.HttpMethod == "POST";
                byte[] file;

                var filePath = path == "/" ? "/index.html" : path;
                if (get && Files.TryGetValue(filePath, out file))
                {
                    if (LocalOnly.Contains(filePath) && !local) { Status(res, 404); return; }
                    Send(res, 200, MimeType(filePath), file);
                    return;
                }

                // State-changing calls need a custom header: a plain cross-site form cannot set it.
                if (post && req.Headers[CsrfHeader] != "1") { Status(res, 403); return; }

                if (post && path == "/api/pair")
                {
                    var token = Pairing.TryPair(req.QueryString["code"]);
                    if (token == null) { Status(res, 403); return; }
                    res.Headers.Add("Set-Cookie", "tl=" + token + "; Path=/; Max-Age=31536000; HttpOnly; SameSite=Strict");
                    Status(res, 204);
                    return;
                }

                if (get && path == "/api/pairinfo")
                {
                    if (!local) { Status(res, 404); return; }
                    DateTime exp;
                    var code = Pairing.NewCode(out exp);
                    SendJson(res, new Dictionary<string, object> {
                        { "code", code }, { "url", LanUrl() }, { "lan", LanEnabled },
                        { "seconds", (int)(exp - DateTime.UtcNow).TotalSeconds }, { "devices", Pairing.DeviceCount },
                        { "publicNet", PublicNetwork() } });
                    return;
                }

                var cookie = req.Cookies["tl"];
                if (!Pairing.IsPaired(cookie == null ? null : cookie.Value)) { Status(res, 401); return; }

                if (get && path == "/api/state")
                {
                    var st = Media.State();
                    st["vol"] = Audio.SystemVolume();
                    st["appVol"] = Audio.AppleMusicVolume();
                    st["pc"] = Environment.MachineName;
                    if (st["appVol"] == null && Media.IsAppleMusic(Media.LastAumid)) Audio.DumpSessionsIfMissing();
                    SendJson(res, st);
                    return;
                }

                if (post && path == "/api/unpair")
                {
                    Pairing.Forget(cookie.Value);
                    res.Headers.Add("Set-Cookie", "tl=; Path=/; Max-Age=0; HttpOnly; SameSite=Strict");
                    Status(res, 204);
                    return;
                }

                if (get && path == "/api/art")
                {
                    string type;
                    var art = Media.Art(req.QueryString["k"], out type);
                    if (art == null) { Status(res, 404); return; }
                    res.Headers["Cache-Control"] = "private, max-age=86400";
                    Send(res, 200, type, art);
                    return;
                }

                if (post && path == "/api/cmd")
                {
                    var a = req.QueryString["a"];
                    if (a != "toggle" && a != "next" && a != "prev" && a != "seek") { Status(res, 400); return; }
                    Status(res, Media.Command(a, Number(req.QueryString["v"])) ? 204 : 409);
                    return;
                }

                if (post && path == "/api/vol")
                {
                    var v = (float)Number(req.QueryString["v"]);
                    var t = req.QueryString["t"];
                    var ok = t == "sys" ? Audio.SetSystemVolume(v) : t == "app" && Audio.SetAppleMusicVolume(v);
                    Status(res, ok ? 204 : 409);
                    return;
                }

                Status(res, 404);
            }
            catch (Exception e)
            {
                Log.Error("Request failed", e);
                try { Status(res, 500); } catch (Exception) { }
            }
        }

        static double Number(string s)
        {
            double d;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) && !double.IsInfinity(d) ? d : 0;
        }

        static string MimeType(string path)
        {
            switch (Path.GetExtension(path))
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": return "text/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".png": return "image/png";
                case ".svg": return "image/svg+xml";
                case ".wav": return "audio/wav";
                case ".webmanifest": return "application/manifest+json";
                default: return "application/octet-stream";
            }
        }

        static void SendJson(HttpListenerResponse res, object o)
        {
            Send(res, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json.Serialize(o)));
        }

        static void Send(HttpListenerResponse res, int status, string type, byte[] body)
        {
            res.StatusCode = status;
            res.ContentType = type;
            res.ContentLength64 = body.Length;
            res.OutputStream.Write(body, 0, body.Length);
            res.Close();
        }

        static void Status(HttpListenerResponse res, int status)
        {
            res.StatusCode = status;
            res.ContentLength64 = 0;
            res.Close();
        }
    }
}
