using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace JunaUpdater
{
    static class Look
    {
        public static readonly Color Ink = Color.FromArgb(32, 36, 48), Soft = Color.FromArgb(92, 98, 112), Accent = Color.FromArgb(38, 84, 160);
        public static Font F(float size, FontStyle s) { return new Font("Segoe UI", size, s); }
        public static Label Text(string t, float size, FontStyle s, Color c)
        {
            return new Label { Text = t, Font = F(size, s), ForeColor = c, AutoSize = true, MaximumSize = new Size(500, 0), Margin = new Padding(0, 0, 0, 6), UseMnemonic = false };
        }
        public static Button Btn(string name, string t)
        {
            return new Button { Name = name, Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 4, 10, 4), Margin = new Padding(0, 0, 8, 0), UseVisualStyleBackColor = true };
        }
        public static TableLayoutPanel Column()
        {
            return new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(0, 0), Padding = new Padding(24, 20, 24, 20) };
        }
        public static void Window(Form f, string title)
        {
            f.SuspendLayout();                              // each window ends with ResumeLayout: then it is scaled, once, with everything in it
            f.Text = title; f.Font = F(9.5f, FontStyle.Regular); f.BackColor = Color.White; f.ForeColor = Ink;
            f.AutoScaleDimensions = new SizeF(96, 96); f.AutoScaleMode = AutoScaleMode.Dpi;
            f.FormBorderStyle = FormBorderStyle.FixedSingle; f.MaximizeBox = false; f.AutoSize = true; f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            f.StartPosition = FormStartPosition.CenterScreen;
            try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }     // (started from a network path)
        }
    }

    public sealed class MainForm : Form, IUi
    {
        readonly Label status, step;
        readonly ComboBox version;
        readonly Button update, restore, backup, settings, cancel;
        readonly ProgressBar bar;
        readonly TextBox log;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1500 };
        volatile bool busy, cancelWanted, mayCancel = true;
        int scanning;

        public MainForm()
        {
            Look.Window(this, "Juna Updater");
            var c = Look.Column();
            c.Controls.Add(Look.Text("Juna Updater", 18, FontStyle.Bold, Look.Ink));
            status = Look.Text("Looking for Yuna...", 10, FontStyle.Regular, Look.Soft); status.Name = "status";
            c.Controls.Add(status);

            version = new ComboBox { Name = "version", AccessibleName = "Version", DropDownStyle = ComboBoxStyle.DropDownList, Width = 500, Margin = new Padding(0, 8, 0, 8) };
            version.Items.AddRange(new object[] { "Juna: String lights and the SHH menu (start with this one)", "Juna with Babble: adds the made-up language", "Another firmware file..." });
            version.SelectedIndex = 0;
            c.Controls.Add(version);

            update = new Button { Name = "update", Text = "Update", Font = Look.F(14, FontStyle.Bold), Size = new Size(500, 56), BackColor = Look.Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 0, 4) };
            update.FlatAppearance.BorderSize = 0;
            update.EnabledChanged += delegate { update.BackColor = update.Enabled ? Look.Accent : Color.FromArgb(222, 226, 234); };
            c.Controls.Add(update);
            c.Controls.Add(Look.Text("Backs up what is on Yuna first, then installs and checks the new firmware.", 9, FontStyle.Regular, Look.Soft));

            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 8, 0, 12) };
            cancel = Look.Btn("cancel", "Cancel"); cancel.Enabled = false; cancel.Margin = new Padding(0);
            settings = Look.Btn("settings", "Start-up settings..."); restore = Look.Btn("restore", "Restore..."); backup = Look.Btn("backup", "Back up only");
            row.Controls.AddRange(new Control[] { settings, restore, backup, cancel });
            c.Controls.Add(row);

            step = Look.Text("Take Yuna out of the case with the case switched off, and connect her USB-C port to this computer. Then click Update.", 10.5f, FontStyle.Regular, Look.Ink);
            step.Name = "step"; step.MinimumSize = new Size(500, 84);
            c.Controls.Add(step);
            bar = new ProgressBar { Name = "bar", Size = new Size(500, 12), Margin = new Padding(0, 0, 0, 8) };
            c.Controls.Add(bar);
            log = new TextBox { Name = "log", AccessibleName = "Details", Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Size = new Size(500, 104), BackColor = Color.FromArgb(246, 247, 250), BorderStyle = BorderStyle.FixedSingle, Font = Look.F(8.5f, FontStyle.Regular), Margin = new Padding(0, 0, 0, 8) };
            c.Controls.Add(log);
            Controls.Add(c);
            ResumeLayout(true);
            ActiveControl = update;

            update.Click += delegate { OnUpdate(); };
            restore.Click += delegate { OnRestore(); };
            backup.Click += delegate { Run(delegate(Engine e) { return e.BackUpOnly(); }); };
            settings.Click += delegate { Run(delegate(Engine e) { return e.Settings(); }); };
            cancel.Click += delegate { cancelWanted = true; cancel.Enabled = false; };
            timer.Tick += delegate { Scan(); };
            Shown += delegate { Scan(); timer.Start(); };
            FormClosing += OnClosing;
        }

        // What is connected, looked up off the window's own thread.
        void Scan()
        {
            if (busy || Interlocked.Exchange(ref scanning, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string t;
                try
                {
                    int l = Usb.Loaders().Count, r = Usb.Running().Count;
                    t = l > 0 ? "Yuna is connected, in update mode" : r > 0 ? "Yuna is connected" : "Yuna is not connected";
                }
                catch (Exception e) { t = "Could not look for USB devices: " + e.Message; }
                Post(delegate { scanning = 0; if (!busy) status.Text = t; });
            });
        }

        void OnUpdate()
        {
            byte[] image; string name;
            if (version.SelectedIndex == 0) { image = Image.Embedded("juna.bin"); name = "Juna"; }
            else if (version.SelectedIndex == 1) { image = Image.Embedded("juna-babble.bin"); name = "Juna with Babble"; }
            else if (!Pick(this, out image, out name)) return;
            Run(delegate(Engine e) { return e.Update(image, name); });
        }
        void OnRestore()
        {
            using (var f = new RestoreForm())
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                byte[] image = f.Data; string name = f.Title;
                Run(delegate(Engine e) { return e.Restore(image, name); });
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

        void Run(Func<Engine, string> work)
        {
            if (busy) return;
            busy = true; cancelWanted = false; mayCancel = true; shown = -2;
            foreach (Control c in new Control[] { update, restore, backup, settings, version }) c.Enabled = false;
            cancel.Enabled = true; status.Text = "Working"; log.Clear();
            var t = new Thread(delegate()
            {
                string text; bool ok = false; var engine = new Engine(this);
                Native.SetThreadExecutionState(0x80000001);  // no sleep while this thread works
                try { text = work(engine); ok = true; }
                catch (CancelledException) { text = "Cancelled. Yuna's firmware was not changed." + engine.AfterStop; }
                catch (UpdaterException e) { text = e.Message + engine.AfterStop; }
                catch (Exception e) { text = "Something unexpected went wrong: " + e.Message + engine.AfterStop; Log(e.ToString()); }
                Native.SetThreadExecutionState(0x80000000);
                Log(text);
                Post(delegate { Finished(text, ok); });
            });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        void Finished(string text, bool ok)
        {
            busy = false;
            foreach (Control c in new Control[] { update, restore, backup, settings, version }) c.Enabled = true;
            cancel.Enabled = false; bar.Style = ProgressBarStyle.Blocks; bar.Value = ok ? 100 : 0;
            step.Text = text; step.ForeColor = ok ? Color.FromArgb(24, 112, 60) : Color.FromArgb(168, 40, 32);
            Scan();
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
        public void Step(string t) { Log(t); Post(delegate { step.ForeColor = Look.Ink; step.Text = t; }); }
        int shown = -2;
        public void Progress(int p)
        {
            if (p == shown) return;
            shown = p;
            Post(delegate
            {
                if (!busy) return;
                bar.Style = p < 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
                if (p >= 0) bar.Value = Math.Min(p, 100);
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
            Look.Window(this, title); MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            var c = Look.Column(); c.Controls.Add(Look.Text(text, 10, FontStyle.Regular, Look.Ink));
            c.Controls.Add(Buttons(this, yes, no)); Controls.Add(c); ResumeLayout(true);
        }
        public static Control Buttons(Form f, string yes, string no)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 12, 0, 0) };
            Button y = Look.Btn("ok", yes), n = Look.Btn("no", no);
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
            Look.Window(this, "Restore"); MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            var c = Look.Column();
            c.Controls.Add(Look.Text("What should go back on Yuna?", 12, FontStyle.Bold, Look.Ink));
            if (files.Count == 0) c.Controls.Add(Look.Text("There is no backup on this computer yet.", 10, FontStyle.Regular, Look.Soft));
            if (files.Count > 6) files.RemoveRange(6, files.Count - 6);
            foreach (BackupFile f in files) Add(c, "Backup from " + f.When.ToString("d MMMM yyyy, HH:mm") + ": " + f.Info.Name);
            Add(c, "The maker's 1.0.0, rebuilt from its source code (if you have no backup)");
            Add(c, "Another firmware file...");
            int first = files.FindIndex(delegate(BackupFile f) { return f.Info.Kind == ImageKind.Maker; });
            choice[first >= 0 ? first : 0].Checked = true;
            c.Controls.Add(AskForm.Buttons(this, "Restore", "Cancel"));
            Controls.Add(c); ResumeLayout(true);
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (DialogResult != DialogResult.OK) return;
                int i = choice.FindIndex(delegate(RadioButton r) { return r.Checked; });
                if (i < files.Count) { Data = files[i].Data; Title = files[i].Info.Name; }
                else if (i == files.Count) { Data = Image.Embedded("yuna-1.0.0-rebuilt.bin"); Title = "Yuna 1.0.0 (rebuilt from source)"; }
                else if (!MainForm.Pick(this, out Data, out Title)) e.Cancel = true;
            };
        }
        void Add(Control c, string text)
        {
            var r = new RadioButton { Text = text, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
            choice.Add(r); c.Controls.Add(r);
        }
    }

    // The SHH menu's settings (src/options.c), as Yuna starts up with them.
    public sealed class SettingsForm : Form
    {
        readonly SettingsLog log;
        readonly TableLayoutPanel grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 6, 0, 6) };
        readonly ComboBox screen;
        sealed class Row { public ComboBox Box; public int Slot; public byte[] Codes; public int Default; public int Was; }
        readonly List<Row> rows = new List<Row>();

        public SettingsForm(SettingsLog s, bool babble)
        {
            log = s;
            Look.Window(this, "Start-up settings"); MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            var c = Look.Column();
            c.Controls.Add(Look.Text("How Yuna starts up", 12, FontStyle.Bold, Look.Ink));
            c.Controls.Add(Look.Text("These are the settings in her SHH menu. You can still change them there.", 9.5f, FontStyle.Regular, Look.Soft));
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
            var reset = Look.Btn("defaults", "Set all to defaults"); reset.Margin = new Padding(0, 4, 0, 0);
            reset.Click += delegate { screen.SelectedIndex = 5; foreach (Row r in rows) r.Box.SelectedIndex = r.Default; };
            c.Controls.Add(reset);
            c.Controls.Add(AskForm.Buttons(this, "Save to Yuna", "Cancel"));
            Controls.Add(c); ResumeLayout(true);
            FormClosing += delegate { if (DialogResult == DialogResult.OK) Apply(); };
        }
        ComboBox Line(string label, string[] items, int at)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 24, 6) };
            var b = new ComboBox { Name = label, AccessibleName = label, DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            b.Items.AddRange(items); b.SelectedIndex = at;
            grid.Controls.Add(l); grid.Controls.Add(b);
            return b;
        }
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
                if (at < 0) { at = names.Count; names.Add(Math.Round(value(now)) + unit + " (set with the knob)"); codes.Add(now); }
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
