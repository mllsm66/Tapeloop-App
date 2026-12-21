using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Tapeloop
{
    // Windows Core Audio: default speaker volume and the Apple Music entry in the volume mixer.
    static class Audio
    {
        static Guid NoContext = Guid.Empty;

        public static float? SystemVolume()
        {
            return WithEndpoint(ep => { float v; ep.GetMasterVolumeLevelScalar(out v); return (float?)v; });
        }

        public static bool SetSystemVolume(float v)
        {
            return WithEndpoint(ep => { ep.SetMasterVolumeLevelScalar(Clamp(v), ref NoContext); return (float?)1f; }) != null;
        }

        static DateTime nextSetLog;

        // Volume-mixer level of Apple Music (an active session wins), null when it has no audio session.
        public static float? AppleMusicVolume()
        {
            float? any = null, active = null;
            ForEachAppleMusicSession((sv, state) =>
            {
                float v;
                sv.GetMasterVolume(out v);
                if (any == null) any = v;
                if (state == 1 && active == null) active = v;
            });
            return active ?? any;
        }

        public static bool SetAppleMusicVolume(float v)
        {
            var info = new List<string>();
            ForEachAppleMusicSession((sv, state) =>
            {
                sv.SetMasterVolume(Clamp(v), ref NoContext);
                float back;
                sv.GetMasterVolume(out back);
                info.Add("state " + state + " -> " + back.ToString("0.00"));
            });
            if (DateTime.UtcNow > nextSetLog) // diagnostics, at most every 10 s
            {
                nextSetLog = DateTime.UtcNow.AddSeconds(10);
                Log.Write("Apple Music volume " + v.ToString("0.00") + ": " + info.Count + " session(s) [" + string.Join(", ", info) + "]");
            }
            return info.Count > 0;
        }

        static float Clamp(float v)
        {
            return float.IsNaN(v) ? 0f : Math.Max(0f, Math.Min(1f, v));
        }

        static IMMDevice DefaultDevice(out IMMDeviceEnumerator en)
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice dev;
            en.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out dev);
            return dev;
        }

        static float? WithEndpoint(Func<IAudioEndpointVolume, float?> f)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            object o = null;
            try
            {
                dev = DefaultDevice(out en);
                var iid = typeof(IAudioEndpointVolume).GUID;
                dev.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out o);
                return f((IAudioEndpointVolume)o);
            }
            catch (Exception e)
            {
                Log.Error("Endpoint volume failed", e);
                return null;
            }
            finally
            {
                Release(o); Release(dev); Release(en);
            }
        }

        static void ForEachAppleMusicSession(Action<ISimpleAudioVolume, int> f)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            object mgrObj = null;
            IAudioSessionEnumerator sessions = null;
            try
            {
                dev = DefaultDevice(out en);
                var iid = typeof(IAudioSessionManager2).GUID;
                dev.Activate(ref iid, 23, IntPtr.Zero, out mgrObj);
                ((IAudioSessionManager2)mgrObj).GetSessionEnumerator(out sessions);
                int count;
                sessions.GetCount(out count);
                for (var i = 0; i < count; i++)
                {
                    object ctl = null;
                    try
                    {
                        sessions.GetSession(i, out ctl);
                        uint pid;
                        ((IAudioSessionControl2)ctl).GetProcessId(out pid);
                        if (pid == 0 || !IsAppleMusicProcess((int)pid)) continue;
                        int state;
                        ((IAudioSessionControl2)ctl).GetState(out state);
                        if (state != 2) f((ISimpleAudioVolume)ctl, state); // 2 = expired session
                    }
                    catch (Exception) { /* session vanished meanwhile */ }
                    finally { Release(ctl); }
                }
            }
            catch (Exception e)
            {
                Log.Error("Session volume failed", e);
            }
            finally
            {
                Release(sessions); Release(mgrObj); Release(dev); Release(en);
            }
        }

        // Apple Music audio may come from a helper process of its Store package, so match the package path too.
        static bool IsAppleMusicProcess(int pid)
        {
            var name = ProcessName(pid);
            return name.StartsWith("AppleMusic", StringComparison.OrdinalIgnoreCase) ||
                   ProcessPath(pid).IndexOf("AppleInc.AppleMusic", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string ProcessName(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) return p.ProcessName; }
            catch (Exception) { return ""; }
        }

        static string ProcessPath(int pid)
        {
            var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                var size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : "";
            }
            finally { CloseHandle(h); }
        }

        static DateTime nextDump;

        // Diagnostics: list every audio session once a minute while Apple Music plays but no session matched.
        public static void DumpSessionsIfMissing()
        {
            if (DateTime.UtcNow < nextDump) return;
            nextDump = DateTime.UtcNow.AddSeconds(60);
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            object mgrObj = null;
            IAudioSessionEnumerator sessions = null;
            var lines = new List<string>();
            try
            {
                dev = DefaultDevice(out en);
                var iid = typeof(IAudioSessionManager2).GUID;
                dev.Activate(ref iid, 23, IntPtr.Zero, out mgrObj);
                ((IAudioSessionManager2)mgrObj).GetSessionEnumerator(out sessions);
                int count;
                sessions.GetCount(out count);
                for (var i = 0; i < count; i++)
                {
                    object ctl = null;
                    try
                    {
                        sessions.GetSession(i, out ctl);
                        uint pid;
                        int state;
                        ((IAudioSessionControl2)ctl).GetProcessId(out pid);
                        ((IAudioSessionControl2)ctl).GetState(out state);
                        var path = ProcessPath((int)pid);
                        lines.Add("pid " + pid + " " + ProcessName((int)pid) + " state " + state + " " +
                                  (path.Length > 90 ? "…" + path.Substring(path.Length - 90) : path));
                    }
                    catch (Exception e) { lines.Add("session " + i + ": " + e.GetBaseException().Message); }
                    finally { Release(ctl); }
                }
            }
            catch (Exception e) { Log.Error("Session dump failed", e); }
            finally { Release(sessions); Release(mgrObj); Release(dev); Release(en); }
            Log.Write("No Apple Music audio session. Sessions: " + string.Join(" | ", lines));
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(int access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        static void Release(object o)
        {
            if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }

        // COM declarations: every method up to the last one used, in vtable order.
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr notify);
            void UnregisterControlChangeNotify(IntPtr notify);
            void GetChannelCount(out uint count);
            void SetMasterVolumeLevel(float levelDb, ref Guid context);
            void SetMasterVolumeLevelScalar(float level, ref Guid context);
            void GetMasterVolumeLevel(out float levelDb);
            void GetMasterVolumeLevelScalar(out float level);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            void GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
            void GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
            void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            void GetCount(out int count);
            void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        }

        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            void GetState(out int state);
            void GetDisplayName(out IntPtr name);
            void SetDisplayName(IntPtr name, ref Guid context);
            void GetIconPath(out IntPtr path);
            void SetIconPath(IntPtr path, ref Guid context);
            void GetGroupingParam(out Guid param);
            void SetGroupingParam(ref Guid param, ref Guid context);
            void RegisterAudioSessionNotification(IntPtr client);
            void UnregisterAudioSessionNotification(IntPtr client);
            void GetSessionIdentifier(out IntPtr id);
            void GetSessionInstanceIdentifier(out IntPtr id);
            void GetProcessId(out uint pid);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleAudioVolume
        {
            void SetMasterVolume(float level, ref Guid context);
            void GetMasterVolume(out float level);
        }
    }
}
