using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using Pacific2027.WarRoom;
using UnityEngine.UI;
using Image = UnityEngine.UI.Image;

// The few Unity types the pages name.
namespace UnityEngine
{
    public struct Color { public int A, R, G, B; }
    public struct Vector2 { public float x, y; public Vector2(float a, float b) { x = a; y = b; } }
    public class RectTransform { public float X, Y; public Vector2 sizeDelta; }
}
namespace UnityEngine.UI
{
    public class Graphic { public UnityEngine.RectTransform rectTransform = new UnityEngine.RectTransform(); public UnityEngine.Color color; public Action<System.Drawing.Graphics, Graphic> Paint; }
    public class Image : Graphic { }
    public class Text : Graphic { public string text; public int Size, Side; public bool Bold, One; }
}

namespace Pacific2027.WarRoom
{
    using Color = UnityEngine.Color;

    // As in WarRoomPage.cs and ShipList.cs, without what reads the campaign.
    internal sealed class WarRoomPage
    {
        internal sealed class Report { public string Source, Chip, Words, Age, Text; public bool Warning; public char Grade; }
        public string Date, Side, Enemy, Day; public Paper OurPaper, TheirPaper; public List<Article> Ours = new(), Theirs = new(); public List<Report> Intel = new();
        public bool HasWill; public List<double> OurWill, TheirWill;
    }
    internal sealed class ShipLine { public string Unit, Name, Air, Surface, Active, Passive, Helicopters, Price, Owned; public (int Aaw, int Asuw, int Asw) Rating; }

    internal sealed partial class WarRoomScreen
    {
        private readonly List<Graphic> _all = new(); private string _wanted; private static readonly Graphics Measure = Graphics.FromImage(new Bitmap(1, 1)); private static readonly StringFormat Tight = new(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip };
        private static Color Rgb(int c, int a = 255) => new() { A = a, R = c >> 16 & 255, G = c >> 8 & 255, B = c & 255 };
        private static System.Drawing.Color C(Color c) => System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
        private static readonly Dictionary<int, Font> Fonts = new();
        private static Font F(Text t) { int k = t.Size * 2 + (t.Bold ? 1 : 0); return Fonts.TryGetValue(k, out var f) ? f : Fonts[k] = new Font("Roboto", t.Size, t.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
        private static float WideOf(Text t, string s) => Measure.MeasureString(s, F(t), 100000, Tight).Width;
        private static List<string> Rows(Text t)
        {
            if (t.One) return new() { t.text }; var rows = new List<string>();
            foreach (var part in t.text.Split('\n')) { string row = ""; foreach (var word in part.Split(' ')) { string next = row == "" ? word : row + " " + word; if (row != "" && WideOf(t, next) > t.rectTransform.sizeDelta.x) { rows.Add(row); row = word; } else row = next; } rows.Add(row); }
            return rows;
        }
        private T Add<T>(T g, float x, float y, float w, float h, Color c) where T : Graphic { g.rectTransform.X = x; g.rectTransform.Y = y; g.rectTransform.sizeDelta = new(w, h); g.color = c; _all.Add(g); return g; }
        private Image Box(float x, float y, float w, float h, Color c) => Add(new Image { Paint = (g, me) => { using var b = new SolidBrush(C(me.color)); g.FillRectangle(b, me.rectTransform.X, me.rectTransform.Y, me.rectTransform.sizeDelta.x, me.rectTransform.sizeDelta.y); } }, x, y, w, h, c);
        private Text Put(string text, float x, float y, float w, int size, Color c, bool bold = false) => Add(new Text { text = text ?? "", Size = size, Bold = bold, Side = -1, Paint = (g, me) =>
        {
            var t = (Text)me; using var b = new SolidBrush(C(t.color)); var f = F(t); float asc = f.FontFamily.GetCellAscent(f.Style) * t.Size / (float)f.FontFamily.GetEmHeight(f.Style), yy = t.rectTransform.Y + 0.927f * t.Size - asc;
            foreach (var row in Rows(t)) { float over = t.rectTransform.sizeDelta.x - WideOf(t, row); g.DrawString(row, f, b, t.rectTransform.X + (t.Side < 0 ? 0 : t.Side == 0 ? over / 2 : over), yy, Tight); yy += t.Size * 1.172f; }
        } }, x, y, w, size * 1.4f, c);
        private Text Mid(string text, float x, float y, float w, float h, int size, Color c, bool bold = false, int side = -1)
        {
            var t = Put(text, x, y + h / 2 - (0.927f - 0.3555f) * size, w, size, c, bold); t.Side = side; t.One = true; string s = t.text;
            for (int i = 0; i < 6 && s.Length > 1 && Wide(t) > w; i++) { s = s[..Math.Max(1, Math.Min(s.Length - 1, (int)(s.Length * w / Wide(t))))].TrimEnd(' ', ',', '·'); t.text = s + "…"; }
            return t;
        }
        private Graphic Photo(string file, float x, float y, float w, float h) => file == null ? null : Box(x, y, w, h, Rgb(0x4A5A68));
        private void Unit(string unit, float x, float y, float w, float h) { if (unit != null) Box(x + 4, y + h * 0.55f, w - 8, h * 0.25f, Rgb(0x7D8892)); }
        private void Graph(float[] v, float x, float y, float w, float h, Color c) => Add(new Graphic { Paint = (g, me) => { using var p = new Pen(C(c), 3); g.DrawLines(p, v.Select((a, i) => new PointF(x + w * i / (v.Length - 1), y + h * (1 - a))).ToArray()); } }, x, y, w, h, c);
        private static float High(Text t) => Rows(t).Count * t.Size * 1.172f;
        private static float Wide(Text t) => WideOf(t, t.text);
        private void Drop(Graphic g) => _all.Remove(g);
        private void Wipe() => _all.Clear();
        private void Again() { } private void Look(string u) { } private static void GoTo(TableRow r, bool open) { }

        private void Save(string file)
        {
            using var b = new Bitmap(1920, 1080); using var g = Graphics.FromImage(b); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.Clear(C(Back));
            Mid("14:20Z", W - Edge - 150, 0, 150, BarHigh, 30, Ink, true, 1); foreach (var x in _all) x.Paint?.Invoke(g, x); b.Save(file); Console.WriteLine(file);
            foreach (var t in _all.OfType<Text>()) { float r = t.rectTransform.X + t.rectTransform.sizeDelta.x, low = t.rectTransform.Y + High(t); if (r > W + 1 || low > H + 1) Console.WriteLine($"  outside the page: {t.text}"); }
        }

        internal static void All(string to)
        {
            var s = new WarRoomScreen(); var r = new Random(4); var at = new DateTime(2027, 5, 14, 14, 0, 0);
            var figures = new List<(string, string, string)> { ("BATTLES", "27", "19 won, 5 lost"), ("STRIKES", "41", ""), ("OUR LOSSES", "38", ""), ("ENEMY LOSSES", "112", "as far as we know") };
            void Begin(Tabs t) { s._tab = t; s.Clear("Friday 14 May 2027", figures); }
            var page = new WarRoomPage { Day = "DAY 37", Side = "United States and allies", Enemy = "China, Russia and North Korea", HasWill = true, OurPaper = new Paper { Name = "Pacific Stars", Us = "Allied forces", Them = "Chinese forces" }, TheirPaper = new Paper { Name = "People's Navy Daily", Loyal = true, Us = "Our forces", Them = "the invaders" } };
            page.OurWill = Enumerable.Range(0, 880).Select(i => 620 - i * 0.08 + 14 * Math.Sin(i / 40.0)).ToList(); page.TheirWill = Enumerable.Range(0, 880).Select(i => 880 - i * 0.31 + 9 * Math.Sin(i / 55.0)).ToList();
            string[] where = { "Sea of Japan", "Luzon Strait", "Magong (Penghu)", "East China Sea", "Yellow Sea", "Mischief Reef", "Philippine Sea" };
            for (int i = 0; i < 7; i++)
            {
                var f = new BattleFacts { Id = i * 7 + 3, At = at.AddHours(-9 * i), Where = where[i], Won = i % 3 != 2, Lost = i % 3 == 2, Ours = new Losses { Aircraft = i, Ships = i % 3 == 2 ? 1 : 0, Names = i % 3 == 2 ? new() { "Milius" } : new() }, Theirs = new Losses { Ships = 1 + i % 3, Aircraft = 4 } };
                if (i == 3) { f.StrikeOn = "Ningbo"; f.StrikeText = "24 of 32 missiles hit. Runway out for 30 h, 6 aircraft destroyed on the ground."; f.OurStrike = true; }
                var a = News.Write(f, page.OurPaper, true); a.Photo = i % 4 == 3 ? null : "x"; page.Ours.Add(a); a = News.Write(f, page.TheirPaper, false); a.Photo = i % 2 == 0 ? "x" : null; page.Theirs.Add(a);
            }
            string[] said = { "A surface group of three to five ships left Zhanjiang after dark, heading east. A replenishment ship is believed to be with it.", "Heavy radio traffic at Longtian: a strike may be in preparation within the next 12 hours.", "Fishing boats report a submarine on the surface north of the Batanes.", "Two of the brigades at Shantou have left their garrison." };
            for (int i = 0; i < 14; i++) { char g = "BACDBF"[i % 6]; page.Intel.Add(new WarRoomPage.Report { Source = new[] { "Signals intelligence", "Satellite pass", "Coast watchers", "Human source in Fujian" }[i % 4], Grade = g, Chip = g + "" + (1 + i % 5), Words = g < 'C' ? "Usually reliable, probably true" : "Not usually reliable, doubtful", Age = i == 0 ? "2 hours ago" : $"{i + 2} hours ago", Text = said[i % 4], Warning = i == 1 || i == 5 }); }
            Begin(Tabs.Front); s.Draw(page); s.Save(Path.Combine(to, "warroom-front.png"));

            List<TablePart> Parts(params (string Head, int N, Func<int, TableRow> Row)[] of) => of.Select(p => new TablePart { Head = p.Head + "   ·   " + p.N, Rows = Enumerable.Range(0, p.N).Select(p.Row).ToList() }).ToList();
            Begin(Tabs.Fleets); s.Table(false, Parts(("At sea", 23, i => new TableRow { Unit = "x", Name = i % 5 == 1 ? "Abraham Lincoln Carrier Strike Group" : $"Destroyer Squadron {i + 9}", Line = $"{2 + i % 5} ships  ·  Hunt  ·  Philippine Sea, 140 nm east of Luzon", Right = i % 6 == 2 ? "fuel 18 %  ·  ammo 64 %" : "fuel 71 %  ·  ammo 92 %", Low = i % 6 == 2, Alert = i % 7 == 3 ? "worst damage 24 %" : null }), ("In port", 21, i => new TableRow { Unit = "x", Name = $"Coastal Group {i + 1}", Line = "3 ships  ·  Yokosuka", Right = "fuel 100 %  ·  ammo 100 %" }))); s.Save(Path.Combine(to, "warroom-fleets.png"));
            Begin(Tabs.Air); s.Table(false, Parts(("In the air", 12, i => new TableRow { Unit = "x", Name = $"Viper {i + 1}", Line = "4 F-16C Block 50  ·  CAP  ·  Sea of Japan", Right = "fuel 62 %", Alert = i == 4 ? "1 lost" : null }), ("Aboard carriers", 4, i => new TableRow { Unit = "x", Name = "George Washington", Line = "24 F/A-18E Super Hornet, 14 F-35C, 5 EA-18G", Right = "61 aboard" }), ("Squadrons", 58, i => new TableRow { Unit = "x", Name = $"{i + 11}th Fighter Squadron", Line = "Kadena Air Base  ·  18 F-15EX Eagle II", Right = i % 9 == 4 ? "0 ready" : "14 ready  ·  2 up", Low = i % 9 == 4, Alert = i % 11 == 6 ? "runway out, 14 h" : null }))); s.Save(Path.Combine(to, "warroom-air.png"));
            Begin(Tabs.Bases); s.Table(false, Parts(("Japan", 14, i => new TableRow { Unit = "x", Name = "Sasebo / Omura", Line = "6 ships  ·  12 aircraft, 9 ready", Right = i % 4 == 1 ? "fuel 22 %  ·  arms 71 %" : "fuel 94 %  ·  arms 88 %", Low = i % 4 == 1 }), ("South Korea", 9, i => new TableRow { Unit = "x", Name = "Busan", Line = "Naval base, shipyard", Right = "fuel 100 %  ·  arms 100 %" }), ("Philippines", 7, i => new TableRow { Name = "Basa", Line = "Airfield", Right = "" }))); s.Save(Path.Combine(to, "warroom-bases.png"));

            List<(string, List<ShipLine>)> Lines(bool foe) => new[] { "Carriers", "Cruisers", "Destroyers", "Frigates", "Corvettes", "Submarines" }.Select((k, n) => (k, Enumerable.Range(0, n == 2 ? 11 : 3 + n).Select(i => new ShipLine { Unit = k + i, Name = foe ? $"Type {52 + i}D Luyang class ({k.TrimEnd('s')})" : $"Arleigh Burke-class Flight II{i} (055-Late)", Rating = (Math.Max(4, 96 - 7 * i - 5 * n), Math.Max(4, 80 - 6 * i), Math.Max(0, 60 - 9 * i)), Air = foe ? "~190 nm" : "212 nm", Surface = "24 nm", Active = "11 nm", Passive = "35 nm", Helicopters = "2", Price = "340", Owned = foe ? (i % 3 == 0 ? "2" : "0") : "12 / 18*" }).ToList())).ToList();
            Begin(Tabs.Ships); s.Ships(Lines(false), Lines(true), false); s.Save(Path.Combine(to, "warroom-ships.png"));
            Begin(Tabs.Enemy); s.Ships(Lines(false), Lines(true), true); s.Save(Path.Combine(to, "warroom-enemy.png"));
        }
    }
}

internal static class Program { static void Main(string[] a) { Directory.CreateDirectory(a[0]); WarRoomScreen.All(a[0]); } }
