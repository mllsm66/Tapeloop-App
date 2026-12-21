using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Tapeloop
{
    // Windows media controls (SMTC) via reflection: .NET Framework 4.8 can load WinRT
    // types at runtime, so the exe needs no Windows SDK at build time.
    static class Media
    {
        const string Wrt = ", ContentType=WindowsRuntime";
        static readonly object Gate = new object();
        static Type tMgr, tSession, tProps, tPlayback, tControls, tTimeline;
        static object mgr;
        static MethodInfo asTaskOp, asStream;
        static string artKey;
        static byte[] artBytes;
        static string artType;
        static DateTime artRetryAt;
        static string lookupKey;
        public static string LastAumid { get; private set; }
        static DateTime nextInit;

        public static bool Available { get; private set; }

        public static void Init()
        {
            nextInit = DateTime.UtcNow.AddSeconds(30);
            try
            {
                tMgr = Type.GetType("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control" + Wrt, true);
                tSession = tMgr.GetMethod("GetCurrentSession").ReturnType;
                tProps = AsyncResult(tSession.GetMethod("TryGetMediaPropertiesAsync").ReturnType);
                tPlayback = tSession.GetMethod("GetPlaybackInfo").ReturnType;
                tControls = tPlayback.GetProperty("Controls").PropertyType;
                tTimeline = tSession.GetMethod("GetTimelineProperties").ReturnType;
                var rt = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
                asTaskOp = rt.GetType("System.WindowsRuntimeSystemExtensions").GetMethods()
                    .First(m => m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1
                                && m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
                asStream = rt.GetType("System.IO.WindowsRuntimeStreamExtensions").GetMethods()
                    .First(m => m.Name == "AsStreamForRead" && m.GetParameters().Length == 1);
                mgr = Call(tMgr, null, "RequestAsync");
                Available = mgr != null;
            }
            catch (Exception e)
            {
                Log.Error("Media init failed", e);
                Available = false;
            }
        }

        // T for IAsyncOperation<T>, also for classes implementing it (e.g. DataReaderLoadOperation).
        static Type AsyncResult(Type t)
        {
            if (t.IsGenericType && t.Name == "IAsyncOperation`1") return t.GetGenericArguments()[0];
            var i = t.GetInterfaces().FirstOrDefault(x => x.IsGenericType && x.Name == "IAsyncOperation`1");
            return i == null ? null : i.GetGenericArguments()[0];
        }

        // Invokes a method declared on `type`; awaits IAsyncOperation<T> results (max 3 s).
        static object Call(Type type, object target, string name, params object[] args)
        {
            var m = Method(type, name);
            var r = m.Invoke(target, args);
            var resType = AsyncResult(m.ReturnType);
            if (resType == null || r == null) return r;
            var task = (Task)asTaskOp.MakeGenericMethod(resType).Invoke(null, new[] { r });
            if (!task.Wait(3000)) throw new TimeoutException(name);
            return task.GetType().GetProperty("Result").GetValue(task);
        }

        // Interface types do not report members of the interfaces they extend (e.g. ContentType on
        // IRandomAccessStreamWithContentType comes from IContentTypeProvider), so search those too.
        static object Get(Type type, object target, string name)
        {
            var p = type.GetProperty(name) ?? type.GetInterfaces().Select(i => i.GetProperty(name)).FirstOrDefault(x => x != null);
            if (p == null) throw new MissingMemberException(type.Name, name);
            return p.GetValue(target);
        }

        static MethodInfo Method(Type type, string name)
        {
            var m = type.GetMethod(name) ?? type.GetInterfaces().Select(i => i.GetMethod(name)).FirstOrDefault(x => x != null);
            if (m == null) throw new MissingMethodException(type.Name, name);
            return m;
        }

        // Apple Music wins whenever it has a session, even paused; otherwise Windows' current session.
        static object PickSession()
        {
            var all = Call(tMgr, mgr, "GetSessions") as IEnumerable;
            if (all != null)
                foreach (var s in all)
                    if (IsAppleMusic((string)Get(tSession, s, "SourceAppUserModelId"))) return s;
            return Call(tMgr, mgr, "GetCurrentSession");
        }

        public static bool IsAppleMusic(string aumid)
        {
            return aumid != null && aumid.IndexOf("AppleMusic", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string FriendlyName(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return "";
            if (IsAppleMusic(aumid)) return "Apple Music";
            var known = new[] { "Spotify", "Chrome", "Firefox", "VLC", "Brave", "Opera" };
            foreach (var k in known)
                if (aumid.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return k;
            if (aumid.IndexOf("msedge", StringComparison.OrdinalIgnoreCase) >= 0) return "Edge";
            var name = aumid.Split('!')[0];
            name = Path.GetFileNameWithoutExtension(name);
            var us = name.IndexOf('_');
            if (us > 0) name = name.Substring(0, us);
            var dot = name.LastIndexOf('.');
            return dot >= 0 ? name.Substring(dot + 1) : name;
        }

        public static Dictionary<string, object> State()
        {
            var st = new Dictionary<string, object>();
            st["hasMedia"] = false;
            if (!Available && DateTime.UtcNow > nextInit) Init(); // retry, e.g. after a failed start at logon
            if (!Available) return st;
            lock (Gate)
            {
                try
                {
                    var s = PickSession();
                    if (s == null) return st;
                    var aumid = (string)Get(tSession, s, "SourceAppUserModelId");
                    var props = Call(tSession, s, "TryGetMediaPropertiesAsync");
                    var pb = Call(tSession, s, "GetPlaybackInfo");
                    var ctl = Get(tPlayback, pb, "Controls");
                    var tl = Call(tSession, s, "GetTimelineProperties");

                    var title = props == null ? "" : (string)Get(tProps, props, "Title") ?? "";
                    var artist = props == null ? "" : (string)Get(tProps, props, "Artist") ?? "";
                    var album = props == null ? "" : (string)Get(tProps, props, "AlbumTitle") ?? "";
                    var playing = Convert.ToInt32(Get(tPlayback, pb, "PlaybackStatus")) == 4;

                    var start = (TimeSpan)Get(tTimeline, tl, "StartTime");
                    var end = (TimeSpan)Get(tTimeline, tl, "EndTime");
                    var pos = (TimeSpan)Get(tTimeline, tl, "Position");
                    var updated = (DateTimeOffset)Get(tTimeline, tl, "LastUpdatedTime");
                    var dur = (end - start).TotalSeconds;
                    var p = (pos - start).TotalSeconds;
                    if (playing && updated.Year > 2000) p += (DateTimeOffset.Now - updated).TotalSeconds;
                    if (dur > 0) p = Math.Max(0, Math.Min(p, dur));

                    st["hasMedia"] = true;
                    st["app"] = FriendlyName(aumid);
                    st["title"] = title;
                    st["artist"] = artist;
                    st["album"] = album;
                    st["playing"] = playing;
                    st["canPrev"] = (bool)Get(tControls, ctl, "IsPreviousEnabled");
                    st["canNext"] = (bool)Get(tControls, ctl, "IsNextEnabled");
                    st["canToggle"] = (bool)Get(tControls, ctl, "IsPlayPauseToggleEnabled");
                    st["canSeek"] = dur > 0 && (bool)Get(tControls, ctl, "IsPlaybackPositionEnabled");
                    st["dur"] = Math.Round(Math.Max(dur, 0), 1);
                    st["pos"] = Math.Round(Math.Max(p, 0), 1);
                    LastAumid = aumid;
                    st["art"] = UpdateArt(props, aumid + "|" + title + "|" + artist + "|" + album);
                    if (st["art"] == null && IsAppleMusic(aumid)) StartLookup(artKey, title, artist, album);
                    if (st["art"] == null && artBytes != null) st["art"] = artKey; // lookup finished meanwhile
                }
                catch (Exception e)
                {
                    Log.Error("Media state failed", e);
                }
            }
            return st;
        }

        // Reads the thumbnail when the track changes; retries every 3 s while the player has not provided one yet.
        static string UpdateArt(object props, string trackKey)
        {
            var key = trackKey.GetHashCode().ToString("x8");
            if (key == artKey && (artBytes != null || DateTime.UtcNow < artRetryAt)) return artBytes == null ? null : key;
            var firstTry = key != artKey;
            artKey = key;
            artBytes = null;
            artRetryAt = DateTime.UtcNow.AddSeconds(3);
            try
            {
                var thumb = props == null ? null : Get(tProps, props, "Thumbnail");
                if (thumb == null) { if (firstTry) Log.Write("Artwork: player provides no thumbnail"); return null; }
                var tRef = tProps.GetProperty("Thumbnail").PropertyType;
                var ras = Call(tRef, thumb, "OpenReadAsync");
                var tRas = AsyncResult(Method(tRef, "OpenReadAsync").ReturnType);
                artType = (string)Get(tRas, ras, "ContentType");
                artBytes = ReadAll(ras, tRas);
                ((IDisposable)ras).Dispose();
                if (artBytes == null && firstTry) Log.Write("Artwork: thumbnail is empty");
            }
            catch (Exception e)
            {
                if (firstTry) Log.Error("Artwork failed", e);
            }
            return artBytes == null ? null : key;
        }

        static byte[] ReadAll(object ras, Type tRas)
        {
            try
            {
                using (var stream = (Stream)asStream.Invoke(null, new[] { ras }))
                using (var ms = new MemoryStream())
                {
                    stream.CopyTo(ms);
                    return ms.Length > 0 && ms.Length < 8 * 1024 * 1024 ? ms.ToArray() : null;
                }
            }
            catch (Exception e)
            {
                Log.Error("Artwork stream failed, trying DataReader", e);
            }
            // Fallback: Windows.Storage.Streams.DataReader
            var size = Convert.ToUInt32(Math.Min(Convert.ToUInt64(Get(tRas, ras, "Size")), 8UL * 1024 * 1024));
            if (size == 0) return null;
            var tReader = Type.GetType("Windows.Storage.Streams.DataReader, Windows.Storage.Streams" + Wrt, true);
            var reader = Activator.CreateInstance(tReader, ras);
            var got = Convert.ToUInt32(Call(tReader, reader, "LoadAsync", size));
            var bytes = new byte[got];
            Method(tReader, "ReadBytes").Invoke(reader, new object[] { bytes });
            ((IDisposable)reader).Dispose();
            return bytes.Length > 0 ? bytes : null;
        }

        // Fallback when Apple Music gives Windows no cover: Apple's public iTunes Search API, fixed host, no key.
        // Only artist/title/album of Apple Music tracks are sent, to Apple. Runs once per track in the background.
        static void StartLookup(string key, string title, string artist, string album)
        {
            if (lookupKey == key || string.IsNullOrEmpty(title)) return;
            lookupKey = key;
            Task.Run(() =>
            {
                try
                {
                    var bytes = Itunes.Cover(title, artist, album);
                    lock (Gate)
                        if (artKey == key && artBytes == null && bytes != null) { artBytes = bytes; artType = "image/jpeg"; }
                    if (bytes == null) Log.Write("Cover lookup: no match");
                }
                catch (Exception e) { Log.Error("Cover lookup failed", e); }
            });
        }

        public static byte[] Art(string key, out string contentType)
        {
            lock (Gate)
            {
                contentType = string.IsNullOrEmpty(artType) || !artType.StartsWith("image/") ? "image/jpeg" : artType;
                return key == artKey ? artBytes : null;
            }
        }

        public static bool Command(string action, double value)
        {
            if (!Available) return false;
            lock (Gate)
            {
                try
                {
                    var s = PickSession();
                    if (s == null) return false;
                    switch (action)
                    {
                        case "toggle": return (bool)Call(tSession, s, "TryTogglePlayPauseAsync");
                        case "next": return (bool)Call(tSession, s, "TrySkipNextAsync");
                        case "prev": return (bool)Call(tSession, s, "TrySkipPreviousAsync");
                        case "seek":
                            var tl = Call(tSession, s, "GetTimelineProperties");
                            var start = (TimeSpan)Get(tTimeline, tl, "StartTime");
                            var ticks = (start + TimeSpan.FromSeconds(Math.Max(0, value))).Ticks;
                            return (bool)Call(tSession, s, "TryChangePlaybackPositionAsync", ticks);
                    }
                }
                catch (Exception e)
                {
                    Log.Error("Command failed", e);
                }
                return false;
            }
        }
    }
}
