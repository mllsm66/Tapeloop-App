using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Tapeloop")]
[assembly: System.Reflection.AssemblyProduct("Tapeloop")]

namespace Tapeloop
{
    static class Program
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static readonly string DataDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tapeloop");

        [STAThread]
        static int Main(string[] args)
        {
            bool first;
            using (new Mutex(true, "Tapeloop.SingleInstance", out first))
            {
                if (!first) { OpenPairPage(); return 0; }
                Pairing.Load();
                Task.Run(() => Media.Init()); // WinRT from an MTA thread, off the UI thread
                try { Server.Start(); }
                catch (Exception e)
                {
                    Log.Write(e.Message);
                    if (args.Contains("--headless")) return 1;
                    MessageBox.Show("Tapeloop konnte nicht starten:\n" + e.Message, "Tapeloop",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                if (args.Contains("--headless")) { Thread.Sleep(Timeout.Infinite); return 0; } // test mode
                if (!args.Contains("--autostart") && Pairing.DeviceCount == 0) OpenPairPage(); // e.g. right after setup
                RunTray();
            }
            return 0;
        }

        static void RunTray()
        {
            Application.EnableVisualStyles();
            var menu = new ContextMenuStrip();
            var address = new ToolStripMenuItem(Server.LanUrl()) { Enabled = false };
            var autostart = new ToolStripMenuItem("Mit Windows starten") { Checked = AutostartEnabled() };
            menu.Items.Add(address);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("iPhone koppeln …", null, (s, e) => OpenPairPage());
            menu.Items.Add("Alle iPhones abmelden", null, (s, e) =>
            {
                if (MessageBox.Show("Alle gekoppelten iPhones abmelden? Sie müssen danach neu gekoppelt werden.",
                        "Tapeloop", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                    Pairing.ForgetAll();
            });
            menu.Items.Add(autostart);
            menu.Items.Add("Protokoll öffnen", null, (s, e) =>
            {
                var file = Path.Combine(DataDir, "log.txt");
                if (!File.Exists(file)) Log.Write("Protokoll angelegt");
                try { Process.Start("notepad.exe", "\"" + file + "\""); } catch (Exception ex) { Log.Error("Opening log failed", ex); }
            });
            autostart.Click += (s, e) => { SetAutostart(!autostart.Checked); autostart.Checked = AutostartEnabled(); };
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Beenden", null, (s, e) => Application.Exit());
            menu.Opening += (s, e) => address.Text = Server.LanUrl();

            using (var icon = new NotifyIcon
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath),
                Text = "Tapeloop",
                ContextMenuStrip = menu,
                Visible = true
            })
            {
                icon.DoubleClick += (s, e) => OpenPairPage();
                if (!Server.LanEnabled)
                    icon.ShowBalloonTip(8000, "Tapeloop",
                        "Nur auf diesem PC erreichbar. Bitte Tapeloop neu installieren, damit das iPhone zugreifen kann.",
                        ToolTipIcon.Warning);
                else if (Pairing.DeviceCount == 0)
                    icon.ShowBalloonTip(5000, "Tapeloop", "Doppelklick auf das Symbol, um ein iPhone zu koppeln.",
                        ToolTipIcon.Info);
                Application.Run();
                icon.Visible = false;
            }
        }

        static void OpenPairPage()
        {
            try { Process.Start("http://localhost:" + Server.Port + "/pair.html"); }
            catch (Exception e) { Log.Write("Opening browser failed: " + e.Message); }
        }

        static bool AutostartEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue("Tapeloop") != null;
        }

        static void SetAutostart(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue("Tapeloop", "\"" + Application.ExecutablePath + "\" --autostart");
                else k.DeleteValue("Tapeloop", false);
            }
        }
    }

    static class Log
    {
        static readonly object Gate = new object();

        // Reflection wraps errors in TargetInvocationException; log the real cause.
        public static void Error(string context, Exception e)
        {
            var b = e.GetBaseException();
            Write(context + ": " + b.GetType().Name + ": " + b.Message);
        }

        public static void Write(string msg)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Program.DataDir);
                    var file = Path.Combine(Program.DataDir, "log.txt");
                    if (File.Exists(file) && new FileInfo(file).Length > 256 * 1024) File.Delete(file);
                    File.AppendAllText(file, DateTime.Now.ToString("s") + " " + msg + Environment.NewLine);
                }
                catch (Exception) { /* logging must never crash the app */ }
            }
        }
    }
}
