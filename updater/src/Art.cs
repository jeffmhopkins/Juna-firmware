// The pictures and the hand-drawn controls. Everything is drawn in the window's 96-dpi units and scaled as a whole, so it
// looks the same at every display scaling. The screen pictures (art/) are what the firmware itself draws, from its simulator.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace JunaUpdater
{
    static class Look
    {
        public static readonly Color Ink = Color.FromArgb(35, 27, 51), Soft = Color.FromArgb(94, 86, 112), Accent = Color.FromArgb(90, 61, 166),
            Plum = Color.FromArgb(36, 23, 64), Panel = Color.FromArgb(76, 53, 136), Gold = Color.FromArgb(222, 170, 80), Tint = Color.FromArgb(244, 241, 251),
            Line = Color.FromArgb(211, 203, 229), Good = Color.FromArgb(22, 110, 62), Bad = Color.FromArgb(168, 40, 32), Pale = Color.FromArgb(214, 205, 236);
        public static Font F(float size, FontStyle s) { return new Font("Segoe UI", size, s); }
        public static Label Text(string t, float size, FontStyle s, Color c) { return Text(t, size, s, c, 500); }
        public static Label Text(string t, float size, FontStyle s, Color c, int width)
        {
            return new Label { Text = t, Font = F(size, s), ForeColor = c, AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 6), UseMnemonic = false };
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
        // A window that is taller or wider than the screen (a small one, or one with large scaling) is made smaller, with everything in it.
        public static float Fit(Form f)
        {
            Rectangle room = System.Windows.Forms.Screen.FromControl(f.Owner ?? f).WorkingArea;
            float k = Math.Min(room.Height / (float)f.Height, room.Width / (float)f.Width);
            if (k >= 1) return 1;
            k = Math.Max(k * .98f, .5f);                    // (the title bar does not get smaller)
            var fonts = new List<KeyValuePair<Control, Font>>(); Fonts(f, k, fonts);
            f.SuspendLayout();
            foreach (var p in fonts) p.Key.Font = p.Value;
            foreach (Control c in f.Controls) c.Scale(new SizeF(k, k));
            if (!f.AutoSize) f.ClientSize = new Size((int)(f.ClientSize.Width * k), (int)(f.ClientSize.Height * k));
            f.ResumeLayout(true);
            f.Location = new Point(room.X + (room.Width - f.Width) / 2, room.Y + (room.Height - f.Height) / 2);
            return k;
        }
        static void Fonts(Control c, float k, List<KeyValuePair<Control, Font>> list)
        {
            list.Add(new KeyValuePair<Control, Font>(c, F(c.Font.SizeInPoints * k, c.Font.Style)));
            foreach (Control one in c.Controls) Fonts(one, k, list);
        }
        public static void Dialog(Form f, string title)
        {
            Window(f, title); f.MinimizeBox = false; f.ShowInTaskbar = false; f.StartPosition = FormStartPosition.CenterParent;
        }
    }

    // Small drawing helpers.
    static class Pic
    {
        // Windows can fail a drawing now and then (a locked screen, a change of display). The next one puts it right, and a
        // message about it in the middle of an install would only alarm.
        public static void Paint(Graphics g, Color back, float scale, Action<Graphics> draw)
        {
            try { g.Clear(back); Smooth(g, scale); draw(g); }
            catch (ArgumentException) { }
            catch (OutOfMemoryException) { }
            catch (ExternalException) { }
        }
        static void Smooth(Graphics g, float scale)
        {
            g.ScaleTransform(scale, scale); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }
        public static GraphicsPath Round(RectangleF r, float c)
        {
            var p = new GraphicsPath(); float d = Math.Max(2 * c, .1f);
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        public static void Box(Graphics g, float x, float y, float w, float h, float c, Color fill) { using (var p = Round(new RectangleF(x, y, w, h), c)) using (var b = new SolidBrush(fill)) g.FillPath(b, p); }
        public static void Edge(Graphics g, float x, float y, float w, float h, float c, Color line, float width) { using (var p = Round(new RectangleF(x, y, w, h), c)) using (var n = new Pen(line, width)) g.DrawPath(n, p); }
        public static void Disc(Graphics g, float x, float y, float r, Color c) { using (var b = new SolidBrush(c)) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r); }
        public static void Ring(Graphics g, float x, float y, float r, Color c, float w) { using (var p = new Pen(c, w)) g.DrawEllipse(p, x - r, y - r, 2 * r, 2 * r); }
        public static void Lines(Graphics g, Color c, float w, params float[] xy)
        {
            var p = new PointF[xy.Length / 2]; for (int i = 0; i < p.Length; i++) p[i] = new PointF(xy[2 * i], xy[2 * i + 1]);
            using (var n = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(n, p);
        }
        // Text in a box, wrapped. Sizes are in 96-dpi pixels.
        public static void Text(Graphics g, string t, float px, FontStyle s, Color c, float x, float y, float w, float h, StringAlignment a)
        {
            using (var f = new Font("Segoe UI", px, s, GraphicsUnit.Pixel)) using (var b = new SolidBrush(c)) using (var o = new StringFormat { Alignment = a, Trimming = StringTrimming.EllipsisWord })
                g.DrawString(t, f, b, new RectangleF(x, y, w, h), o);
        }
        public static void Text(Graphics g, string t, float px, FontStyle s, Color c, float x, float y, float w, float h) { Text(g, t, px, s, c, x, y, w, h, StringAlignment.Near); }

        static readonly Dictionary<string, Bitmap> pictures = new Dictionary<string, Bitmap>();
        public static Bitmap Screen(string name)
        {
            Bitmap b;
            if (!pictures.TryGetValue(name, out b)) using (var m = new MemoryStream(Image.Embedded(name + ".png"))) using (var one = new Bitmap(m)) pictures[name] = b = new Bitmap(one);
            return b;
        }

        // What her screen shows in each screen mode. Her face is on her card and not in this program, so the two face modes get a drawing.
        public static void YunaScreen(Graphics g, int mode, float x, float y, float size)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(x, y); g.ScaleTransform(size / 240, size / 240);
            using (var b = new SolidBrush(Color.Black)) g.FillRectangle(b, 0, 0, 240, 240);
            if (mode == 5 || mode == 2 || mode == 3) g.DrawImage(Screen(mode == 5 ? "lights" : mode == 2 ? "display" : "scope"), new Rectangle(0, 0, 240, 240));
            else if (mode == 0 || mode == 1)
            {
                Color c = Look.Pale;
                Ring(g, 120, mode == 1 ? 98 : 116, 74, c, 5);
                float t = mode == 1 ? -18 : 0;
                Disc(g, 94, 104 + t, 8, c); Disc(g, 146, 104 + t, 8, c);
                using (var p = new Pen(c, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, 92, 106 + t, 56, 44, 25, 130);
                if (mode == 1) { Text(g, "her words here", 25, FontStyle.Bold, Color.White, 0, 190, 240, 40, StringAlignment.Center); }
            }
            g.Restore(st);
        }

        // Her front panel, 100 x 212, after the real one. mode: as YunaScreen, or -1 for a dark screen.
        public static void Front(Graphics g, float x, float y, float width, int mode)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(x, y); g.ScaleTransform(width / 100, width / 100);
            Box(g, 0, 0, 100, 212, 1.5f, Look.Panel); Edge(g, 0, 0, 100, 212, 1.5f, Color.FromArgb(110, 86, 178), .7f);
            foreach (float hy in new[] { 4f, 203f }) foreach (float hx in new[] { 8f, 83f }) Box(g, hx, hy, 9, 5, 2.5f, Look.Plum);
            using (var f = new Font("Segoe Script", 15, FontStyle.Regular, GraphicsUnit.Pixel)) using (var b = new SolidBrush(Look.Gold)) using (var o = new StringFormat { Alignment = StringAlignment.Center }) g.DrawString("Yuna", f, b, new RectangleF(0, 5, 100, 24), o);
            using (var p = new Pen(Look.Gold, .7f)) g.DrawRectangle(p, 26, 27, 48, 49);
            YunaScreen(g, mode, 29, 30.5f, 42);
            Color metal = Color.FromArgb(196, 190, 180), label = Color.FromArgb(206, 214, 240);
            Disc(g, 38, 88, 5.5f, metal); Disc(g, 38, 88, 3.4f, Color.FromArgb(40, 36, 44)); Disc(g, 38, 86.5f, 2.2f, Color.White);
            Disc(g, 62, 88, 4.6f, Color.FromArgb(226, 224, 234));
            string[] names = { "Chord", "Pitch", "Voice", "Vowel" }; float[] kx = { 15, 39, 62, 86 }, ky = { 105, 116, 105, 116 }, turn = { -70, -150, -160, -160 };
            for (int i = 0; i < 4; i++)
            {
                Disc(g, kx[i], ky[i], 8.6f, Color.FromArgb(18, 15, 24)); Ring(g, kx[i], ky[i], 6.6f, Color.FromArgb(82, 90, 112), .8f);
                double a = turn[i] * Math.PI / 180; Lines(g, Color.White, 1.1f, kx[i], ky[i], kx[i] + 6.5f * (float)Math.Cos(a), ky[i] + 6.5f * (float)Math.Sin(a));
                Text(g, names[i], 4.6f, FontStyle.Bold, label, kx[i] - 14, ky[i] + 9.3f, 28, 9, StringAlignment.Center);
                Disc(g, kx[i], 140, 4.6f, Color.FromArgb(18, 15, 24)); Lines(g, Color.White, 1, kx[i] + 1.6f, 141.6f, kx[i] + 3, 143);
                foreach (float jy in new[] { 159f, 179f }) { Disc(g, kx[i], jy, 6.4f, metal); Disc(g, kx[i], jy, 3.5f, Color.FromArgb(18, 15, 24)); }
                Text(g, names[i], 4.4f, FontStyle.Regular, label, kx[i] - 14, 165.5f, 28, 9, StringAlignment.Center);
                if (i == 3) Box(g, kx[i] - 8, 186.3f, 16, 6.4f, .6f, metal);
                Text(g, new[] { "Clock", "Gate", "V/Oct", "Out" }[i], 4.4f, FontStyle.Regular, i == 3 ? Look.Plum : label, kx[i] - 14, 185.6f, 28, 9, StringAlignment.Center);
            }
            g.Restore(st);
        }

        public static void Tick(Graphics g, float x, float y, float r, Color c) { Lines(g, c, r * .26f, x - r * .48f, y + r * .02f, x - r * .12f, y + r * .4f, x + r * .5f, y - r * .36f); }
        // The small pictures on buttons, round the point x, y.
        public static void Icon(Graphics g, string what, float x, float y, Color c)
        {
            switch (what)
            {
                case "save": Lines(g, c, 2, x, y - 10, x, y + 3); Lines(g, c, 2, x - 5, y - 2, x, y + 3, x + 5, y - 2); Lines(g, c, 2, x - 10, y + 3, x - 10, y + 10, x + 10, y + 10, x + 10, y + 3); break;
                case "back":
                    using (var p = new Pen(c, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, x - 9, y - 9, 18, 18, -150, 290);
                    Lines(g, c, 2, x - 9, y - 10, x - 8, y - 4, x - 2, y - 4.5f); break;
                case "sliders":
                    for (int i = -1; i < 2; i++) { Lines(g, c, 2, x - 10, y + 7 * i, x + 10, y + 7 * i); Disc(g, x + (i == 0 ? 4 : -4), y + 7 * i, 3.4f, c); }
                    break;
                case "chip":
                    Edge(g, x - 7, y - 7, 14, 14, 2, c, 2);
                    for (int i = -1; i < 2; i++) { Lines(g, c, 1.6f, x + 4.5f * i, y - 11, x + 4.5f * i, y - 8); Lines(g, c, 1.6f, x + 4.5f * i, y + 8, x + 4.5f * i, y + 11); Lines(g, c, 1.6f, x - 11, y + 4.5f * i, x - 8, y + 4.5f * i); Lines(g, c, 1.6f, x + 8, y + 4.5f * i, x + 11, y + 4.5f * i); }
                    break;
                case "file": Lines(g, c, 2, x + 2, y - 10, x - 7, y - 10, x - 7, y + 10, x + 7, y + 10, x + 7, y - 5, x + 2, y - 10, x + 2, y - 5, x + 7, y - 5); break;
                case "info": Disc(g, x, y, 13, c); Disc(g, x, y - 6, 1.9f, Color.White); Lines(g, Color.White, 3, x, y - .5f, x, y + 6.5f); break;
                case "good": Disc(g, x, y, 13, c); Tick(g, x, y, 12, Color.White); break;
                case "bad": Disc(g, x, y, 13, c); Disc(g, x, y + 6, 1.9f, Color.White); Lines(g, Color.White, 3, x, y - 6.5f, x, y + 1); break;
                case "wait": Ring(g, x, y, 12, c, 2); Lines(g, c, 2, x, y - 6, x, y, x + 5, y + 3); break;
            }
        }
    }

    // Something that is only looked at.
    class Picture : Control
    {
        readonly int wide; Action<Graphics> draw;
        public Picture(int x, int y, int w, int h, Action<Graphics> d)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            wide = w; draw = d; SetBounds(x, y, w, h); TabStop = false; AccessibleRole = AccessibleRole.Graphic;
        }
        public Action<Graphics> Draw { set { draw = value; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e) { Pic.Paint(e.Graphics, BackColor, Width / (float)wide, draw); }
    }

    // A choice with its picture and its explanation: a radio button to the keyboard and to screen readers.
    sealed class Choice : RadioButton
    {
        readonly int wide, high; readonly string title, about; readonly Action<Graphics> art; readonly int artWidth;
        bool over;
        public Choice(string name, string t, string a, int x, int y, int w, int h, int aw, Action<Graphics> picture)
        {
            Name = name; Text = title = t; AccessibleDescription = about = a; art = picture; artWidth = aw; wide = w; high = h; AutoSize = false; SetBounds(x, y, w, h); Cursor = Cursors.Hand; UseMnemonic = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { over = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) { Pic.Paint(e.Graphics, BackColor, Width / (float)wide, Draw); }
        void Draw(Graphics g)
        {
            Pic.Box(g, 1, 1, wide - 2, high - 2, 8, Checked || over ? Look.Tint : Color.White);
            Pic.Edge(g, 1.5f, 1.5f, wide - 3, high - 3, 8, Checked ? Look.Accent : Look.Line, Checked ? 2.4f : 1.2f);
            float cx = 20, cy = high < 60 ? high / 2f : 22, tx = 42 + artWidth, tw = wide - tx - 8;
            Pic.Ring(g, cx, cy, 6.5f, Checked ? Look.Accent : Look.Soft, 1.6f); if (Checked) Pic.Disc(g, cx, cy, 3.6f, Look.Accent);
            GraphicsState st = g.Save(); g.TranslateTransform(34, 0); art(g); g.Restore(st);
            if (high < 60) { Pic.Text(g, title, 13, FontStyle.Bold, Look.Ink, tx, about.Length == 0 ? cy - 10 : cy - 17, tw, 20); Pic.Text(g, about, 12, FontStyle.Regular, Look.Soft, tx, cy, tw, 18); }
            else { Pic.Text(g, title, 15, FontStyle.Bold, Look.Ink, tx, 11, tw, 22); Pic.Text(g, about, 12, FontStyle.Regular, Look.Soft, tx, 34, tw, high - 40); }
            if (Focused && ShowFocusCues) using (var p = new Pen(Look.Ink, 1) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, 5, 5, wide - 10, high - 10);
        }
    }

    // A button: filled, plain, or a tile with a picture and an explanation.
    sealed class Push : Button
    {
        readonly int wide, high; readonly bool main; readonly string icon, about;
        bool over, down;
        public Push(string name, string t, int w, int h, bool filled) : this(name, t, w, h, filled, null, null) { }
        public Push(string name, string t, int w, int h, bool filled, string picture, string a)
        {
            Name = name; Text = t; wide = w; high = h; main = filled; icon = picture; about = a; if (a != null) AccessibleDescription = a;
            AutoSize = false; Size = new Size(w, h); Margin = new Padding(0, 0, 8, 0); Cursor = Cursors.Hand; UseMnemonic = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { over = down = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; base.OnMouseDown(e); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) { Pic.Paint(e.Graphics, BackColor, Width / (float)wide, Draw); }
        void Draw(Graphics g)
        {
            Color fill = !Enabled ? Color.FromArgb(234, 230, 242) : main ? (down ? Color.FromArgb(62, 40, 122) : over ? Color.FromArgb(74, 49, 142) : Look.Accent) : down ? Look.Line : over ? Look.Tint : Color.White;
            Color ink = !Enabled ? Color.FromArgb(128, 120, 146) : main ? Color.White : Look.Ink;
            Pic.Box(g, 1, 1, wide - 2, high - 2, 7, fill);
            if (!main || !Enabled) Pic.Edge(g, 1.5f, 1.5f, wide - 3, high - 3, 7, Look.Line, 1.2f);
            if (about != null)
            {
                Pic.Icon(g, icon, 24, 25, Enabled ? Look.Accent : ink);
                Pic.Text(g, Text, 13.5f, FontStyle.Bold, ink, 42, 14, wide - 46, 20); Pic.Text(g, about, 12, FontStyle.Regular, Enabled ? Look.Soft : ink, 11, 37, wide - 18, high - 38);
            }
            else { float px = high > 44 ? 20 : 13; Pic.Text(g, Text, px, main ? FontStyle.Bold : FontStyle.Regular, ink, 2, high / 2f - px * .71f, wide - 4, px * 1.6f, StringAlignment.Center); }
            if (Focused && ShowFocusCues) using (var p = new Pen(main ? Color.White : Look.Ink, 1) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, 5, 5, wide - 10, high - 10);
        }
    }

    // Progress in the program's own colours. Below 0: working, no telling how far.
    sealed class Bar : Control
    {
        int value; float at;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 40 };
        public Bar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); SetStyle(ControlStyles.Selectable, false);
            TabStop = false; AccessibleRole = AccessibleRole.ProgressBar; AccessibleName = "Progress"; Name = "bar";
            timer.Tick += delegate { at = (at + .02f) % 1.3f; Invalidate(); };
        }
        public int Value { get { return value; } set { this.value = Math.Min(value, 100); timer.Enabled = value < 0; AccessibleDescription = value < 0 ? "Working" : this.value + " percent"; Invalidate(); } }
        protected override void Dispose(bool all) { if (all) timer.Dispose(); base.Dispose(all); }
        protected override void OnPaint(PaintEventArgs e) { Pic.Paint(e.Graphics, BackColor, 1, Draw); }
        void Draw(Graphics g)
        {
            float w = Width - 1, h = Height - 1, r = h / 2 - .1f;
            Pic.Box(g, 0, 0, w, h, r, Color.FromArgb(222, 215, 238));
            float from = value < 0 ? Math.Max(0, at - .3f) : 0, to = value < 0 ? Math.Min(1, at) : value / 100f;
            if ((to - from) * w > h) Pic.Box(g, from * w, 0, (to - from) * w, h, r, Look.Accent);
        }
    }
}
