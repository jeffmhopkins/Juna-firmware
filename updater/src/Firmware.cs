// What the updater knows about firmware images and the settings log. No Windows calls in here, so the tests run it anywhere.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace JunaUpdater
{
    public static class Flash
    {
        public const uint Base = 0x08000000;
        public const int Sector = 0x20000;                  // 128 KB
        public const int AppSectors = 7;                    // firmware lives in sectors 0-6; sector 7 holds settings
        public const int AppSize = AppSectors * Sector;     // 917,504 bytes: what a backup holds
        public const int Word = 32;                         // the smallest piece the chip can write
        public const uint Log1 = 0x080E0000;                // the settings log: sector 7 of either bank
        public const uint Log2 = 0x081E0000;
    }

    public enum ImageKind { Blank, Damaged, Maker, Modified, Unknown }

    public sealed class ImageInfo
    {
        public ImageKind Kind;
        public string Version = "";
        public bool HasTag;                                 // carries Yuna's version tag somewhere
        public bool Menu, Babble;                           // Juna: has the SHH menu's settings, has Babble
        public bool Runnable { get { return Kind == ImageKind.Maker || Kind == ImageKind.Modified; } }
        public string Name
        {
            get
            {
                switch (Kind)
                {
                    case ImageKind.Maker: return "Yuna " + Version + " (the maker's firmware)";
                    case ImageKind.Modified: return Babble ? "Juna with Babble" : Menu ? "Juna" : "a modified Yuna " + Version;
                    case ImageKind.Blank: return "nothing (empty)";
                    case ImageKind.Damaged: return "firmware that is not complete";
                    default: return "something that is not Yuna firmware";
                }
            }
        }
    }

    public static class Image
    {
        static readonly byte[] Tag = Encoding.ASCII.GetBytes("YUNAFWV\0");

        public static uint U32(byte[] d, int o) { return (uint)(d[o] | d[o + 1] << 8 | d[o + 2] << 16 | d[o + 3] << 24); }
        public static void PutU32(byte[] d, int o, uint v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); d[o + 2] = (byte)(v >> 16); d[o + 3] = (byte)(v >> 24); }

        public static int Find(byte[] d, byte[] what)
        {
            for (int i = 0; i + what.Length <= d.Length; i++)
            {
                int k = 0;
                while (k < what.Length && d[i + k] == what[k]) k++;
                if (k == what.Length) return i;
            }
            return -1;
        }
        static bool Has(byte[] d, string s) { return Find(d, Encoding.ASCII.GetBytes(s)) >= 0; }

        public static bool AllFF(byte[] d, int from, int count)
        {
            for (int i = from; i < from + count; i++) if (d[i] != 0xFF) return false;
            return true;
        }

        // The first two words of a runnable image: a stack in RAM and an entry point inside the firmware area.
        static bool VectorsOk(byte[] d) { return VectorsOk(d, Math.Min(d.Length, Flash.AppSize)); }
        public static bool VectorsOk(byte[] d, int size)
        {
            if (d.Length < 1024) return false;
            uint sp = U32(d, 0), pc = U32(d, 4);
            bool ram = (sp > 0x20000000 && sp <= 0x20020000) || (sp > 0x24000000 && sp <= 0x24080000) || (sp > 0x30000000 && sp <= 0x30048000);
            return ram && (sp & 3) == 0 && (pc & 1) == 1 && pc > Flash.Base && pc < Flash.Base + (uint)size;
        }

        public static ImageInfo Inspect(byte[] d)
        {
            var r = new ImageInfo();
            int t = Find(d, Tag);
            r.HasTag = t >= 0 && t + 12 <= d.Length;
            if (r.HasTag) { uint v = U32(d, t + 8); r.Version = (v / 1000) + "." + (v / 100 % 10) + "." + (v % 100); }
            r.Menu = Has(d, "Clocked chord");
            r.Babble = r.Menu && Has(d, "VOWEL picks dialect");
            bool ok = VectorsOk(d);
            if (ok && r.HasTag) r.Kind = r.Menu || Has(d, "String lights") ? ImageKind.Modified : ImageKind.Maker;
            else if (AllFF(d, 0, d.Length)) r.Kind = ImageKind.Blank;
            else if (r.HasTag) r.Kind = ImageKind.Damaged;
            // Our own installs write the first flash word last, so an interrupted one leaves the start empty.
            else if (d.Length >= 1024 && AllFF(d, 0, Flash.Word)) r.Kind = ImageKind.Damaged;
            else r.Kind = ImageKind.Unknown;
            return r;
        }

        // null if the file can be installed, or a sentence saying why not.
        public static string WhyNot(byte[] d)
        {
            if (d.Length >= 4 && d.Length > 512 && !VectorsOk(d) && Find(d, Tag) >= 0)
                return "This looks like a card update file (YUNA.UPD) or a damaged file, not a firmware .bin.";
            if (d.Length > Flash.AppSize) return "This file is too large to be Yuna firmware.";
            ImageInfo i = Inspect(d);
            return i.Runnable ? null : "This file is not firmware for Yuna.";
        }

        public static byte[] PadTo(byte[] d, int size)
        {
            var r = new byte[size];
            for (int i = 0; i < size; i++) r[i] = i < d.Length ? d[i] : (byte)0xFF;
            return r;
        }
        public static bool StartsWith(byte[] flash, byte[] image)
        {
            if (flash.Length < image.Length) return false;
            for (int i = 0; i < image.Length; i++) if (flash[i] != image[i]) return false;
            return true;
        }
        public static bool Same(byte[] a, byte[] b) { return a.Length == b.Length && StartsWith(a, b); }
        public static string Sha(byte[] d)
        {
            using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(d)).Replace("-", "").ToLowerInvariant();
        }

        public static byte[] Embedded(string name)
        {
            using (Stream s = typeof(Image).Assembly.GetManifestResourceStream(name))
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }
    }

    // The settings log (src/settings.c): 32-byte records appended in sector 7 of a flash bank. Kind 'YST1' holds the screen
    // mode and the maker's update state, kind 'JPR1' the SHH menu's settings. The bank whose newest YST1 record has the
    // higher sequence number is the live one. The chip's USB loader cannot write bank 2 on some STM32H743 revisions, so
    // the updater reads both banks but always writes to bank 1, with a sequence number that makes it the live one.
    public sealed class SettingsLog
    {
        public const int Rec = 32, Slots = Flash.Sector / Rec, NPrefs = 20;
        const uint MagicScreen = 0x31545359, MagicPrefs = 0x3152504A;
        public const int Vibrato = 1, Glide = 2, VibratoSpeed = 3, GlideStyle = 4, Tail = 5, ClockChord = 6, PowerOn = 7, Babble = 8;

        public int Screen = 5;                              // String lights is Juna's default
        public byte[] Prefs = new byte[NPrefs];             // 0 = never set
        byte[] screenRec = new byte[Rec];                   // the live records, or zeros
        uint prefSeq;                                       // the highest in either bank, so that a new record wins
        int free1;                                          // first free slot in bank 1
        bool haveScreen;

        static uint Sum(byte[] d, int o)
        {
            uint s = 0x5A5A1234;
            unchecked { for (int i = 0; i < 7; i++) { s ^= Image.U32(d, o + i * 4); s = (s << 5) | (s >> 27); s += 0x9E3779B9; } }
            return s;
        }
        static bool Valid(byte[] d, int o, uint magic) { return Image.U32(d, o) == magic && Image.U32(d, o + 28) == Sum(d, o); }

        static int Scan(byte[] log, out int free)           // as yt_settings_scan()
        {
            int last = -1; uint best = 0; free = Slots;
            for (int i = 0; i < Slots; i++)
            {
                int o = i * Rec;
                if (Image.AllFF(log, o, Rec)) { free = i; break; }
                if (Valid(log, o, MagicScreen) && (last < 0 || Image.U32(log, o + 4) >= best)) { last = i; best = Image.U32(log, o + 4); }
            }
            return last;
        }

        public static SettingsLog Read(byte[] bank1, byte[] bank2)   // as settings_load()
        {
            var s = new SettingsLog();
            int f1, f2;
            int l1 = Scan(bank1, out f1), l2 = Scan(bank2, out f2);
            s.free1 = f1;
            byte[] live = bank2; int at = l2, free = f2;
            if (l1 >= 0 && (l2 < 0 || Image.U32(bank1, l1 * Rec + 4) >= Image.U32(bank2, l2 * Rec + 4))) { live = bank1; at = l1; free = f1; }
            if (at >= 0)
            {
                Array.Copy(live, at * Rec, s.screenRec, 0, Rec);
                s.haveScreen = true;
                s.Screen = s.screenRec[8] > 5 ? 5 : s.screenRec[8];
            }
            uint seq = 0;
            for (int i = 0; i < free; i++)
                if (Valid(live, i * Rec, MagicPrefs) && Image.U32(live, i * Rec + 4) >= seq)
                {
                    seq = Image.U32(live, i * Rec + 4);
                    Array.Copy(live, i * Rec + 8, s.Prefs, 0, NPrefs);
                }
            foreach (byte[] log in new[] { bank1, bank2 })
                for (int i = 0; i < Slots; i++)
                    if (Valid(log, i * Rec, MagicPrefs)) s.prefSeq = Math.Max(s.prefSeq, Image.U32(log, i * Rec + 4));
            return s;
        }

        // The records that store Screen and Prefs, and where they go in bank 1. eraseFirst: the log there is full (or not a log).
        public byte[] Append(out uint address, out bool eraseFirst)
        {
            eraseFirst = free1 + 2 > Slots;
            address = Flash.Log1 + (uint)((eraseFirst ? 0 : free1) * Rec);
            var r = new byte[2 * Rec];
            if (haveScreen) Array.Copy(screenRec, r, Rec);
            Image.PutU32(r, 0, MagicScreen);
            Image.PutU32(r, 4, unchecked(Image.U32(r, 4) + 1));
            r[8] = (byte)Screen;
            Image.PutU32(r, 28, Sum(r, 0));
            Image.PutU32(r, Rec, MagicPrefs);
            Image.PutU32(r, Rec + 4, unchecked(prefSeq + 1));
            Array.Copy(Prefs, 0, r, Rec + 8, NPrefs);
            Image.PutU32(r, Rec + 28, Sum(r, Rec));
            return r;
        }

        // Knob settings are stored as a byte 1..254 for 0..1 (menu_code / menu_decode); the value goes with the square.
        static double X(byte c) { return c < 1 ? 0.5 : c > 254 ? 1.0 : (c - 1) / 253.0; }   // never set = the middle
        public static double Cents(byte c) { double x = X(c); return x < 0.04 ? 0 : 48 * x * x; }
        public static double GlideMs(byte c) { double x = X(c); return x < 0.04 ? 0 : 240 * x * x; }
        public static readonly byte[] KnobSteps = { 1, 64, 90, 128, 180, 254 };           // off, 1/16, 1/8, 1/4, 1/2, all
    }
}
