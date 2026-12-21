using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Web.Script.Serialization;

namespace Tapeloop
{
    static class Itunes
    {
        public static byte[] Cover(string title, string artist, string album)
        {
            var country = "DE";
            try { country = RegionInfo.CurrentRegion.TwoLetterISORegionName; } catch (Exception) { }
            var url = "https://itunes.apple.com/search?media=music&entity=song&limit=10&country=" + Uri.EscapeDataString(country) +
                      "&term=" + Uri.EscapeDataString((artist + " " + title).Trim());
            var body = Get(url, 512 * 1024, "itunes.apple.com");
            if (body == null) return null;
            var json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(System.Text.Encoding.UTF8.GetString(body));
            object res;
            if (!json.TryGetValue("results", out res)) return null;
            var items = ((ArrayList)res).Cast<Dictionary<string, object>>().ToList();
            Func<Dictionary<string, object>, string, string> f = (d, k) => { object v; return d.TryGetValue(k, out v) ? v as string ?? "" : ""; };
            var best = items.FirstOrDefault(d => Same(f(d, "trackName"), title) && Same(f(d, "collectionName"), album))
                    ?? items.FirstOrDefault(d => Same(f(d, "trackName"), title) && Same(f(d, "artistName"), artist))
                    ?? items.FirstOrDefault(d => Same(f(d, "trackName"), title));
            if (best == null) return null;
            var art = f(best, "artworkUrl100").Replace("100x100bb", "600x600bb");
            return art.StartsWith("https://") ? Get(art, 5 * 1024 * 1024, ".mzstatic.com") : null;
        }

        static bool Same(string a, string b)
        {
            return string.Equals(a.Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        // HTTPS GET with size cap; host must match (exact name or domain suffix starting with ".").
        static byte[] Get(string url, int maxBytes, string host)
        {
            var uri = new Uri(url);
            if (uri.Scheme != "https" || !(host.StartsWith(".") ? uri.Host.EndsWith(host) : uri.Host == host)) return null;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.Timeout = 5000;
            req.ReadWriteTimeout = 5000;
            req.AllowAutoRedirect = false;
            req.UserAgent = "Tapeloop";
            using (var res = (HttpWebResponse)req.GetResponse())
            using (var s = res.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                var buf = new byte[16384];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > maxBytes) return null;
                }
                return ms.ToArray();
            }
        }
    }
}
