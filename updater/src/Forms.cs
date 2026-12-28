using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace JunaUpdater
{
    public sealed class MainForm : Form, IUi
    {
        readonly Label status, step, title;
        readonly Choice[] version;
        readonly Push update, restore, backup, settings, cancel, details;
        readonly Bar bar;
        readonly TextBox log;
        readonly Picture yuna, stages, icon, box;
        readonly Control choose = new Panel(), work = new Panel();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1500 };
        float fit = 1;                                      // below 1 on a screen that is too small for the window
        volatile bool busy, cancelWanted, mayCancel = true;
        int scanning, link;                                 // link: 0 not connected, 1 connected, 2 in update mode
        Stage at; List<Stage> plan = new List<Stage>(); readonly HashSet<Stage> visited = new HashSet<Stage>(); string mark = "info";

        const string Hello = "Switch the case off, take Yuna out far enough to reach her back, and connect her USB-C port to this computer. First time? Start with Back up only: it changes nothing on her.";

        public MainForm()
        {
            Look.Window(this, "Juna Updater");
            AutoSize = false; ClientSize = new Size(900, 552);

            yuna = new Picture(0, 0, 270, 552, DrawYuna) { BackColor = Look.Plum, AccessibleName = "Yuna" };
            status = new Label { Name = "status", Text = "Looking for Yuna...", Font = Look.F(10, FontStyle.Bold), ForeColor = Color.White, BackColor = Look.Plum, TextAlign = ContentAlignment.TopCenter, UseMnemonic = false };
            status.SetBounds(12, 494, 246, 46);
            Controls.Add(status); Controls.Add(yuna);

            choose.SetBounds(270, 0, 630, 396); work.SetBounds(270, 0, 630, 396); work.Visible = false;
            title = Look.Text("What should go on Yuna?", 14, FontStyle.Bold, Look.Ink); title.Location = new Point(22, 16); choose.Controls.Add(title);
            version = new[]
            {
                new Choice("version0", "Juna", "The maker's firmware, plus the String lights screen and a settings menu on the SHH button. Start with this one.", 0, 0, 286, 136, 88, delegate(Graphics g) { Pic.YunaScreen(g, 5, 2, 24, 84); }),
                new Choice("version1", "Juna with Babble", "All of Juna, and she can also speak a made-up language. That starts switched off: turn it on in Start-up settings.", 296, 0, 286, 136, 88, delegate(Graphics g) { Pic.YunaScreen(g, 5, 2, 24, 84); Speech(g, 36, 84); }),
                new Choice("version2", "Another firmware file", "A .bin that you choose yourself, such as the maker's official one.", 0, 144, 582, 44, 28, delegate(Graphics g) { Pic.Icon(g, "file", 14, 22, Look.Accent); })
            };
            version[0].Checked = true;
            var three = new Panel(); three.SetBounds(24, 52, 582, 188); choose.Controls.Add(three);      // (by themselves: the arrow keys go round everything in one panel)
            foreach (Choice v in version) { three.Controls.Add(v); v.CheckedChanged += delegate { yuna.Invalidate(); }; }
            update = new Push("update", "Update", 582, 50, true) { Location = new Point(24, 250) }; choose.Controls.Add(update);
            Label n = Look.Text("Backs up what is on Yuna first, then installs and checks the new firmware.", 9, FontStyle.Regular, Look.Soft); n.Location = new Point(22, 303); choose.Controls.Add(n);
            backup = new Push("backup", "Back up only", 188, 76, false, "save", "Saves her firmware here. Changes nothing on her.") { Location = new Point(24, 326) };
            restore = new Push("restore", "Restore...", 188, 76, false, "back", "Puts back a backup, or the maker's firmware.") { Location = new Point(221, 326) };
            settings = new Push("settings", "Start-up settings...", 188, 76, false, "sliders", "How she looks and sounds when switched on.") { Location = new Point(418, 326) };
            choose.Height = work.Height = 404;
            choose.Controls.AddRange(new Control[] { backup, restore, settings });

            stages = new Picture(0, 0, 630, 404, DrawStages) { BackColor = Color.White, AccessibleName = "Steps" }; work.Controls.Add(stages);
            log = new TextBox { Name = "log", AccessibleName = "Details", Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Font = Look.F(9, FontStyle.Regular), Visible = false };
            log.SetBounds(294, 52, 582, 350);
            details = new Push("details", "Details", 100, 30, false) { Location = new Point(776, 12), Margin = new Padding(0), Visible = false };
            Controls.Add(details); Controls.Add(log); Controls.Add(choose); Controls.Add(work);

            // the information box
            step = new Label { Name = "step", Font = Look.F(10.5f, FontStyle.Regular), BackColor = Look.Tint, ForeColor = Look.Ink, UseMnemonic = false }; step.SetBounds(344, 422, 522, 110);
            icon = new Picture(304, 420, 34, 34, delegate(Graphics g) { Pic.Icon(g, mark, 17, 17, mark == "good" ? Look.Good : mark == "bad" ? Look.Bad : Look.Accent); }) { BackColor = Look.Tint };
            bar = new Bar { BackColor = Look.Tint, Visible = false }; bar.SetBounds(346, 514, 420, 9);
            cancel = new Push("cancel", "Cancel", 82, 30, false) { Location = new Point(784, 503), Visible = false, Enabled = false, BackColor = Look.Tint };
            box = new Picture(294, 412, 582, 128, delegate(Graphics g) { Pic.Box(g, 0, 0, 582, 128, 9, Look.Tint); }) { BackColor = Color.White };
            Controls.AddRange(new Control[] { bar, cancel, step, icon, box });
            ResumeLayout(true);
            Say(Hello, "info", Look.Ink);
            ActiveControl = version[0];

            update.Click += delegate { OnUpdate(); };
            restore.Click += delegate { OnRestore(); };
            backup.Click += delegate { Run("Backing up", new[] { Stage.Loader, Stage.BackUp, Stage.Restart }, delegate(Engine e) { return e.BackUpOnly(); }); };
            settings.Click += delegate { Run("Start-up settings", new[] { Stage.Loader, Stage.Read, Stage.Save, Stage.Restart }, delegate(Engine e) { return e.Settings(); }); };
            cancel.Click += delegate { cancelWanted = true; cancel.Enabled = false; };
            details.Click += delegate { log.Visible = !log.Visible; Swap(); if (log.Visible) { log.SelectionStart = log.TextLength; log.ScrollToCaret(); } };
            timer.Tick += delegate { Scan(); };
            Load += delegate { fit = Look.Fit(this); if (fit < 1) Say(Hello, "info", Look.Ink); };
            Shown += delegate { Scan(); timer.Start(); };
            FormClosing += OnClosing;
        }
        void Swap() { choose.Visible = !busy && !log.Visible; work.Visible = busy && !log.Visible; details.Text = log.Visible ? "Hide details" : "Details"; }

        // The sentence in the information box, in the largest size that fits.
        void Say(string t, string m, Color c)
        {
            mark = m; icon.Invalidate(); step.ForeColor = c; step.Height = (busy ? bar.Top : box.Bottom) - step.Top - step.Top + box.Top;
            step.Width = box.Right - step.Left - icon.Width / 4;
            foreach (float size in new[] { 10.5f, 10, 9.5f, 9, 8.5f, 8, 7.5f })
            {
                Font f = Look.F(size * fit, FontStyle.Regular);
                if (size > 7.5f && TextRenderer.MeasureText(t, f, new Size(step.Width - 8, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height > step.Height) { f.Dispose(); continue; }
                Font old = step.Font;
                if (f.Equals(old)) f.Dispose(); else { step.Font = f; old.Dispose(); }
                break;
            }
            step.Text = t;
        }

        // ── pictures ──
        static void Speech(Graphics g, float x, float y)
        {
            Pic.Box(g, x, y, 46, 22, 7, Color.White); using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, new[] { new PointF(x + 8, y + 2), new PointF(x + 3, y - 7), new PointF(x + 18, y + 2) });
            Pic.Text(g, "ba di lo", 11, FontStyle.Bold, Look.Accent, x, y + 3, 46, 16, StringAlignment.Center);
        }
        void DrawYuna(Graphics g)
        {
            if (boot) { DrawBack(g); return; }
            Color cable = link > 0 ? Look.Gold : Color.FromArgb(120, 108, 156);
            bool dark = link == 2 || version[2].Checked;
            if (!dark) Pic.Text(g, "Preview: Juna's String lights", 11, FontStyle.Regular, Look.Pale, 0, 6, 270, 18, StringAlignment.Center);
            using (var p = new Pen(cable, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawBezier(p, 135, 380, 135, 410, 135, 396, 135, link > 0 ? 428 : 398);
                if (link == 0) { Pic.Box(g, 128, 398, 14, 12, 3, cable); Pic.Box(g, 130, 424, 10, 9, 2, Color.FromArgb(84, 70, 124)); }
            }
            Pic.Front(g, 50, 26, 170, dark ? -1 : 5);
            Color pc = Look.Pale; Pic.Edge(g, 101, 434, 68, 40, 4, pc, 3); Pic.Lines(g, pc, 4, 90, 480, 180, 480);
            if (link > 0) Pic.Tick(g, 135, 454, 13, Look.Gold);
        }
        // Her back, with the BOOT button: only the order of the three things is known, so nothing else is shown.
        void DrawBack(Graphics g)
        {
            Pic.Text(g, "On her back", 17, FontStyle.Bold, Color.White, 0, 22, 270, 26, StringAlignment.Center);
            Pic.Box(g, 50, 58, 170, 196, 6, Color.FromArgb(24, 20, 34)); Pic.Edge(g, 50, 58, 170, 196, 6, Color.FromArgb(110, 86, 178), 1.5f);
            Color part = Color.FromArgb(172, 168, 184);
            Pic.Box(g, 68, 76, 66, 44, 4, part); Pic.Text(g, "microSD", 13, FontStyle.Regular, Look.Pale, 140, 89, 76, 20);
            Pic.Disc(g, 101, 156, 17, Color.FromArgb(90, 222, 170, 80)); Pic.Disc(g, 101, 156, 11, Look.Gold); Pic.Disc(g, 101, 156, 6, Look.Plum); Pic.Text(g, "BOOT", 16, FontStyle.Bold, Look.Gold, 140, 145, 76, 24);
            Pic.Box(g, 78, 194, 46, 20, 9, part); Pic.Box(g, 84, 200, 34, 8, 4, Look.Plum); Pic.Text(g, "USB-C", 13, FontStyle.Regular, Look.Pale, 140, 195, 76, 20);
            Pic.Text(g, "Drawing, not to scale", 11, FontStyle.Regular, Color.FromArgb(178, 167, 208), 0, 257, 270, 18, StringAlignment.Center);
            string[] todo = { "Unplug the USB cable.", "Hold BOOT, and keep holding it.", "Plug the cable back in, then let go.", busy ? "That is all: it carries on by itself." : "Click the same button again." };
            for (int i = 0; i < 4; i++)
            {
                float y = 290 + i * 50; Pic.Disc(g, 40, y + 10, 14, Look.Gold); Pic.Text(g, (i + 1).ToString(), 15, FontStyle.Bold, Look.Plum, 26, y, 28, 22, StringAlignment.Center);
                Pic.Text(g, todo[i], 14, FontStyle.Regular, Color.White, 64, y - (i == 0 || (i == 3 && !busy) ? 0 : 8), 196, 44);
            }
        }
        static string[] About(Stage s)
        {
            switch (s)
            {
                case Stage.Wait: return new[] { "Connect", "Plug a USB-C cable that carries data into Yuna's back and into this computer." };
                case Stage.Boot: return new[] { "Connect", "Follow the steps in the picture on the left." };
                case Stage.Connect: case Stage.Loader: return new[] { "Connect", "Finds Yuna and switches her to update mode. Her screen goes blank, which is normal." };
                case Stage.BackUp: return new[] { "Back up", "Reads her firmware twice, compares the two, and saves it on this computer." };
                case Stage.Read: return new[] { "Read", "Looks up the settings that are stored on her now." };
                case Stage.Install: return new[] { "Install", "Writes the new firmware. The part she starts from goes in last." };
                case Stage.Check: return new[] { "Check", "Reads everything back and compares every byte." };
                case Stage.Save: return new[] { "Save", "Stores your choices, once you click Save to Yuna." };
                default: return new[] { "Restart", "Starts her again. Leave the cable in for a moment." };
            }
        }
        string heading = ""; bool boot, unplugged;           // boot: show where the BOOT button is, until she has been unplugged and is back
        int Now { get { return plan.IndexOf(at < Stage.Loader ? Stage.Loader : at); } }
        void DrawStages(Graphics g)
        {
            Pic.Text(g, heading, 19, FontStyle.Bold, Look.Ink, 22, 18, 590, 30);
            int now = Now;
            for (int i = 0; i < plan.Count; i++)
            {
                float y = 86 + i * 66; bool here = i == now, past = i < now, done = past && visited.Contains(plan[i]);
                if (i + 1 < plan.Count) Pic.Lines(g, done ? Look.Accent : Look.Line, 3, 48, y + 20, 48, y + 46);
                if (here) Pic.Box(g, 24, y - 28, 582, 56, 9, Look.Tint);
                if (done) { Pic.Disc(g, 48, y, 15, Look.Accent); Pic.Tick(g, 48, y, 13, Color.White); }
                else if (past) { Pic.Disc(g, 48, y, 15, Look.Line); Pic.Lines(g, Look.Soft, 3, 43, y, 53, y); }
                else { Pic.Disc(g, 48, y, 15, here ? Look.Accent : Color.White); if (!here) Pic.Ring(g, 48, y, 14.5f, Look.Line, 2); Pic.Text(g, (i + 1).ToString(), 15, FontStyle.Bold, here ? Color.White : Look.Soft, 33, y - 10, 30, 22, StringAlignment.Center); }
                string[] t = About(here ? at : plan[i]);
                Pic.Text(g, t[0], 15, FontStyle.Bold, done || here ? Look.Ink : Look.Soft, 78, y - 21, 510, 22);
                Pic.Text(g, past && !done ? "Not done this time." : t[1], 13, FontStyle.Regular, Look.Soft, 78, y + 1, 524, 20);
            }
        }

        // What is connected, looked up off the window's own thread.
        void Scan()
        {
            if (busy || Interlocked.Exchange(ref scanning, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string t; int l = 0, r = 0;
                try
                {
                    l = Usb.Loaders().Count; r = Usb.Running().Count;
                    t = l > 0 ? "Yuna is connected,\nin update mode" : r > 0 ? "Yuna is connected" : "Yuna is not connected";
                }
                catch (Exception e) { t = "Could not look for USB devices: " + e.Message; }
                Post(delegate { scanning = 0; if (!busy && status.Text != t) { status.Text = t; link = l > 0 ? 2 : r > 0 ? 1 : 0; if (link == 0) unplugged = true; else if (unplugged) boot = false; yuna.Invalidate(); } });
            });
        }

        static readonly Stage[] Whole = { Stage.Loader, Stage.BackUp, Stage.Install, Stage.Check, Stage.Restart };
        void OnUpdate()
        {
            byte[] image; string name;
            if (version[0].Checked) { image = Image.Embedded("juna.bin"); name = "Juna"; }
            else if (version[1].Checked) { image = Image.Embedded("juna-babble.bin"); name = "Juna with Babble"; }
            else if (!Pick(this, out image, out name)) return;
            Run("Installing " + name, Whole, delegate(Engine e) { return e.Update(image, name); });
        }
        void OnRestore()
        {
            using (var f = new RestoreForm())
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                byte[] image = f.Data; string name = f.Title;
                Run("Restoring " + name, Whole, delegate(Engine e) { return e.Restore(image, name); });
            }
        }
        public static bool Pick(Form owner, out byte[] image, out string name)
        {
            image = null; name = null;
            using (var o = new OpenFileDialog { Title = "Choose a firmware file", Filter = "Firmware (*.bin)|*.bin" })
            {
                if (Directory.Exists(Backups.Folder)) o.InitialDirectory = Backups.Folder;
                if (o.ShowDialog(owner) != DialogResult.OK) return false;
                string why;
                try
                {
                    if (new FileInfo(o.FileName).Length > 4 * Flash.AppSize) why = "This file is too large to be Yuna firmware.";
                    else { image = File.ReadAllBytes(o.FileName); why = Image.WhyNot(image); }
                }
                catch (IOException e) { why = e.Message; }
                catch (UnauthorizedAccessException e) { why = e.Message; }
                if (why != null) { MessageBox.Show(owner, why, "Juna Updater", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
                name = Path.GetFileName(o.FileName);
                return true;
            }
        }

        void Run(string what, Stage[] steps, Func<Engine, string> job)
        {
            if (busy) return;
            busy = true; cancelWanted = false; mayCancel = true; shown = -2;
            heading = what; plan = new List<Stage>(steps); at = link == 0 ? Stage.Wait : Stage.Connect; visited.Clear(); boot = false;
            Buttons(false); status.Text = "Working"; log.Clear(); log.Visible = false; bar.Value = -1;
            Say("Starting...", "wait", Look.Ink); yuna.Invalidate(); stages.Invalidate(); Swap(); details.Focus();
            var t = new Thread(delegate()
            {
                string text; bool ok = false; var engine = new Engine(this);
                Native.SetThreadExecutionState(0x80000001);  // no sleep while this thread works
                try { text = job(engine); ok = true; }
                catch (CancelledException) { text = "Cancelled. Yuna's firmware was not changed." + engine.AfterStop; }
                catch (UpdaterException e) { text = e.Message + engine.AfterStop; }
                catch (Exception e) { text = "Something unexpected went wrong: " + e.Message + engine.AfterStop; Log(e.ToString()); }
                Native.SetThreadExecutionState(0x80000000);
                Log(text);
                Post(delegate { Finished(text, ok && !engine.Doubt); });
            });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        void Finished(string text, bool ok)
        {
            busy = false; log.Visible = false; Swap(); Buttons(true); bar.Value = 0; details.Focus();     // (not a button that would start something at a stray Enter)
            Say(text, ok ? "good" : "bad", ok ? Look.Good : Look.Bad);
            boot = !ok && text.Contains(Engine.Interrupted); unplugged = false; yuna.Invalidate();
            Scan();
        }
        void Buttons(bool on)
        {
            foreach (Control c in new Control[] { update, restore, backup, settings, version[0], version[1], version[2] }) c.Enabled = on;
            cancel.Enabled = cancel.Visible = bar.Visible = !on; details.Visible = true;
        }
        void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (!busy) return;
            e.Cancel = true;
            if (cancelWanted) MessageBox.Show(this, "Cancelling. This window can be closed in a moment.", "Juna Updater");
            else if (mayCancel) MessageBox.Show(this, "Click Cancel first, then close the window.", "Juna Updater");
            else MessageBox.Show(this, "Yuna is being updated or restarted. Please wait until it is finished.", "Juna Updater", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // ── IUi: called from the working thread ──
        void Post(Action a) { try { BeginInvoke(a); } catch (InvalidOperationException) { } }
        public void NotDone(Stage s) { Post(delegate { visited.Remove(s); stages.Invalidate(); }); }
        public void Step(Stage s, string t) { Log(t); Post(delegate { at = s; visited.Add(s); boot = s == Stage.Boot; link = s <= Stage.Boot ? 0 : s == Stage.Connect ? 1 : 2; Say(t, "wait", Look.Ink); yuna.Invalidate(); stages.Invalidate(); stages.AccessibleDescription = About(s)[0] + ", step " + (Now + 1) + " of " + plan.Count; }); }
        int shown = -2;
        public void Progress(int p)
        {
            if (p == shown) return;
            shown = p;
            Post(delegate
            {
                if (!busy) return;
                bar.Value = p;
            });
        }
        public void Log(string t)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + t.Replace("\r", "").Replace("\n", "\r\n") + "\r\n";
            try { Directory.CreateDirectory(Backups.Folder); File.AppendAllText(Path.Combine(Backups.Folder, "updater-log.txt"), DateTime.Now.ToString("yyyy-MM-dd ") + line); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Post(delegate { log.AppendText(line); });
        }
        public void Front() { try { Invoke(new Action(Activate)); } catch (InvalidOperationException) { } }
        public void Cancellable(bool yes) { mayCancel = yes; Post(delegate { cancel.Enabled = busy && yes && !cancelWanted; }); }
        public bool Cancelled { get { return cancelWanted && mayCancel; } }
        public bool Ask(string title, string text, string yes, string no)
        {
            return (bool)Invoke(new Func<bool>(delegate { using (var f = new AskForm(title, text, yes, no)) return f.ShowDialog(this) == DialogResult.OK; }));
        }
        public bool EditSettings(SettingsLog s, bool babble)
        {
            return (bool)Invoke(new Func<bool>(delegate { using (var f = new SettingsForm(s, babble)) return f.ShowDialog(this) == DialogResult.OK; }));
        }
    }

    sealed class AskForm : Form
    {
        public AskForm(string title, string text, string yes, string no)
        {
            Look.Dialog(this, title);
            var c = Look.Column(); c.ColumnCount = 2;
            c.Controls.Add(new Picture(0, 0, 40, 34, delegate(Graphics g) { Pic.Icon(g, "info", 15, 16, Look.Accent); }) { BackColor = Color.White, Margin = new Padding(0, 0, 6, 0) });
            var t = Look.Column(); t.Padding = new Padding(0); t.Margin = new Padding(0);
            t.Controls.Add(Look.Text(title, 12, FontStyle.Bold, Look.Ink)); t.Controls.Add(Look.Text(text, 10, FontStyle.Regular, Look.Ink));
            t.Controls.Add(Buttons(this, yes, no)); c.Controls.Add(t); Controls.Add(c); ResumeLayout(true);
        }
        public static Control Buttons(Form f, string yes, string no)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 12, 0, 0) };
            Push y = new Push("ok", yes, 130, 34, true), n = new Push("no", no, 130, 34, false);
            y.DialogResult = DialogResult.OK; n.DialogResult = DialogResult.Cancel;
            f.AcceptButton = y; f.CancelButton = n;
            row.Controls.Add(y); row.Controls.Add(n);
            return row;
        }
    }

    sealed class RestoreForm : Form
    {
        public byte[] Data; public string Title;
        readonly List<RadioButton> choice = new List<RadioButton>();
        readonly List<BackupFile> files = Backups.All();
        public RestoreForm()
        {
            Look.Dialog(this, "Restore");
            var c = Look.Column();
            c.Controls.Add(Look.Text("What should go back on Yuna?", 14, FontStyle.Bold, Look.Ink));
            c.Controls.Add(Look.Text(files.Count == 0 ? "There is no backup on this computer yet." : "What is on her now is backed up first.", 9.5f, FontStyle.Regular, Look.Soft));
            if (files.Count > 6) files.RemoveRange(6, files.Count - 6);
            foreach (BackupFile f in files) Add(c, "save", "Your backup from " + f.When.ToString("d MMMM yyyy, HH:mm"), "Holds " + f.Info.Name + (f.Info.Kind == ImageKind.Maker ? ". Usually the one to choose." : "."));
            Add(c, "chip", "The maker's 1.0.0, rebuilt", "Compiled from the maker's source code. For when you have no backup.");
            Add(c, "file", "Another firmware file", "A .bin that you choose yourself.");
            int first = files.FindIndex(delegate(BackupFile f) { return f.Info.Kind == ImageKind.Maker; });
            choice[first >= 0 ? first : 0].Checked = true;
            c.Controls.Add(AskForm.Buttons(this, "Restore", "Cancel"));
            Controls.Add(c); ResumeLayout(true); Load += delegate { Look.Fit(this); };
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (DialogResult != DialogResult.OK) return;
                int i = choice.FindIndex(delegate(RadioButton r) { return r.Checked; });
                if (i < files.Count) { Data = files[i].Data; Title = files[i].Info.Name; }
                else if (i == files.Count) { Data = Image.Embedded("yuna-1.0.0-rebuilt.bin"); Title = "Yuna 1.0.0 (rebuilt from source)"; }
                else if (!MainForm.Pick(this, out Data, out Title)) e.Cancel = true;
            };
        }
        void Add(Control c, string icon, string text, string about)
        {
            var r = new Choice("restore" + choice.Count, text, about, 0, 0, 520, 48, 32, delegate(Graphics g) { Pic.Icon(g, icon, 15, 24, Look.Accent); }) { Margin = new Padding(0, 3, 0, 3) };
            choice.Add(r); c.Controls.Add(r);
        }
    }

    // The SHH menu's settings (src/options.c), as Yuna starts up with them.
    public sealed class SettingsForm : Form
    {
        readonly SettingsLog log;
        readonly TableLayoutPanel grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 6, 0, 6) };
        readonly ComboBox screen;
        readonly Picture picture; readonly Label name, about, chosen, choiceText;
        sealed class Row { public ComboBox Box; public int Slot; public byte[] Codes; public int Default; public int Was; }
        readonly List<Row> rows = new List<Row>();

        public SettingsForm(SettingsLog s, bool babble)
        {
            log = s;
            Look.Dialog(this, "Start-up settings");
            var all = Look.Column(); all.ColumnCount = 2;
            var c = Look.Column(); c.Padding = new Padding(0); c.Margin = new Padding(0, 0, 24, 0);
            c.Controls.Add(Look.Text("How Yuna starts up", 14, FontStyle.Bold, Look.Ink));
            c.Controls.Add(Look.Text("These are the settings in her SHH menu. You can still change them there.", 9.5f, FontStyle.Regular, Look.Soft, 350));

            var info = new Panel { BackColor = Look.Tint, Size = new Size(320, 424), Margin = new Padding(0) };
            picture = new Picture(14, 14, 292, 180, delegate { }) { BackColor = Look.Tint };
            name = new Label { Font = Look.F(13, FontStyle.Bold), AutoSize = true, Location = new Point(11, 204), UseMnemonic = false };
            about = new Label { Name = "about", Font = Look.F(9.5f, FontStyle.Regular), UseMnemonic = false }; about.SetBounds(11, 232, 300, 60);
            chosen = new Label { Font = Look.F(9.5f, FontStyle.Bold), ForeColor = Look.Accent, UseMnemonic = false }; chosen.SetBounds(11, 300, 300, 20);
            choiceText = new Label { Name = "choice", Font = Look.F(9.5f, FontStyle.Regular), UseMnemonic = false }; choiceText.SetBounds(11, 320, 300, 60);
            info.Controls.AddRange(new Control[] { picture, name, about, chosen, choiceText });

            screen = Line("Screen", new[] { "Juna (the face)", "Juna + subtitles (the face)", "Display", "Scope", "Screen off", "String lights" }, s.Screen);
            if (babble) List("Babble", SettingsLog.Babble, "Off", "A lot", "Some", "A little");
            Knob("Vibrato", SettingsLog.Vibrato, SettingsLog.Cents, " cents");
            List("Vibrato speed", SettingsLog.VibratoSpeed, "By voice", "3 Hz", "4 Hz", "5 Hz", "6 Hz", "7 Hz");
            Knob("Glide", SettingsLog.Glide, SettingsLog.GlideMs, " ms");
            List("Glide style", SettingsLog.GlideStyle, "Connected", "Always");
            List("Note tail", SettingsLog.Tail, "Normal", "2x longer", "4x longer", "Half");
            List("Clocked chord", SettingsLog.ClockChord, "Arpeggio", "Together");
            List("Power-on", SettingsLog.PowerOn, "Singing", "Muted");
            c.Controls.Add(grid);
            var reset = new Push("defaults", "Set all to defaults", 150, 30, false) { Margin = new Padding(0, 4, 0, 0) };
            reset.Click += delegate { screen.SelectedIndex = 5; foreach (Row r in rows) r.Box.SelectedIndex = r.Default; Explain(screen); };
            c.Controls.Add(reset);
            c.Controls.Add(AskForm.Buttons(this, "Save to Yuna", "Cancel"));
            all.Controls.Add(c); all.Controls.Add(info);
            Controls.Add(all); ResumeLayout(true);
            ActiveControl = screen; Explain(screen); Load += delegate { if (Look.Fit(this) < 1) Explain(screen); };
            FormClosing += delegate { if (DialogResult == DialogResult.OK) Apply(); };
        }
        ComboBox Line(string label, string[] items, int at)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 20, 6) };
            var b = new ComboBox { Name = label, AccessibleName = label, DropDownStyle = ComboBoxStyle.DropDownList, Width = 226 };
            b.Items.AddRange(items); b.SelectedIndex = at;
            l.Click += delegate { b.Focus(); };
            b.Enter += delegate { Explain(b); }; b.SelectedIndexChanged += delegate { Explain(b); };
            grid.Controls.Add(l); grid.Controls.Add(b);
            return b;
        }
        void Explain(ComboBox b)
        {
            string value = b.Text; int at = b.SelectedIndex; string what = b.Name;
            string rate = what == "Vibrato" ? Value("Vibrato speed") : value, depth = what == "Vibrato" ? value : Value("Vibrato");
            string[] t = Explained.Text(what, at, value);
            name.Text = what;
            Put(about, t[0], about.Top); Put(chosen, value, about.Bottom + chosen.Font.Height * 2 / 3); Put(choiceText, t[1], chosen.Bottom + 1);
            picture.AccessibleName = what; picture.Draw = delegate(Graphics g) { Explained.Draw(g, what, at, value, depth, rate); };
        }
        static void Put(Label l, string t, int y)
        {
            l.Text = t; l.Top = y; l.Height = TextRenderer.MeasureText(t, l.Font, new Size(l.Width - 8, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 2;
        }
        string Value(string row) { var b = grid.Controls[row] as ComboBox; return b == null ? "" : b.Text; }
        void Put(string label, int slot, List<string> names, List<byte> codes, int at, int def)
        {
            rows.Add(new Row { Box = Line(label, names.ToArray(), at), Slot = slot, Codes = codes.ToArray(), Default = def, Was = at });
        }
        void List(string label, int slot, params string[] names)
        {
            var codes = new List<byte>(); for (int i = 0; i < names.Length; i++) codes.Add((byte)(i + 1));
            byte c = log.Prefs[slot];
            Put(label, slot, new List<string>(names), codes, c >= 1 && c <= names.Length ? c - 1 : 0, 0);
        }
        void Knob(string label, int slot, Func<byte, double> value, string unit)
        {
            var names = new List<string>(); var codes = new List<byte>();
            byte now = log.Prefs[slot]; int at = 3;         // never set = a quarter of the range
            foreach (byte b in SettingsLog.KnobSteps) { codes.Add(b); names.Add(b == 1 ? "Off" : Math.Round(value(b)) + unit); }
            if (now != 0)
            {
                at = names.IndexOf(value(now) == 0 ? "Off" : Math.Round(value(now)) + unit);
                if (at < 0) { at = names.Count; names.Add(Math.Round(value(now)) == 0 ? "Almost off" : Math.Round(value(now)) + unit + " (set with the knob)"); codes.Add(now); }
            }
            Put(label, slot, names, codes, at, 3);
        }
        void Apply()                                        // untouched lines keep exactly what was stored
        {
            log.Screen = screen.SelectedIndex;
            foreach (Row r in rows) if (r.Box.SelectedIndex != r.Was) log.Prefs[r.Slot] = r.Codes[r.Box.SelectedIndex];
        }
    }
}
