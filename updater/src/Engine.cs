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
    public enum Stage { Wait, Boot, Connect, Loader, BackUp, Read, Install, Check, Save, Restart }     // what is happening, in this order; Loader: she is in update mode, from here to the restart
    public interface IUi
    {
        void Step(Stage at, string text);                   // what is happening now
        void NotDone(Stage s);                              // a step that began turned out not to be possible, or needed
        void Progress(int percent);                         // -1: unknown
        void Log(string text);
        void Cancellable(bool yes);                         // whether the Cancel button (and closing) is allowed right now
        bool Cancelled { get; }
        void Front();                                       // bring the window to the front: Windows is about to ask something
        bool Ask(string title, string text, string yes, string no);
        bool EditSettings(SettingsLog s, bool babble);      // false: closed without saving
    }

    public sealed class BackupFile
    {
        public string Path; public byte[] Data; public ImageInfo Info; public DateTime When;
    }

    public static class Backups
    {
        public static string Folder = Path.Combine(Documents(), "Juna");
        public static string Second = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Juna", "backups");

        static string Documents()                           // empty when Windows has lost track of the folder
        {
            string d = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return d.Length > 0 ? d : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        // Every readable backup, the maker's firmware first and oldest first (that is what she came with), then modified ones; a copy in the second folder is listed only if the first one is gone.
        public static List<BackupFile> All()
        {
            var r = new List<BackupFile>(); var seen = new HashSet<string>();
            foreach (string dir in new[] { Folder, Second })
            {
                foreach (string f in Files(dir, "*.bin"))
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
            return r.OrderBy(delegate(BackupFile b) { return b.Info.Kind == ImageKind.Maker ? 0 : 1; })
                    .ThenBy(delegate(BackupFile b) { return b.Info.Kind == ImageKind.Maker ? b.When.Ticks : -b.When.Ticks; }).ToList();
        }

        static string[] Files(string dir, string pattern)
        {
            try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : new string[0]; }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }
        static bool Holds(string f, int length, string sha)     // an old file that cannot be read (offline in OneDrive) is just not the one
        {
            try { return new FileInfo(f).Length == length && Image.Sha(File.ReadAllBytes(f)) == sha; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        // Saves it in both folders and reads both back. A backup that is already there is kept, never overwritten.
        // Incomplete firmware is saved under another extension, so it is never offered for restoring.
        public static string Save(byte[] flash, ImageInfo info, bool complete, out bool existed)
        {
            try { return SaveBoth(flash, info, complete, out existed); }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                throw new UpdaterException("The backup could not be saved: " + e.Message + " Check that the disk is not full and that Windows Security (Controlled folder access) allows this program. Nothing on Yuna was changed.");
            }
        }
        static string SaveBoth(byte[] flash, ImageInfo info, bool complete, out bool existed)
        {
            string ext = complete ? ".bin" : ".partial";
            string name = null; existed = false;
            string sha = Image.Sha(flash);
            foreach (string dir in new[] { Folder, Second })
            {
                Directory.CreateDirectory(dir);
                string have = null;
                foreach (string f in Files(dir, "*" + ext)) if (Holds(f, flash.Length, sha)) have = f;
                if (dir == Folder) existed = have != null;
                if (have == null)
                {
                    string kind = !complete ? "Incomplete" : info.Kind == ImageKind.Maker ? "Yuna " + info.Version + " backup" : "Juna backup";
                    string stem = name != null ? Path.GetFileNameWithoutExtension(name) : kind + " " + DateTime.Now.ToString("yyyy-MM-dd HHmm");
                    have = Path.Combine(dir, stem + ext);
                    for (int n = 2; File.Exists(have); n++) have = Path.Combine(dir, stem + " (" + n + ")" + ext);
                    using (var s = new FileStream(have, FileMode.CreateNew, FileAccess.Write)) { s.Write(flash, 0, flash.Length); s.Flush(true); }
                    if (Image.Sha(File.ReadAllBytes(have)) != sha) throw new UpdaterException("The backup file could not be saved correctly: " + have);
                }
                if (name == null) name = have;
            }
            return name;
        }
    }

    // Remembers that an install was begun and not finished. Only ever set once a backup is safe or the person has said that
    // this is Yuna. It is a hint, not an identity: this chip's loader reports the same serial number on every chip of its kind.
    public static class Marker
    {
        public const string Unreadable = "unreadable";      // the last attempt could not even read the chip
        static string File_(string serial) { return Path.Combine(Path.GetDirectoryName(Backups.Second), "unfinished-" + Regex.Replace(serial, "[^A-Za-z0-9]", "") + ".txt"); }
        public static string Get(string serial) { try { string f = File_(serial); return File.Exists(f) ? File.ReadAllText(f) : null; } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } }
        public static void Set(string serial, string text)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(File_(serial))); File.WriteAllText(File_(serial), text); }
            catch (Exception e) { if (e is IOException || e is UnauthorizedAccessException) throw new UpdaterException("This computer does not let the program save its files: " + e.Message + " Nothing on Yuna was changed."); throw; }
        }
        public static void Clear(string serial) { try { File.Delete(File_(serial)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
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
            startable = touched = inLoader = false; whole = true; serial = "";
            using (Dfu d = Connect(changesFirmware))
            {
                try { return work(d); }
                catch (Exception)
                {
                    if (startable && !touched) try { d.Leave(); } catch (UpdaterException) { }
                    throw;
                }
            }
        }
        bool startable;                                     // her own firmware can be started again
        bool touched;                                       // erasing has begun
        bool inLoader;                                      // she is in update mode, with a blank screen
        string serial = "";
        bool whole = true;                                  // the firmware found on her is a complete backup, as far as can be told
        public bool Doubt;                                  // it went through, but the result is not what was asked for
        // To add to a message when the work stopped early.
        public string AfterStop { get { return inLoader && !touched ? " If her screen stays blank, unplug the USB cable and plug it in again to start her." : ""; } }

        // ── the buttons ──
        public string Update(byte[] image, string name)
        {
            string no = Image.WhyNot(image);
            if (no != null) throw new UpdaterException(no);
            return With(true, delegate(Dfu d)
            {
                byte[] now = Backup(d, true);
                if (now == null) ui.NotDone(Stage.BackUp);
                if (now != null && Image.StartsWith(now, image) && Image.AllFF(now, image.Length, RoundUp(image.Length, Flash.Sector) - image.Length))
                {
                    Marker.Clear(serial);
                    return name + " is already installed. Nothing was changed." + Restart(d, null);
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
                byte[] now = Backup(d, true);
                if (now == null) ui.NotDone(Stage.BackUp);
                if (now != null && Image.Same(now, Image.PadTo(image, Flash.AppSize))) { Marker.Clear(serial); return name + " is already on Yuna. Nothing was changed." + Restart(d, null); }
                Install(d, image, Flash.AppSectors);
                return name + " is back on Yuna, and checked." + Restart(d, image);
            });
        }
        public string BackUpOnly()
        {
            return With(false, delegate(Dfu d)
            {
                bool none = Backup(d, false) == null; Doubt = none || !whole;
                if (none) return "There is no complete firmware on Yuna to back up. Nothing was changed. If an install was interrupted, click Update to finish it.";
                if (!whole) return "A copy is saved in " + Backups.Folder + " as an Incomplete file. An install was interrupted earlier, so the copy may not be complete, and Restore does not list it. Nothing on Yuna was changed." + Restart(d, null);
                return "The backup is saved in " + Backups.Folder + ". Nothing on Yuna was changed." + Restart(d, null);
            });
        }
        public string Settings()
        {
            return With(false, delegate(Dfu d)
            {
                ui.Step(Stage.Read, "Reading Yuna's settings...");
                ui.Cancellable(true);
                const int Head = 3 * Flash.Sector;          // enough for the firmware itself
                byte[] fw = Read(d, Flash.Base, Head, 0, 60);
                ImageInfo info = Image.Inspect(fw);
                startable = info.Runnable;
                if (!info.Runnable || !info.Menu)
                {
                    throw new UpdaterException("These settings need Juna. Yuna has " + info.Name + " on her now, so install Juna first with the Update button. Nothing was changed." + (info.Runnable ? Restart(d, null) : ""));
                }
                byte[] b1 = Read(d, Flash.Log1, Flash.Sector, 60, 80), b2;
                b2 = Read(d, Flash.Log2, Flash.Sector, 80, 100);
                SettingsLog s = SettingsLog.Read(b1, b2);
                if (!ui.EditSettings(s, info.Babble)) return "Settings were not changed." + Restart(d, null);
                ui.Cancellable(false);
                ui.Step(Stage.Save, "Saving the settings...");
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
            bool asked = false; cardChecked = false;
            int missing = 0;
            while (true)
            {
                Check();
                List<Found> l = Loaders();
                if (l.Count > 1) throw new UpdaterException("More than one device is in update mode. Unplug the others and try again. Nothing was changed.");
                if (l.Count == 1)
                {
                    inLoader = true; serial = l[0].Serial;
                    if (changesFirmware && !cardChecked) ui.Log("Her card was not checked. If it has a file called YUNA.UPD, delete that file, because it can replace the new firmware.");
                    return Loader(l[0].Id);
                }
                List<Found> r = Running();
                if (r.Count == 0) asked = false;            // unplugged and back: ask her again
                if (r.Count > 1) throw new UpdaterException("More than one Yuna is connected. Unplug the others and try again. Nothing was changed.");
                if (r.Count == 1 && !asked)
                {
                    asked = true; missing = 0;
                    string why = SwitchToLoader(r[0], changesFirmware);
                    if (why != null) ui.Step(Stage.Boot, why + " " + BootHelp);
                    continue;
                }
                if (!asked && missing == 0) ui.Step(Stage.Wait, "Waiting for Yuna. Connect her to this computer with a USB-C data cable.");
                if (!asked && missing == 20) ui.Step(Stage.Boot, "Still waiting for Yuna. Try another cable or USB port, because some cables only charge. If that does not help: " + BootHelp);
                missing++;
                Pause(500);
            }
        }

        // She is running: ask her over her serial port to restart into update mode (the console's 'b' key).
        // Returns null when she did, or what went wrong.
        bool cardChecked;
        string SwitchToLoader(Found f, bool changesFirmware)
        {
            ui.Step(Stage.Connect, "Yuna found. Switching her to update mode...");
            using (PrepareCard(changesFirmware))
            {
                try
                {
                    using (YunaConsole port = OpenPort(f.Port))
                    {
                        // Her start-up report ends with the list of keys. Press nothing unless it offers this one.
                        string seen = Listen(port, 10000);
                        if (!seen.Contains(DfuKey)) { port.Write('h'); seen = Listen(port, 4000); }
                        if (!seen.Contains(DfuKey)) return NoSwitch;
                        Match m = Report.Match(seen);
                        if (m.Success) ui.Log("Yuna says: " + m.Groups[1].Value + " v" + m.Groups[2].Value);
                        Check();
                        port.Write('b');
                        inLoader = true;                    // (her screen goes blank from here on)
                    }
                }
                catch (YunaConsole.OpenException e)
                {
                    ui.Log(f.Port + " " + e.Message);
                    return "Yuna's serial port (" + f.Port + ") could not be opened. Another program, such as a serial monitor, may be using it. Close it, unplug Yuna and plug her in again. Or do it by hand:";
                }
                catch (IOException e) { ui.Log(f.Port + " " + e.Message); }
                for (int i = 0; i < 150; i++) { Pause(200); if (Loaders().Count > 0) return null; }
                return NoSwitch;
            }
        }
        YunaConsole OpenPort(string name)                   // a new port can be busy for a moment
        {
            for (var w = Stopwatch.StartNew(); ; Pause(500))
                try { return new YunaConsole(name); }
                catch (YunaConsole.OpenException) { if (w.ElapsedMilliseconds > 6000) throw; }
        }
        const string NoSwitch = "Yuna did not switch to update mode by herself.";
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
            cardChecked = c.Ready;
            string drive = "drive " + c.Root.Substring(0, 2);
            for (int tries = 1; c.Ready; tries++)
            {
                Card.LockResult r = c.Lock();
                if (r == Card.LockResult.Locked) break;
                if (r == Card.LockResult.NotAllowed)        // Windows keeps us from checking, so the person has to
                {
                    if (!ui.Ask("Check Yuna's card", "This program cannot see whether Yuna's card (" + drive + ") is in use. Let any copying finish and close files that are open on it. Then continue.", "Continue", "Cancel")) throw new CancelledException();
                    break;
                }
                string more = tries < 3 ? "" : "\n\nIf this does not help, click Cancel, eject the drive in File Explorer, and put Yuna in update mode by hand. " + BootHelp + " Then click the button again.";
                if (!ui.Ask("Yuna's card is in use", "Something on this computer is using Yuna's card (" + drive + "). Let any copying finish, and close files and windows that are open on it." + more, "Try again", "Cancel")) throw new CancelledException();
            }
            return c;
        }

        Dfu Loader(string id)
        {
            ui.Step(Stage.Loader, "Yuna is in update mode.");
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
                ui.Step(Stage.Loader, "Windows needs to set up its built-in USB driver, once. Choose Yes when it asks for permission. If you see no question, click the flashing shield in the taskbar.");
                ui.Front();
                try
                {
                    var psi = new ProcessStartInfo(typeof(Engine).Assembly.Location, "--install-driver \"" + id + "\"") { UseShellExecute = true, Verb = "runas" };
                    using (Process p = Process.Start(psi))
                    {
                        for (int ms = 0; ms < 180000 && !p.WaitForExit(200); ms += 200) Check();
                        if (!p.HasExited) throw new UpdaterException("Setting up the driver took too long. Restart the computer and try again. Nothing was changed.");
                        ui.Log("Driver setup finished (" + p.ExitCode + ").");
                    }
                }
                catch (System.ComponentModel.Win32Exception e)
                {
                    if (e.NativeErrorCode != 1223)          // 1223: No was chosen
                        throw new UpdaterException("Windows did not let the driver setup start (" + e.Message + "). Copy JunaUpdater.exe to your Desktop and start it from there. Nothing was changed.");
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

        // Reads the firmware twice, and saves it if it is a complete one that has not been saved before. Null: not readable.
        //
        // Power lost in the middle of an erase or write can leave flash that reads differently each time, or that the chip
        // cannot read at all. Installing over it is the cure, so an unfinished install (Marker) must not depend on reading.
        byte[] Backup(Dfu d, bool installing)
        {
            ui.Cancellable(true);
            string unfinished = Marker.Get(serial);
            if (installing && unfinished == Marker.Unreadable && Repair()) return null;
            ui.Step(Stage.BackUp, "Backing up the firmware that is on Yuna now...");
            byte[] a, b;
            try
            {
                byte[] head = Read(d, Flash.Base, 1024, 0, 0);
                if (Image.AllFF(head, 0, Flash.Word))
                {
                    if (!installing) return null;
                    if (unfinished != null) { ui.Log("Finishing the install that was interrupted."); return null; }
                    if (!ui.Ask("Is this Yuna?", "The device in update mode has no firmware that can start. That is normal only if an earlier install on Yuna was interrupted.", "Yes, continue", "Cancel")) throw new CancelledException();
                    unfinished = ""; Marker.Set(serial, "");
                }
                else startable = Image.VectorsOk(head, Flash.AppSize);
                a = Read(d, Flash.Base, Flash.AppSize, 0, 50);
                b = Read(d, Flash.Base, Flash.AppSize, 50, 100);
            }
            catch (UpdaterException e)
            {
                if (!installing || unfinished == null) throw;
                Marker.Set(serial, Marker.Unreadable);
                throw new UpdaterException(e.Message + "\n\n" + Interrupted);
            }
            if (!Image.Same(a, b))
            {
                if (installing && unfinished != null && (!startable || Repair())) { ui.Log("The unfinished install does not read reliably. Installing over it."); return null; }
                throw new UpdaterException("Two readings of Yuna's firmware differ, so the backup cannot be trusted. Try another USB cable or port. Nothing was changed.");
            }
            ImageInfo i = Image.Inspect(a);
            ui.Log("On Yuna now: " + i.Name + ".");
            if (i.Kind == ImageKind.Unknown && (unfinished == null || !installing)) throw new UpdaterException("The device in update mode does not have Yuna's firmware on it, so it may be something else. Unplug it if it is not Yuna. Nothing was changed.");
            if (i.Kind == ImageKind.Unknown && !ui.Ask("Is this Yuna?", "An install on Yuna was interrupted earlier, and the device in update mode has no firmware on it that can be recognised. Continue only if this is Yuna.", "Yes, continue", "Cancel")) throw new CancelledException();
            bool existed;
            if (i.Runnable)
            {
                // After an interrupted install even firmware that looks whole may be damaged, unless it is known.
                whole = unfinished == null || Backups.All().Exists(delegate(BackupFile x) { return Image.Same(x.Data, a); })
                    || Array.Exists(Known, delegate(string k) { return Image.Same(a, Image.PadTo(Image.Embedded(k), a.Length)); });
                string f = Backups.Save(a, i, whole, out existed);
                ui.Log((existed ? "Already backed up: " : whole ? "Backup saved and checked: " : "An install was interrupted earlier, so this may not be complete. Saved for repairs only: ") + f);
                if (installing && !whole && !ui.Ask("Check this first", "An install on Yuna was interrupted earlier. The firmware on her now looks usable, but this program does not know it and cannot tell whether it is complete. A copy was saved as\n\n" + f + "\n\nbut Restore does not list it. Install over it?", "Install", "Cancel")) throw new CancelledException();
                return a;
            }
            if (i.Kind != ImageKind.Blank) ui.Log("This is not complete. Saved as it is, for repairs only: " + Backups.Save(a, i, false, out existed));
            if (installing && unfinished == null && !ui.Ask("The firmware on Yuna is damaged", "It cannot start, and it is not an install that this program left unfinished. A copy was saved, but it cannot be used to go back. Install over it?", "Install", "Cancel")) throw new CancelledException();
            return installing ? a : null;
        }

        static readonly string[] Known = { "juna.bin", "juna-babble.bin", "yuna-1.0.0-rebuilt.bin" };
        bool Repair()
        {
            bool yes = ui.Ask("Repair Yuna?", "An install was interrupted earlier, and after that Yuna's memory could not be read properly. Installing over it repairs that, but no new backup can be made. Backups that you already have are kept.\n\nChoose Repair only if this is the same Yuna and she no longer starts.", "Repair", "Try reading again");
            if (yes) ui.Log("Finishing the install that was interrupted.");
            return yes;
        }

        // The first flash word (where she starts from) goes in last, by itself, and only once the rest is checked: until then
        // an interrupted install is recognisable, and never half-runs.
        void Install(Dfu d, byte[] image, int sectors)
        {
            Check();
            Marker.Set(serial, "");                         // (fails before anything is erased, or not at all)
            ui.Cancellable(false);
            startable = false; touched = true;
            byte[] all = Image.PadTo(image, sectors * Flash.Sector);
            for (int attempt = 1; ; attempt++)
            {
                string wrong; bool last = false;
                try
                {
                    ui.Step(Stage.Install, "Installing. Do not unplug Yuna.");
                    for (int s = 0; s < sectors; s++) { d.Erase(Flash.Base + (uint)(s * Flash.Sector)); ui.Progress(20 * (s + 1) / sectors); }
                    int len = RoundUp(image.Length, 1024);
                    for (int at = 0; at < len; at += 1024)
                    {
                        int skip = at == 0 ? Flash.Word : 0;
                        if (!Image.AllFF(all, at + skip, 1024 - skip)) d.Write(Flash.Base + (uint)(at + skip), all, at + skip, 1024 - skip);
                        ui.Progress(20 + (int)(50L * at / len));
                    }
                    ui.Step(Stage.Check, "Checking what was written. Do not unplug Yuna.");
                    byte[] back = d.Read(Flash.Base, all.Length, delegate(int done) { ui.Progress(70 + (int)(30L * done / all.Length)); });
                    bool same = Image.AllFF(back, 0, Flash.Word);
                    for (int i = Flash.Word; i < all.Length && same; i++) same = back[i] == all[i];
                    if (same)
                    {
                        last = true;
                        d.Write(Flash.Base, all, 0, Flash.Word);
                        back = d.Read(Flash.Base, 1024, null);
                        for (int i = 0; i < 1024 && same; i++) same = back[i] == all[i];
                    }
                    if (same) { Marker.Clear(serial); ui.Log("Every byte checked."); return; }
                    wrong = "The firmware on Yuna does not match what was sent.";
                }
                catch (LostException e)
                {
                    if (last) throw new UpdaterException(e.Message + "\n\nThis happened at the very end, so the new firmware may already work. Unplug the USB cable, plug it in again and click the same button to check. If she does not start: " + BootHelp);
                    throw new UpdaterException(e.Message + "\n\n" + Interrupted);
                }
                catch (UpdaterException e) { wrong = e.Message; }
                if (attempt == 3) throw new UpdaterException(wrong + " Three tries failed.\n\n" + Interrupted);
                ui.Log(wrong + " Trying again.");
            }
        }
        public const string Interrupted = "The install did not finish, so Yuna will not start yet. This can be fixed, because her update mode cannot be overwritten. " + BootHelp + " Then click the same button again.";

        // Starts her and listens to what she reports. Returns a sentence to add to the result.
        string Restart(Dfu d, byte[] image)
        {
            ui.Cancellable(false);
            startable = false; inLoader = false;
            ui.Step(Stage.Restart, "Restarting Yuna..."); ui.Progress(-1);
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
            {
                Doubt = true;
                return " But she started with different firmware (" + m.Groups[1].Value + " " + m.Groups[2].Value + "). A YUNA.UPD file on her card probably replaced it: delete that file and install again.";
            }
            return " She restarted and reports the right version. Eject her drive if one appeared, unplug her, and put her back with the case still off.";
        }
    }
}
