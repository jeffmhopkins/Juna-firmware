// The work behind each button. Runs on its own thread; everything the person sees goes through IUi.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace JunaUpdater
{
    public interface IUi
    {
        void Step(string text);                             // what is happening now
        void Progress(int percent);                         // -1: unknown
        void Log(string text);
        void Cancellable(bool yes);                         // whether the Cancel button (and closing) is allowed right now
        bool Cancelled { get; }
        bool Ask(string title, string text, string yes, string no);
        bool EditSettings(SettingsLog s, bool babble);      // false: closed without saving
    }

    public sealed class BackupFile
    {
        public string Path; public byte[] Data; public ImageInfo Info; public DateTime When;
    }

    public static class Backups
    {
        public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Juna");
        public static string Second = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Juna", "backups");

        // Every readable backup, the maker's firmware before modified ones, newest first; a copy in the second folder is listed only if the first one is gone.
        public static List<BackupFile> All()
        {
            var r = new List<BackupFile>(); var seen = new HashSet<string>();
            foreach (string dir in new[] { Folder, Second })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*.bin"))
                {
                    try
                    {
                        if (new FileInfo(f).Length != Flash.AppSize) continue;
                        byte[] d = File.ReadAllBytes(f);
                        ImageInfo i = Image.Inspect(d);
                        if (i.Runnable && seen.Add(Image.Sha(d))) r.Add(new BackupFile { Path = f, Data = d, Info = i, When = File.GetLastWriteTime(f) });
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            return r.OrderBy(delegate(BackupFile b) { return b.Info.Kind == ImageKind.Maker ? 0 : 1; }).ThenByDescending(delegate(BackupFile b) { return b.When; }).ToList();
        }

        // Saves it in both folders and reads both back. A backup that is already there is kept, never overwritten.
        public static string Save(byte[] flash, ImageInfo info, out bool existed)
        {
            string name = null; existed = false;
            string sha = Image.Sha(flash);
            foreach (string dir in new[] { Folder, Second })
            {
                Directory.CreateDirectory(dir);
                string have = null;
                foreach (string f in Directory.GetFiles(dir, "*.bin"))
                    if (new FileInfo(f).Length == flash.Length && Image.Sha(File.ReadAllBytes(f)) == sha) have = f;
                if (dir == Folder) existed = have != null;
                if (have == null)
                {
                    string kind = info.Kind == ImageKind.Maker ? "Yuna " + info.Version + " backup" : "Juna backup";
                    string stem = name != null ? Path.GetFileNameWithoutExtension(name) : kind + " " + DateTime.Now.ToString("yyyy-MM-dd HHmm");
                    have = Path.Combine(dir, stem + ".bin");
                    for (int n = 2; File.Exists(have); n++) have = Path.Combine(dir, stem + " (" + n + ").bin");
                    using (var s = new FileStream(have, FileMode.CreateNew, FileAccess.Write)) { s.Write(flash, 0, flash.Length); s.Flush(true); }
                    if (Image.Sha(File.ReadAllBytes(have)) != sha) throw new UpdaterException("The backup file could not be saved correctly: " + have);
                }
                if (name == null) name = have;
            }
            return name;
        }
    }

    public sealed class Engine
    {
        readonly IUi ui;
        public Func<List<Found>> Running = Usb.Running, Loaders = Usb.Loaders;
        public Func<Found, Dfu> Open = OpenLoader;
        public int RestartWait = 25000;
        public Engine(IUi u) { ui = u; }

        public const string BootHelp = "Unplug the USB cable from Yuna. Hold the small BOOT button on her back, between the card slot and the USB-C port. Keep holding it while you plug the cable back in, then let go. Her screen stays blank.";

        // Connects, runs `work`, and if that stops before anything was written starts her again as she was.
        string With(bool changesFirmware, Func<Dfu, string> work)
        {
            startable = false;
            using (Dfu d = Connect(changesFirmware))
            {
                try { return work(d); }
                catch (Exception)
                {
                    if (startable) try { d.Leave(); } catch (UpdaterException) { }
                    throw;
                }
            }
        }
        bool startable;                                     // complete firmware seen, nothing written yet

        // ── the buttons ──
        public string Update(byte[] image, string name)
        {
            string no = Image.WhyNot(image);
            if (no != null) throw new UpdaterException(no);
            return With(true, delegate(Dfu d)
            {
                byte[] now = Backup(d);
                if (Image.StartsWith(now, image) && Image.AllFF(now, image.Length, RoundUp(image.Length, Flash.Sector) - image.Length))
                {
                    Restart(d, null);
                    return name + " is already installed. Nothing was changed.";
                }
                Install(d, image, RoundUp(image.Length, Flash.Sector) / Flash.Sector);
                return name + " is installed and checked." + Restart(d, image);
            });
        }
        public string Restore(byte[] image, string name)
        {
            string no = Image.WhyNot(image);
            if (no != null) throw new UpdaterException(no);
            return With(true, delegate(Dfu d)
            {
                byte[] now = Backup(d);
                if (Image.Same(now, Image.PadTo(image, Flash.AppSize))) { Restart(d, null); return name + " is already on Yuna. Nothing was changed."; }
                Install(d, image, Flash.AppSectors);
                return name + " is back on Yuna, and checked." + Restart(d, image);
            });
        }
        public string BackUpOnly()
        {
            return With(false, delegate(Dfu d)
            {
                byte[] now = Backup(d);
                bool any = Image.Inspect(now).Runnable;
                Restart(d, null);
                return any ? "The backup is saved in " + Backups.Folder + ". Nothing on Yuna was changed." : "There is no complete firmware on Yuna to back up. Nothing was changed.";
            });
        }
        public string Settings()
        {
            return With(false, delegate(Dfu d)
            {
                ui.Step("Reading Yuna's settings...");
                ui.Cancellable(true);
                const int Head = 3 * Flash.Sector;          // enough for the firmware itself
                byte[] fw = Read(d, Flash.Base, Head, 0, 60);
                ImageInfo info = Image.Inspect(fw);
                startable = info.Runnable;
                if (!info.Runnable || !info.Menu)
                {
                    Restart(d, null);
                    throw new UpdaterException("These settings need Juna. Yuna has " + info.Name + " on her now, so install Juna first with the Update button. Nothing was changed.");
                }
                byte[] b1 = Read(d, Flash.Log1, Flash.Sector, 60, 80), b2;
                b2 = Read(d, Flash.Log2, Flash.Sector, 80, 100);
                SettingsLog s = SettingsLog.Read(b1, b2);
                if (!ui.EditSettings(s, info.Babble)) { Restart(d, null); return "Settings were not changed."; }
                ui.Cancellable(false);
                ui.Step("Saving the settings...");
                uint at; bool erase;
                byte[] rec = s.Append(out at, out erase);
                if (erase) d.Erase(Flash.Log1);
                d.Write(at, rec, 0, rec.Length);
                if (!Image.Same(d.Read(at, rec.Length, null), rec)) throw new UpdaterException("The settings were not stored correctly. Yuna's firmware is fine. Please try again.");
                ui.Log("Settings stored.");
                return "Saved. Yuna starts with these settings from now on." + Restart(d, fw);
            });
        }

        // ── getting her into update mode ──
        void Check() { if (ui.Cancelled) throw new CancelledException(); }
        void Pause(int ms) { for (int t = 0; t < ms; t += 100) { Check(); Thread.Sleep(100); } }

        Dfu Connect(bool changesFirmware)
        {
            ui.Cancellable(true); ui.Progress(-1);
            bool asked = false;
            int missing = 0;
            while (true)
            {
                Check();
                List<Found> l = Loaders();
                if (l.Count > 1) throw new UpdaterException("More than one device is in update mode. Unplug the others and try again. Nothing was changed.");
                if (l.Count == 1) return Loader(l[0].Id);
                List<Found> r = Running();
                if (r.Count == 0) asked = false;            // unplugged and back: ask her again
                if (r.Count > 1) throw new UpdaterException("More than one Yuna is connected. Unplug the others and try again. Nothing was changed.");
                if (r.Count == 1 && !asked)
                {
                    asked = true; missing = 0;
                    if (!SwitchToLoader(r[0], changesFirmware)) ui.Step("Yuna did not switch to update mode by herself. " + BootHelp);
                    continue;
                }
                if (!asked && missing == 0) ui.Step("Waiting for Yuna. Connect her to this computer with a USB-C data cable.");
                if (!asked && missing == 20) ui.Step("Still waiting for Yuna. Try another cable or USB port, because some cables only charge. If that does not help: " + BootHelp);
                missing++;
                Pause(500);
            }
        }

        // She is running: ask her over her serial port to restart into update mode (the console's 'b' key).
        bool SwitchToLoader(Found f, bool changesFirmware)
        {
            ui.Step("Yuna found. Switching her to update mode...");
            using (PrepareCard(changesFirmware))
            {
                try
                {
                    using (var port = new YunaConsole(f.Port))
                    {
                        // Her start-up report ends with the list of keys. Press nothing unless it offers this one.
                        string seen = Listen(port, 10000);
                        if (!seen.Contains(DfuKey)) { port.Write('h'); seen = Listen(port, 4000); }
                        if (!seen.Contains(DfuKey)) { ui.Log("No answer on " + f.Port + "."); return false; }
                        Match m = Report.Match(seen);
                        if (m.Success) ui.Log("Yuna says: " + m.Groups[1].Value + " v" + m.Groups[2].Value);
                        Check();
                        port.Write('b');
                    }
                }
                catch (IOException e) { ui.Log(f.Port + " " + e.Message); }
                for (int i = 0; i < 150; i++) { Pause(200); if (Loaders().Count > 0) return true; }
                return false;
            }
        }
        const string DfuKey = "b reboot into DFU";
        static readonly Regex Report = new Regex(@"([^\r\n]+?) v(\d+\.\d+\.\d+) \(");
        string Listen(YunaConsole p, int ms)
        {
            var s = new StringBuilder(); var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < ms && s.ToString().IndexOf(DfuKey, StringComparison.Ordinal) < 0) { Check(); s.Append(p.Read()); }
            return s.ToString();
        }

        // Her card is a drive on this computer. Set a waiting YUNA.UPD aside (she would install it over the new firmware),
        // and make sure nothing is being written when she restarts.
        Card PrepareCard(bool changesFirmware)
        {
            Card c = null;
            for (int i = 0; i < 16; i++) { c = Card.Find(); if (c != null && c.Ready) break; Pause(500); }
            if (c == null) { ui.Log("Her card is not showing as a drive."); return null; }
            if (c.Ready && changesFirmware)
            {
                string upd = Path.Combine(c.Root, "YUNA.UPD");
                try
                {
                    if (File.Exists(upd))
                    {
                        string to = Path.Combine(c.Root, "YUNA-UPD.OFF");
                        for (int n = 2; File.Exists(to); n++) to = Path.Combine(c.Root, "YUNAUPD" + n + ".OFF");
                        File.Move(upd, to);
                        ui.Log("Renamed YUNA.UPD on her card to " + Path.GetFileName(to) + ", so that it cannot replace the new firmware.");
                    }
                }
                catch (Exception e)
                {
                    if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                    throw new UpdaterException("The file YUNA.UPD on Yuna's card (" + c.Root + ") could not be renamed. Delete it yourself, then try again. Nothing on Yuna was changed.");
                }
            }
            while (c.Ready && !c.Lock())
                if (!ui.Ask("Yuna's card is in use", "Something on this computer is using Yuna's card (drive " + c.Root.Substring(0, 2) + "). Let any copying finish, and close files and windows that are open on it.", "Try again", "Cancel"))
                    throw new CancelledException();
            return c;
        }

        Dfu Loader(string id)
        {
            ui.Step("Yuna is in update mode.");
            Found f = null;
            for (int i = 0; i < 12; i++)                    // Windows may still be setting it up
            {
                f = Loaders().Find(delegate(Found x) { return x.Id == id; });
                if (f != null && f.Path != null) break;
                Pause(500);
            }
            if (f == null) throw new LostException("Yuna was disconnected. Nothing was changed.");
            for (int tries = 0; f.Path == null; tries++)
            {
                if (tries == 2) throw new UpdaterException("Windows could not set up its driver for Yuna's update mode. Unplug her, restart the computer and try again. Nothing was changed.");
                ui.Step("Windows needs to set up its built-in USB driver, once. Choose Yes when it asks for permission.");
                try
                {
                    var psi = new ProcessStartInfo(typeof(Engine).Assembly.Location, "--install-driver \"" + id + "\"") { UseShellExecute = true, Verb = "runas" };
                    using (Process p = Process.Start(psi))
                    {
                        if (!p.WaitForExit(180000)) throw new UpdaterException("Setting up the driver took too long. Restart the computer and try again. Nothing was changed.");
                        ui.Log("Driver setup finished (" + p.ExitCode + ").");
                    }
                }
                catch (System.ComponentModel.Win32Exception e)
                {
                    if (e.NativeErrorCode != 1223) throw;   // 1223: No was chosen
                    if (!ui.Ask("Permission needed", "Without this driver Windows cannot reach Yuna's update mode. It is Windows' own driver and is set up only once.", "Ask again", "Cancel")) throw new CancelledException();
                    tries--;
                }
                for (int i = 0; i < 20; i++)
                {
                    f = Loaders().Find(delegate(Found x) { return x.Id == id; });
                    if (f == null) throw new LostException("Yuna was disconnected. Nothing was changed.");
                    if (f.Path != null) break;
                    Pause(500);
                }
            }
            return Open(f);
        }
        static Dfu OpenLoader(Found f)
        {
            var p = new WinUsbPipe(f.Path);
            try
            {
                // An STM32H743: 128 KB sectors, at least the eight of bank 1. Anything else is not Yuna.
                if (!Regex.IsMatch(p.Layout, @"^@Internal Flash\s*/0x08000000/\s*0*(8|16)\*128K[a-g]"))
                    throw new UpdaterException("The device in update mode is not Yuna (it reports \"" + p.Layout + "\"). Unplug it. Nothing was changed.");
                return new Dfu(p, p.TransferSize);
            }
            catch { p.Dispose(); throw; }
        }

        // ── reading and writing ──
        static int RoundUp(int n, int to) { return (n + to - 1) / to * to; }
        byte[] Read(Dfu d, uint at, int length, int from, int to)
        {
            return d.Read(at, length, delegate(int done) { ui.Progress(from + (int)((long)(to - from) * done / length)); Check(); });
        }

        // Reads the firmware twice, and saves it if it is a complete one that has not been saved before.
        byte[] Backup(Dfu d)
        {
            ui.Cancellable(true);
            ui.Step("Backing up the firmware that is on Yuna now...");
            byte[] a = Read(d, Flash.Base, Flash.AppSize, 0, 50);
            startable = Image.Inspect(a).Runnable;
            byte[] b = Read(d, Flash.Base, Flash.AppSize, 50, 100);
            if (!Image.Same(a, b)) throw new UpdaterException("Two readings of Yuna's firmware differ, so the backup cannot be trusted. Try another USB cable or port. Nothing was changed.");
            ImageInfo i = Image.Inspect(a);
            ui.Log("On Yuna now: " + i.Name + ".");
            if (i.Kind == ImageKind.Unknown) throw new UpdaterException("The device in update mode does not have Yuna's firmware on it, so it may be something else. Unplug it if it is not Yuna. Nothing was changed.");
            if (i.Kind == ImageKind.Blank && !ui.Ask("Is this Yuna?", "The device in update mode is empty. That is normal only if an earlier install on Yuna was interrupted.", "Yes, continue", "Cancel")) throw new CancelledException();
            if (!i.Runnable) { ui.Log("There is nothing complete to back up."); return a; }
            bool existed; string f = Backups.Save(a, i, out existed);
            ui.Log((existed ? "Already backed up: " : "Backup saved and checked: ") + f);
            return a;
        }

        // The first block goes in last: until the very end an interrupted install is recognisable, and never half-runs.
        void Install(Dfu d, byte[] image, int sectors)
        {
            Check();
            ui.Cancellable(false);
            startable = false;
            byte[] all = Image.PadTo(image, sectors * Flash.Sector);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    ui.Step("Installing. Do not unplug Yuna.");
                    for (int s = 0; s < sectors; s++) { d.Erase(Flash.Base + (uint)(s * Flash.Sector)); ui.Progress(20 * (s + 1) / sectors); }
                    int len = RoundUp(image.Length, 1024);
                    for (int at = 1024; at < len; at += 1024)
                    {
                        if (!Image.AllFF(all, at, 1024)) d.Write(Flash.Base + (uint)at, all, at, 1024);
                        ui.Progress(20 + (int)(50L * at / len));
                    }
                    d.Write(Flash.Base, all, 0, 1024);
                    ui.Step("Checking what was written. Do not unplug Yuna.");
                    byte[] back = d.Read(Flash.Base, all.Length, delegate(int done) { ui.Progress(70 + (int)(30L * done / all.Length)); });
                    if (Image.Same(back, all)) { ui.Log("Every byte checked."); return; }
                    if (attempt == 3) throw new UpdaterException("The firmware on Yuna does not match after three tries. " + Interrupted);
                    ui.Log("The check found a difference. Writing again.");
                }
                catch (LostException e) { throw new UpdaterException(e.Message + "\n\n" + Interrupted); }
            }
        }
        const string Interrupted = "The install did not finish, so Yuna will not start yet. This can be fixed, because her update mode cannot be overwritten. " + BootHelp + " Then click the same button again.";

        // Starts her and listens to what she reports. Returns a sentence to add to the result.
        string Restart(Dfu d, byte[] image)
        {
            ui.Cancellable(false);
            startable = false;
            ui.Step("Restarting Yuna..."); ui.Progress(-1);
            try { d.Leave(); } catch (UpdaterException) { }
            d.Dispose();
            const string Manual = " Unplug the USB cable and plug it in again to start her.";
            var w = Stopwatch.StartNew();
            while (Running().Count == 0) { if (w.ElapsedMilliseconds > RestartWait) return Manual; Thread.Sleep(300); }
            if (image == null) return "";
            Found f = Running().FirstOrDefault();
            string seen = "";
            for (int i = 0; i < 5 && f != null && seen.Length == 0; i++)
            {
                try { using (var p = new YunaConsole(f.Port)) seen = Listen(p, 10000); }
                catch (IOException) { }
                if (seen.Length == 0) Thread.Sleep(1000);
            }
            Match m = Report.Match(seen);
            if (!m.Success) return " She restarted, but did not report her version.";
            ui.Log("Yuna says: " + m.Groups[1].Value + " v" + m.Groups[2].Value);
            ImageInfo want = Image.Inspect(image);
            bool juna = m.Groups[1].Value.IndexOf("String lights", StringComparison.Ordinal) >= 0;
            if (juna != (want.Kind == ImageKind.Modified) || m.Groups[2].Value != want.Version)
                return " But she started with different firmware (" + m.Groups[1].Value + " " + m.Groups[2].Value + "). A YUNA.UPD file on her card probably replaced it: delete that file and install again.";
            return " She restarted and reports the right version. Eject her drive if one appeared, unplug her, and put her back with the case still off.";
        }
    }
}
