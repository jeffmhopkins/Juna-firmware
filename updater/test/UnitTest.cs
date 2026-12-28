// Runs the updater's own engine against a strict software model of the chip's loader (AN3156), with faults.
//   mono UnitTest.exe <work folder> <settings_check program>
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using JunaUpdater;

sealed class Chip
{
    public byte[] Flash = new byte[0x200000];
    public int DieAfterWrites = -1, CorruptWrites = 0, FlipReadAt = -1; public bool Protected, Started, Bank2Written, FailErase;
    public int Transfer = 1024; public int Unreadable = -1, Unstable = -1;    // flash offsets of a word broken by a power cut, until its sector is erased
    public int Erases, Writes; public List<uint> Order = new List<uint>();
    public Chip() { for (int i = 0; i < Flash.Length; i++) Flash[i] = 0xFF; }
    public void Put(byte[] d) { Array.Copy(d, 0, Flash, 0, d.Length); }
}
sealed class Pipe : IControlPipe
{
    readonly Chip c; int state = 2, status, reads; static int noise; uint ptr = 0x08000000; Action pending; bool gone;
    public Pipe(Chip chip) { c = chip; }
    public void Dispose() { }
    void Alive() { if (gone) throw new LostException("gone"); }
    void Fail(int code) { state = 10; status = code; }
    public int In(byte rq, ushort v, byte[] b, int n)
    {
        Alive();
        if (rq == 3)
        {
            if (state == 3) { state = 4; }                                  // download received: busy, runs now
            else if (state == 4) { state = 5; Action p = pending; pending = null; if (p != null) p(); Alive(); if (state == 10) { b[0] = (byte)status; b[1] = 1; b[4] = 10; return 6; } }
            else if (state == 6) { c.Started = true; gone = true; b[4] = 7; b[0] = 0; return 6; }
            b[0] = (byte)status; b[1] = 1; b[2] = b[3] = 0; b[4] = (byte)state; b[5] = 0; return 6;
        }
        if (rq == 2)
        {
            if (state != 2 && state != 9) { Fail(15); throw new LostException("stall"); }
            if (c.Protected) { Fail(11); throw new LostException("stall"); }
            uint a = ptr + (uint)(v - 2) * (uint)c.Transfer - 0x08000000;
            if (c.Unreadable >= a && c.Unreadable < a + n) { gone = true; Alive(); }
            for (int i = 0; i < n; i++) b[i] = c.Flash[a + i];
            if (c.Unstable >= a && c.Unstable < a + n) b[c.Unstable - (int)a] = (byte)noise++;
            if (c.FlipReadAt >= 0 && reads++ == c.FlipReadAt) b[5] ^= 1;
            state = 9; return n;
        }
        throw new Exception("request " + rq);
    }
    public void Out(byte rq, ushort v, byte[] b, int n)
    {
        Alive();
        if (rq == 6) { if (state != 10) state = 2; return; }
        if (rq == 4) { state = 2; status = 0; return; }
        if (rq != 1) throw new Exception("request " + rq);
        if (state != 2 && state != 5) { Fail(15); throw new LostException("stall"); }
        if (n == 0) { state = 6; return; }
        state = 3;
        if (v == 0)
        {
            if (n != 5) throw new Exception("mass erase or unprotect!");
            uint a = Image.U32(b, 1);
            if (b[0] == 0x21) pending = delegate { ptr = a; };
            else if (b[0] == 0x41) pending = delegate
            {
                if (a % 0x20000 != 0) throw new Exception("erase address");
                if (a >= 0x08100000) c.Bank2Written = true;
                if (c.FailErase) { Fail(4); return; }
                if (c.Unreadable / 0x20000 == (a - 0x08000000) / 0x20000) c.Unreadable = -1;
                if (c.Unstable / 0x20000 == (a - 0x08000000) / 0x20000) c.Unstable = -1;
                c.Erases++; for (uint i = 0; i < 0x20000; i++) c.Flash[a - 0x08000000 + i] = 0xFF;
            };
            else throw new Exception("command " + b[0]);
            return;
        }
        var d = (byte[])b.Clone(); uint at = ptr + (uint)(v - 2) * 1024;
        pending = delegate
        {
            if (c.DieAfterWrites >= 0 && c.Writes >= c.DieAfterWrites) { gone = true; return; }
            if (at % 32 != 0 || n % 32 != 0) throw new Exception("not whole flash words");
            if (at >= 0x08100000) c.Bank2Written = true;
            c.Writes++; c.Order.Add(at);
            for (int i = 0; i < n; i++)
            {
                uint o = at - 0x08000000 + (uint)i;
                if (c.Flash[o] != 0xFF) throw new Exception("programmed twice at " + o.ToString("X"));
                c.Flash[o] = d[i];
            }
            if (c.CorruptWrites > 0) { c.CorruptWrites--; c.Flash[at - 0x08000000 + 3] ^= 4; }
        };
    }
}
sealed class TestUi : IUi
{
    public bool Cancel, Answer = true, Can = true; public int CancelAt = -1; public string LastStep = ""; public int Asked;
    public Func<SettingsLog, bool, bool> Edit;
    public readonly List<Stage> Stages = new List<Stage>(); public void Step(Stage s, string t) { LastStep = t; if (Stages.Count == 0 || Stages[Stages.Count - 1] != s) Stages.Add(s); }
    public void NotDone(Stage s) { Stages.Remove(s); }
    public void Progress(int p) { if (CancelAt >= 0 && p >= CancelAt && Can) Cancel = true; }
    public void Log(string t) { }
    public void Front() { }
    public void Cancellable(bool y) { Can = y; }
    public bool Cancelled { get { return Cancel && Can; } }
    public bool Ask(string a, string b, string c, string d) { Asked++; return Answer; }
    public bool EditSettings(SettingsLog s, bool b) { return Edit(s, b); }
}
static class UnitTest
{
    static int checks, bad;
    static void Is(bool ok, string what) { checks++; if (!ok) { bad++; Console.WriteLine("FAIL " + what); } }
    static string work, checker;

    static Engine Make(Chip c, TestUi u)
    {
        var e = new Engine(u);
        e.Running = delegate { return new List<Found>(); };
        e.Loaders = delegate { return new List<Found> { new Found { Id = Usb.LoaderId + "TEST", Path = "x" } }; };
        e.Open = delegate { return new Dfu(new Pipe(c), c.Transfer) { Sleep = delegate { } }; };
        e.RestartWait = -1;
        return e;
    }
    static string Fails(Func<string> f) { try { f(); return null; } catch (CancelledException) { return "cancelled"; } catch (UpdaterException e) { return e.Message; } }
    static int Files() { return Directory.Exists(Backups.Folder) ? Directory.GetFiles(Backups.Folder, "*.bin").Length : 0; }
    static void Fresh() { foreach (string d in new[] { Backups.Folder, Backups.Second }) if (Directory.Exists(d)) Directory.Delete(d, true); foreach (string f in Directory.GetFiles(work, "unfinished*")) File.Delete(f); }

    static int Main(string[] a)
    {
        work = a[0]; checker = a[1];
        Backups.Folder = Path.Combine(work, "a"); Backups.Second = Path.Combine(work, "b"); Fresh();
        byte[] juna = Image.Embedded("juna.bin"), babble = Image.Embedded("juna-babble.bin"), yuna = Image.Embedded("yuna-1.0.0-rebuilt.bin");

        ImageInfo i = Image.Inspect(yuna); Is(i.Kind == ImageKind.Maker && i.Version == "1.0.0" && !i.Menu, "maker image");
        i = Image.Inspect(juna); Is(i.Kind == ImageKind.Modified && i.Menu && !i.Babble, "juna image");
        i = Image.Inspect(babble); Is(i.Menu && i.Babble && i.Name == "Juna with Babble", "babble image");
        Pictures();
        Is(Image.WhyNot(yuna) == null && Image.WhyNot(new byte[5000]) != null && Image.WhyNot(new byte[3]) != null && Image.WhyNot(new byte[0]) != null, "files");
        Is(Image.WhyNot(Image.PadTo(yuna, 1000000)) != null, "too large");
        var upd = new byte[512 + yuna.Length]; Array.Copy(yuna, 0, upd, 512, yuna.Length); Is(Image.WhyNot(upd).Contains("YUNA.UPD"), "card update file");

        // the first update: backup, install, the module's settings and bank 2 untouched
        var c = new Chip(); c.Put(yuna); for (int k = 0xE0000; k < 0x200000; k += 7) c.Flash[k] = 0x55;
        var before = (byte[])c.Flash.Clone(); var u = new TestUi();
        string r = Make(c, u).Update(juna, "Juna");
        Is(r.StartsWith("Juna is installed and checked"), r); Is(Image.StartsWith(c.Flash, juna) && c.Started, "installed");
        Is(string.Join(" ", u.Stages) == "Loader BackUp Install Check Restart", "the steps shown: " + string.Join(" ", u.Stages));
        { var bare = new Chip(); var en = Make(bare, new TestUi()); en.BackUpOnly(); Is(en.Doubt, "nothing to back up is no success"); var good = new Chip(); good.Put(yuna); en = Make(good, new TestUi()); en.BackUpOnly(); Is(!en.Doubt, "a backup is one"); }
        Is(c.Order[c.Order.Count - 1] == 0x08000000, "first block written last");
        bool same = true; for (int k = 0xE0000; k < 0x200000; k++) same &= c.Flash[k] == before[k]; Is(same, "settings untouched");
        Is(Files() == 1 && Backups.All()[0].Info.Kind == ImageKind.Maker, "one backup");
        byte[] saved = Backups.All()[0].Data; same = saved.Length == 917504; for (int k = 0; k < saved.Length; k++) same &= saved[k] == before[k]; Is(same, "backup exact");
        string file = Backups.All()[0].Path; DateTime t = File.GetLastWriteTimeUtc(file);

        c.Started = false; int w = c.Writes; r = Make(c, u).Update(juna, "Juna"); Is(r.Contains("already installed") && c.Writes == w && c.Started, r);
        r = Make(c, u).Update(babble, "B"); Is(Image.StartsWith(c.Flash, babble), r);
        r = Make(c, u).Restore(saved, "Yuna"); same = true; for (int k = 0; k < saved.Length; k++) same &= saved[k] == c.Flash[k]; Is(same && r.Contains("is back"), r);
        r = Make(c, u).Update(juna, "Juna"); Is(File.GetLastWriteTimeUtc(file) == t && Backups.All()[0].Path == file, "original backup never rewritten");
        Is(Files() == 3, "a backup per firmware, no repeats: " + Files());
        File.Delete(file); Is(Backups.All()[0].Info.Kind == ImageKind.Maker, "second copy found");

        // interrupted at every stage, then run again
        foreach (int n in new[] { 0, 1, 50, 100, 216, 217, 218 })
        {
            Fresh(); c = new Chip { DieAfterWrites = n }; c.Put(yuna); r = Fails(delegate { return Make(c, new TestUi()).Update(juna, "Juna"); });
            Is(r != null && r.Contains("BOOT"), "interrupted " + n + ": " + r); Is(!Image.Inspect(Sub(c.Flash)).Runnable, "recognised as unfinished " + n);
            c.DieAfterWrites = -1; u = new TestUi { Answer = true }; r = Make(c, u).Update(juna, "Juna"); Is(Image.StartsWith(c.Flash, juna), r);
            Is(Files() == 1 && Backups.All()[0].Info.Kind == ImageKind.Maker, "backup survives " + n);
            c.DieAfterWrites = c.Writes + n; r = Fails(delegate { return Make(c, new TestUi()).Restore(yuna, "Yuna"); });
            c.DieAfterWrites = -1; Make(c, new TestUi()).Restore(yuna, "Yuna"); Is(Image.StartsWith(c.Flash, yuna), "restore after interruption " + n);
        }
        // power lost in the middle of an erase or a write: a word that cannot be read, or reads differently each time
        foreach (int at in new[] { 0, 40, 0x1F000, 0x21000, 0xA0000 })
        {
            Fresh(); c = new Chip { DieAfterWrites = 20 }; c.Put(yuna); Fails(delegate { return Make(c, new TestUi()).Update(juna, "Juna"); }); c.DieAfterWrites = -1;
            c.Unreadable = at; u = new TestUi(); r = null;
            for (int k = 0; k < 2 && r == null; k++) { string e = Fails(delegate { return r = Make(c, u).Restore(yuna, "Yuna"); }); Is(e == null || e.Contains("BOOT"), "unreadable: " + e); }
            Is(r != null && Image.StartsWith(c.Flash, yuna) && u.Asked <= 1, "unreadable word at " + at.ToString("X")); Is(Files() == 1, "original backup kept");
            c.DieAfterWrites = c.Writes; Fails(delegate { return Make(c, new TestUi()).Update(juna, "Juna"); }); c.DieAfterWrites = -1; c.Unstable = at;
            r = Make(c, u).Update(juna, "Juna"); Is(Image.StartsWith(c.Flash, juna), "unstable word at " + at.ToString("X"));
            Is(Directory.GetFiles(work, "unfinished*").Length == 0, "finished");
        }
        // ... on another computer, without its notes: it asks, and still gets there
        Fresh(); c = new Chip { Unreadable = 0x9000 }; u = new TestUi(); Fails(delegate { return Make(c, u).Update(juna, "Juna"); }); r = Make(c, u).Update(juna, "Juna"); Is(u.Asked == 2 && Image.StartsWith(c.Flash, juna), "unfinished, other computer");
        // the notes say unreadable, but it is a healthy chip: "Try reading again" makes a normal backup first
        Fresh(); Marker.Set("TEST", Marker.Unreadable); c = new Chip(); c.Put(yuna); u = new TestUi { Answer = false }; Make(c, u).Update(juna, "Juna"); Is(u.Asked == 1 && Directory.GetFiles(Backups.Folder).Length == 1 && Image.StartsWith(c.Flash, juna), "stale note");
        // the first sector left as stable rubbish: asks, then repairs; the firmware's own start word intact but the rest hurt: never a normal backup
        Fresh(); Marker.Set("TEST", ""); c = new Chip(); c.Put(new byte[0x20000]); u = new TestUi(); Make(c, u).Update(juna, "Juna"); Is(u.Asked == 1 && Image.StartsWith(c.Flash, juna), "rubbish in sector 0");
        Fresh(); c = new Chip(); c.Put(yuna); Make(c, new TestUi()).BackUpOnly(); Marker.Set("TEST", ""); c.Flash[0x5000] ^= 1;
        r = Make(c, new TestUi()).BackUpOnly(); Is(r.Contains("Incomplete") && Files() == 1, r);
        r = Fails(delegate { return Make(c, new TestUi { Answer = false }).Update(juna, "Juna"); }); Is(r == "cancelled" && !Image.StartsWith(c.Flash, juna), "asks before replacing it");
        u = new TestUi(); Make(c, u).Update(juna, "Juna"); Is(u.Asked == 1, "asks once"); Is(Files() == 1 && Image.StartsWith(Backups.All()[0].Data, yuna) && Image.StartsWith(c.Flash, juna), "hurt but runnable");
        // the maker's firmware she came with stays the first choice
        Fresh(); c = new Chip(); c.Put(yuna); c.Flash[0xD0000] = 1; Make(c, new TestUi()).Update(juna, "Juna"); foreach (string f in Directory.GetFiles(Backups.Folder)) File.SetLastWriteTime(f, DateTime.Now.AddHours(-1));
        Make(c, new TestUi()).Restore(yuna, "Yuna"); Make(c, new TestUi()).Update(juna, "Juna"); Is(Files() == 3 && Backups.All()[0].Data[0xD0000] == 1, "original listed first");
        // an unreadable word without an unfinished install: refused
        Refuse("unreadable", juna, new Chip { Unreadable = 0x9000 }, yuna, new TestUi(), "gone", false);
        // damaged firmware that is not ours: kept, and only overwritten when told to
        var hurt = (byte[])yuna.Clone(); hurt[3] = 0x77; Fresh(); Refuse("damaged, answered no", juna, new Chip(), hurt, new TestUi { Answer = false }, "cancelled", false);
        Is(Files() == 0 && Directory.GetFiles(Backups.Folder, "*.partial").Length == 1 && Backups.All().Count == 0, "damaged firmware is kept, not offered");
        // other transfer sizes; an error the chip reports
        foreach (int x in new[] { 256, 2048, 4096 }) { Fresh(); c = new Chip { Transfer = x }; c.Put(yuna); Make(c, new TestUi()).Update(juna, "Juna"); Is(Image.StartsWith(c.Flash, juna) && Image.StartsWith(Backups.All()[0].Data, yuna), "transfer size " + x); }
        Is(Fails(delegate { return Make(new Chip { Transfer = 1000 }, new TestUi()).BackUpOnly(); }).Contains("transfer size"), "odd transfer size");
        c = new Chip { FailErase = true }; c.Put(yuna); r = Fails(delegate { return Make(c, new TestUi()).Update(juna, "Juna"); }); Is(r.Contains("error 4") && r.Contains("BOOT"), r);
        // the write goes wrong
        Fresh();
        c = new Chip { CorruptWrites = 1 }; c.Put(yuna); r = Make(c, new TestUi()).Update(juna, "Juna"); Is(Image.StartsWith(c.Flash, juna), "written again after a bad check");
        c = new Chip { CorruptWrites = 9999 }; c.Put(yuna); r = Fails(delegate { return Make(c, new TestUi()).Update(juna, "Juna"); }); Is(r.Contains("Three tries") && !Image.Inspect(Sub(c.Flash)).Runnable, r); Fresh();
        // nothing may be written in any of these
        Refuse("unreliable reads", juna, new Chip { FlipReadAt = 900 }, yuna, new TestUi(), "differ", true);
        Refuse("read protection", juna, new Chip { Protected = true }, yuna, new TestUi(), "read-protected", false);
        Refuse("cancelled", juna, new Chip(), yuna, new TestUi { CancelAt = 30 }, "cancelled", true);
        Refuse("cancelled at the end", juna, new Chip(), yuna, new TestUi { CancelAt = 100 }, "cancelled", true);
        var other = new byte[4096]; for (int k = 0; k < other.Length; k++) other[k] = (byte)k; Refuse("another device", juna, new Chip(), other, new TestUi(), "something else", false);
        Refuse("empty, answered no", juna, new Chip(), new byte[0], new TestUi { Answer = false }, "cancelled", false);
        Refuse("bad file", new byte[4096], new Chip(), yuna, new TestUi(), "not firmware", false);
        c = new Chip(); u = new TestUi(); Make(c, u).Update(juna, "Juna"); Is(u.Asked == 1 && Image.StartsWith(c.Flash, juna), "empty, answered yes");

        c = new Chip(); c.Put(yuna); Fresh(); r = Make(c, new TestUi()).BackUpOnly(); Is(Files() == 1 && c.Writes == 0 && c.Erases == 0 && c.Started, r);
        r = Fails(delegate { return Make(c, new TestUi()).Settings(); }); Is(r.Contains("need Juna") && c.Writes == 0, r);
        SettingsTests(juna);
        Fresh();
        Console.WriteLine("updater: " + checks + " checks, " + bad + " failed");
        return bad == 0 ? 0 : 1;
    }
    static byte[] Sub(byte[] f) { var r = new byte[917504]; Array.Copy(f, r, r.Length); return r; }
    static void Refuse(string what, byte[] image, Chip c, byte[] on, TestUi u, string says, bool startsAgain)
    {
        Fresh(); c.Put(on); string r = Fails(delegate { return Make(c, u).Update(image, "x"); });
        Is(r != null && r.Contains(says) && c.Writes == 0 && c.Erases == 0, what + ": " + r);
        if (startsAgain && says == "cancelled") Is(c.Started, what + ": started again");
    }

    // The firmware's own settings.c (settings_check.c) prepares each log and reads back what the updater made of it.
    static string Firmware(string flash, string args)
    {
        var p = Process.Start(new ProcessStartInfo(checker, "\"" + flash + "\" " + args) { UseShellExecute = false, RedirectStandardOutput = true });
        string s = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); if (p.ExitCode != 0) throw new Exception("settings_check " + args); return s;
    }
    static void SettingsTests(byte[] juna)
    {
        string f = Path.Combine(work, "flash.img");
        // blank; screen only; menu only; both; full logs; the live log in bank 1; logs in both banks, either one newer
        foreach (string prep in new[] { "", "s2", "p9", "s1 p40 s3 p41", "s1 n4094", "s2 n4095", "s2 n4096 p7", "s2 p5 swap s3 p6", "swap s4 p8", "p1 p2 p3 s1 swap s2 swap p60", "s1 m5000 p77", "swap s1 m4097 p3 s2", "s2 u910 p4" })
        {
            var c = new Chip(); c.Put(juna); File.WriteAllBytes(f, c.Flash);
            string was = Firmware(f, prep + " show"); c.Flash = File.ReadAllBytes(f);
            string app = null; int screen = 0;
            var u = new TestUi { Edit = delegate(SettingsLog s, bool b) { app = Show(s); return false; } };
            Make(c, u).Settings(); Is(was.StartsWith(app + " upd"), prep + ": read " + app + " / firmware " + was); Is(c.Writes == 0 && c.Started, prep + ": closing writes nothing");
            for (int round = 0; round < 3; round++)
            {
                screen = (screen + 4) % 6; string want = null;
                u = new TestUi { Edit = delegate(SettingsLog s, bool b) { s.Screen = screen; s.Prefs[7] = (byte)(1 + round % 2); s.Prefs[1] = (byte)(100 + round); want = Show(s); return true; } };
                string r = Make(c, u).Settings(); Is(r.StartsWith("Saved") && !c.Bank2Written, prep + ": " + r);
                File.WriteAllBytes(f, c.Flash); string now = Firmware(f, "show");
                Is(now == want + was.Substring(was.IndexOf(" upd")), prep + ": wrote " + want + " / firmware reads " + now + " (was " + was + ")");
                // the firmware goes on from there: its own save must win, survive, and be read by the updater
                now = Firmware(f, "s1 p" + (90 + round) + " show"); c.Flash = File.ReadAllBytes(f);
                u = new TestUi { Edit = delegate(SettingsLog s, bool b) { app = Show(s); return false; } }; Make(c, u).Settings(); Is(now.StartsWith(app + " upd"), prep + ": after the menu " + app + " / " + now);
            }
        }
    }
    // Every choice in the settings window has words that fit it and a picture that can be drawn.
    static void Pictures()
    {
        var all = new Dictionary<string, string[]> {
            { "Screen", new[] { "Juna (the face)", "Juna + subtitles (the face)", "Display", "Scope", "Screen off", "String lights" } }, { "Babble", new[] { "Off", "A lot", "Some", "A little" } },
            { "Vibrato", new[] { "Off", "3 cents", "6 cents", "12 cents", "24 cents", "48 cents", "31 cents (set with the knob)" } }, { "Vibrato speed", new[] { "By voice", "3 Hz", "4 Hz", "5 Hz", "6 Hz", "7 Hz" } },
            { "Glide", new[] { "Off", "15 ms", "30 ms", "60 ms", "120 ms", "240 ms", "77 ms (set with the knob)" } }, { "Glide style", new[] { "Connected", "Always" } }, { "Note tail", new[] { "Normal", "2x longer", "4x longer", "Half" } },
            { "Clocked chord", new[] { "Arpeggio", "Together" } }, { "Power-on", new[] { "Singing", "Muted" } } };
        using (var b = new System.Drawing.Bitmap(292, 180)) using (var g = System.Drawing.Graphics.FromImage(b))
            foreach (var row in all)
            {
                var seen = new HashSet<string>();
                for (int i = 0; i < row.Value.Length; i++)
                {
                    string[] t = Explained.Text(row.Key, i, row.Value[i]);
                    Is(t.Length == 2 && t[0].Length > 20 && t[0].Length < 200 && t[1].Length > 10 && t[1].Length < 120 && seen.Add(t[1]), "words for " + row.Key + " " + row.Value[i]);
                    try { Explained.Draw(g, row.Key, i, row.Value[i], "12 cents", "By voice"); Is(true, ""); } catch (Exception e) { Is(false, "picture of " + row.Key + " " + row.Value[i] + ": " + e.Message); }
                }
            }
    }
    static string Show(SettingsLog s) { return s.Screen + " " + BitConverter.ToString(s.Prefs); }
}
