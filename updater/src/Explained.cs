// What each start-up setting does, in words and as a picture. The words follow the firmware (src/options.c, src/voice.cpp).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace JunaUpdater
{
    static class Explained
    {
        static readonly string[] Screens =
        {
            "Her animated face. With the lever at the speech bubble she speaks her lines, and at the microphone she sings.",
            "Her face, with her lines written across the bottom as she speaks them. The lever works as with Juna.",
            "Voice, chord, vowel and pitch as large text. Handy for tuning.",
            "A live picture of her sound wave, with the note at the top.",
            "A dark screen. She sings as usual.",
            "Birds on five wires. VOWEL opens their beaks and colours the bulbs, PITCH picks the wire, and CHORD adds birds."
        };

        // What the setting is, and what the chosen value does. value: the words in the list.
        public static string[] Text(string what, int at, string value)
        {
            bool off = value == "Off";
            switch (what)
            {
                case "Screen": return new[] { "What her screen shows when she is switched on.", Screens[at] };
                case "Babble": return new[] { "She sings and speaks a made-up language. The VOWEL knob picks the dialect. With no GATE or CLOCK cable she talks by herself. On a face screen, set the lever to the microphone.",
                    new[] { "She sings as the maker made her.", "Every note gets a syllable.", "About half of the words. Plain vowels between them.", "About a fifth of the words, with long rests when she talks by herself." }[at] };
                case "Vibrato": return new[] { "How far her pitch wavers on a held note. 100 cents is one semitone.", off ? "A steady pitch." : value == "Almost off" ? "Too little to notice." : value.StartsWith("12 ") ? "The maker's setting." : "Up and down by about " + value.Replace(" (set with the knob)", "") + (value.StartsWith("3 ") ? ", hardly noticeable." : value.StartsWith("48 ") ? ", about half a semitone." : ".") };
                case "Vibrato speed": return new[] { "How fast her pitch wavers. It does nothing when Vibrato is off.", at == 0 ? "Each of her voices keeps its own speed." : at + 2 + " waves a second, for every voice." };
                case "Glide": return new[] { "How slowly she slides from one note to the next. The number is roughly how long most of the slide takes.", off ? "She jumps straight to the next note." : value == "Almost off" ? "Too quick to notice." : value.StartsWith("60 ") ? "The maker's setting." : "About " + value.Replace(" (set with the knob)", "") + (value.StartsWith("15 ") ? ", a quick slide." : value.StartsWith("240 ") ? ", a slow slide." : ".") };
                case "Glide style": return new[] { "Which notes she slides into. It needs a cable in GATE.", at == 0 ? "Only notes that follow on without a gap. After a gap she starts right on the note." : "Every note, also after a gap." };
                case "Note tail": return new[] { "How long a note rings on after its gate ends. It needs a cable in GATE, and does nothing while Babble is on.", new[] { "Each voice fades in its own time.", "Fades twice as slowly.", "Fades four times as slowly.", "Fades twice as fast, for short notes." }[at] };
                case "Clocked chord": return new[] { "What a clock does to a chord. It needs a cable in CLOCK, and CHORD turned up.", at == 0 ? "The chord's extra notes take turns, one for each clock pulse." : "The whole chord sounds together, all the time." };
                default: return new[] { "Whether she makes sound as soon as she is switched on.", at == 0 ? "She sings right away. On a face screen, only with the lever at the microphone." : "She starts silent. Tap SHH to let her sing." };
            }
        }

        static float Number(string s)                       // "24 cents" is 24; words are 0
        {
            float v; return float.TryParse(s.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        // The picture, 292 x 180.
        public static void Draw(Graphics g, string what, int at, string value, string depth, string rate)
        {
            Color gold = Look.Gold, dim = Color.FromArgb(104, 86, 158), pale = Look.Pale;
            if (what == "Screen") { Pic.Box(g, 0, 0, 292, 180, 8, Look.Panel); using (var p = new Pen(gold, 1.6f)) g.DrawRectangle(p, 63, 7, 166, 166); Pic.YunaScreen(g, at, 68, 12, 156); return; }
            Pic.Box(g, 0, 0, 292, 180, 8, Look.Plum);
            switch (what)
            {
                case "Babble":
                    string[] words = { "ba", "lo", "mi", "da", "ru", "ne", "so", "ti", "la", "bo" };
                    for (int i = 0; i < 10; i++)
                    {
                        bool say = at == 1 || (at == 2 && i % 2 == 0) || (at == 3 && i % 5 == 0);
                        float x = 14 + i % 5 * 54, y = 36 + i / 5 * 60;
                        if (say) { using (var b = new SolidBrush(gold)) g.FillPolygon(b, new[] { new PointF(x + 10, y + 30), new PointF(x + 10, y + 44), new PointF(x + 24, y + 30) }); Pic.Box(g, x, y, 48, 34, 10, gold); }
                        else Pic.Edge(g, x + 1, y + 1, 46, 32, 10, dim, 2);
                        Pic.Text(g, say ? words[i] : "ah", 16, say ? FontStyle.Bold : FontStyle.Regular, say ? Look.Plum : pale, x, y + 6, 48, 24, StringAlignment.Center);
                    }
                    break;
                case "Vibrato": case "Vibrato speed":
                    float cents = Number(depth), hz = Number(rate); if (hz == 0) hz = 5;              // (By voice: most of them use 5)
                    Pic.Lines(g, dim, 1.5f, 16, 90, 276, 90);
                    var w = new PointF[261];
                    for (int i = 0; i < w.Length; i++) w[i] = new PointF(16 + i, 90 - (cents == 0 ? 0 : 6 + cents * 1.05f) * (float)Math.Sin(i / 260.0 * hz * 2 * Math.PI));
                    using (var p = new Pen(gold, 4) { LineJoin = LineJoin.Round }) g.DrawLines(p, w);
                    Pic.Text(g, "pitch", 12, FontStyle.Regular, pale, 14, 8, 100, 18); Pic.Text(g, "1 second", 12, FontStyle.Regular, pale, 178, 158, 100, 18, StringAlignment.Far);
                    break;
                case "Glide": Notes(g, false, true, Number(value) * .15f, gold, dim, pale); break;
                case "Glide style": Notes(g, true, at == 1, 9, gold, dim, pale); break;
                case "Note tail":
                    float[] k = { 1, 2, 4, .5f };
                    Pic.Box(g, 20, 138, 90, 14, 3, dim); Pic.Text(g, "gate", 12, FontStyle.Regular, pale, 18, 155, 90, 18);
                    var e = new PointF[172]; e[0] = new PointF(110, 124); e[171] = new PointF(278, 124);
                    for (int i = 0; i < 170; i++) e[i + 1] = new PointF(110 + i * .99f, 124 - 84 * (float)Math.Exp(-i / (22.0 * k[at])));
                    using (var b = new SolidBrush(gold)) g.FillPolygon(b, e);
                    using (var b = new SolidBrush(pale)) g.FillPolygon(b, new[] { new PointF(20, 124), new PointF(28, 40), new PointF(110.5f, 40), new PointF(110.5f, 124) });
                    Pic.Text(g, "tail", 12, FontStyle.Regular, gold, 180, 155, 98, 18, StringAlignment.Far); Pic.Text(g, "note", 12, FontStyle.Regular, pale, 18, 16, 90, 18);
                    break;
                case "Clocked chord":
                    for (int i = 0; i < 6; i++)
                    {
                        float x = 20 + i * 43; Pic.Box(g, x, 146, 8, 12, 2, dim);
                        for (int n = 0; n < 3; n++) if (at == 1 || i % 3 == n) Pic.Box(g, x, 88 - n * 30, at == 1 ? 43 : 36, 14, at == 1 ? 0 : 5, gold); else Pic.Box(g, x, 94 - n * 30, 36, 2, 1, dim);
                    }
                    Pic.Box(g, 20, 118, 254, 14, 5, pale); Pic.Text(g, "clock", 12, FontStyle.Regular, pale, 18, 161, 100, 18); Pic.Text(g, "chord", 12, FontStyle.Regular, gold, 18, 6, 100, 18);
                    break;
                default:
                    using (var b = new SolidBrush(at == 0 ? gold : dim)) g.FillPolygon(b, new[] { new PointF(86, 74), new PointF(106, 74), new PointF(134, 48), new PointF(134, 132), new PointF(106, 106), new PointF(86, 106) });
                    if (at == 0) using (var p = new Pen(gold, 6) { StartCap = LineCap.Round, EndCap = LineCap.Round }) for (int i = 1; i < 4; i++) g.DrawArc(p, 134 - i * 22, 90 - i * 22, i * 44, i * 44, -42, 84);
                    else Pic.Lines(g, pale, 6, 158, 74, 190, 106, 174, 90, 190, 74, 158, 106);
                    break;
            }
        }

        // Three notes going up, as pitch against time. gap: a silence before the last one. slide: the last one is slid into as well.
        static void Notes(Graphics g, bool gap, bool slide, float time, Color gold, Color dim, Color pale)
        {
            float[] from = { 18, 102, gap ? 204 : 186 }, to = { 102, gap ? 180 : 186, 274 }; float[] y = { 126, 84, 42 };
            float at = y[0];
            for (int i = 0; i < 3; i++) Pic.Lines(g, dim, 1.5f, 18, y[i], 274, y[i]);
            for (int i = 0; i < 3; i++)
            {
                if (time < 1 || (i == 2 && !slide)) at = y[i];
                var p = new List<float>(); if (i > 0 && !(gap && i == 2)) { p.Add(from[i]); p.Add(y[i - 1]); }
                for (float x = from[i]; x <= to[i]; x += 1.5f) { p.Add(x); p.Add(at); if (time >= 1) at += (y[i] - at) * (1 - (float)Math.Exp(-1.5 / time)); }
                Pic.Lines(g, gold, 5, p.ToArray());
                if (gap) Pic.Box(g, from[i], 148, to[i] - from[i] - 5, 8, 2, dim);
            }
            Pic.Text(g, "pitch", 12, FontStyle.Regular, pale, 14, 8, 100, 18); if (gap) Pic.Text(g, "gate", 12, FontStyle.Regular, pale, 14, 160, 100, 18);
        }
    }
}
