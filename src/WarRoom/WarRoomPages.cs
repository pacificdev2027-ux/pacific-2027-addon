using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Pacific2027.WarRoom;

/// <summary>The war room's six pages, in the colours and shapes of the game's own windows. Draws only through WarRoomKit.cs, so the preview tool (tools\warroom) can draw them too.</summary>
internal sealed partial class WarRoomScreen
{
    private const float W = 1920, H = 1080, Edge = 24, BarHigh = 60, TabHigh = 38, Top = BarHigh + TabHigh + 16, Foot = H - 20, Strip = 32;
    private static readonly Color Back = Rgb(0x1E1F22), Panel = Rgb(0x242629), Bar = Rgb(0x2B2D31), Raised = Rgb(0x393D40), Lines = Rgb(0x3F4147), RowRule = Rgb(0x303237),
        Ink = Rgb(0xD7D7D7), Soft = Rgb(0x949AA1), HeadInk = Rgb(0x7C8189), Orange = Rgb(0xF0A030), OnOrange = Rgb(0x1E1F22), Hover = Rgb(0xC04A3C), Blue = Rgb(0x277DCD), Red = Rgb(0xD35B55), Amber = Rgb(0xD8A03A), Clear0 = Rgb(0x242629, 0);

    /// <summary>Something to click. Under the mouse it turns red and its texts white, as the game's own buttons do.</summary>
    private sealed class Spot { public RectTransform At; public Graphic Tint; public Color Plain, Lit = Hover; public Action Do; public readonly List<(Text Text, Color Plain)> Texts = new List<(Text, Color)>(); public Spot With(params Text[] of) { foreach (var t in of) if (t != null) Texts.Add((t, t.color)); return this; } }
    private readonly List<Spot> _spots = new List<Spot>(); private Spot _over;
    private enum Tabs { Front, Fleets, Air, Bases, Ships, Enemy }
    private Tabs _tab; private int _from, _rows;

    private void Clear(string date, List<(string Head, string Figure, string More)> figures)
    {
        Wipe(); _spots.Clear(); _over = null;
        Box(0, 0, W, BarHigh, Bar); Box(0, BarHigh, W, TabHigh, Back); Box(0, BarHigh + TabHigh, W, 1, Lines);
        Mid("WAR ROOM", Edge, 0, 200, BarHigh, 26, Ink, true); Mid(date, Edge + 196, 0, 360, BarHigh, 18, Soft);
        float x = 640;
        foreach (var (head, figure, more) in figures)
        {
            const float w = 254;
            Box(x, 9, 2, BarHigh - 18, Lines); Mid(head, x + 14, 10, w - 20, 16, 13, HeadInk, true);
            var n = Mid(figure, x + 14, 28, w - 24, 24, 20, Ink, true); float used = Wide(n) + 10;
            if (more != "") Mid(more, x + 14 + used, 30, w - 24 - used, 24, 14, Soft);
            x += w;
        }
        x = Edge;
        foreach (var (text, tab) in new[] { ("Front page", Tabs.Front), ("Fleets", Tabs.Fleets), ("Air", Tabs.Air), ("Bases", Tabs.Bases), ("Ships", Tabs.Ships), ("Enemy ships", Tabs.Enemy) })
        {
            bool on = _tab == tab; float w = 48 + text.Length * 9; var box = Box(x, BarHigh + 2, w, TabHigh - 2, on ? Panel : Back);
            var t = Mid(text, x, BarHigh + 2, w, TabHigh - 4, 17, on ? Orange : Soft, on, 0); if (on) Box(x, BarHigh + TabHigh - 2, w, 2, Orange);
            var go = tab; if (!on) _spots.Add(new Spot { At = box.rectTransform, Tint = box, Plain = Back, Do = () => { _tab = go; _from = _redFrom = 0; Again(); } }.With(t)); x += w + 4;
        }
    }

    /// <summary>A window of the page: a border, a strip with its name, and room below.</summary>
    private void Frame(string name, float x, float y, float w, float h, string right = null, Color? edge = null)
    {
        Box(x, y, w, h, Lines); Box(x + 1, y + 1, w - 2, h - 2, Panel); Box(x + 1, y + 1, w - 2, Strip, Raised);
        if (edge != null) Box(x, y, 4, h, edge.Value);
        Mid(name, x + 16, y + 1, w - 32 - (right == null ? 0 : 200), Strip, 16, Ink, true); if (right != null) Mid(right, x + w - 316, y + 1, 300, Strip, 14, Soft, false, 1);
    }

    private Spot Button(string text, float x, float y, float w, float h, int size, Action act, bool on = false)
    {
        var box = Box(x, y, w, h, on ? Orange : Raised); var t = Mid(text, x, y, w, h, size, on ? OnOrange : Ink, on, 0);
        var s = new Spot { At = box.rectTransform, Tint = box, Plain = box.color, Do = act }.With(t); if (on) { s.Lit = s.Plain; s.Texts.Clear(); }
        _spots.Add(s); return s;
    }

    // ----- tables ----------------------------------------------------------------------------------------------

    private const int Columns = 3, Deep = 20, Slots = Columns * Deep;
    private const float RowHigh = 45, TableTop = 154;

    private void Table(bool setting, List<TablePart> parts)
    {
        var slots = new List<(string Head, TableRow Row)>();
        foreach (var p in parts)
        {
            if (slots.Count % Deep == Deep - 1) slots.Add((null, null)); // no heading alone at the foot of a column
            slots.Add((p.Head, null)); slots.AddRange(p.Rows.Select(r => ((string)null, r)));
        }
        _rows = slots.Count; _from = Math.Max(0, Math.Min(_from, Math.Max(0, (_rows - Slots + Deep - 1) / Deep * Deep)));
        Mid(setting ? "Lines can be clicked again once the battle being set up on the other monitor is played, resolved or left."
            : _tab == Tabs.Fleets ? "Click a group to find it on the map, or its port if it is docked. Manage opens the group, or the port it lies in."
            : _tab == Tabs.Air ? "Click a flight, carrier or squadron to find it on the map. Manage opens the flight, or air operations at the field or carrier."
            : "Click a base to find it on the map. Manage opens it.", Edge, 114, 1250, 26, 16, setting ? Amber : Soft);
        if (_rows > Slots) Mid($"Columns {_from / Deep + 1} to {Math.Min(_from + Slots - 1, _rows - 1) / Deep + 1} of {(_rows - 1) / Deep + 1}: turn the mouse wheel for the rest", W - Edge - 560, 114, 560, 26, 16, Orange, false, 1);
        if (_rows == 0) { Mid("Nothing to show.", Edge, TableTop, 600, 30, 20, Soft); return; }
        float wide = (W - 2 * Edge - (Columns - 1) * 16) / Columns;
        for (int c = 0; c < Columns && _from + c * Deep < _rows; c++)
        {
            int lines = Math.Min(Deep, _rows - _from - c * Deep); float x = Edge + c * (wide + 16);
            Box(x, TableTop - 1, wide, lines * RowHigh + 2, Lines); Box(x + 1, TableTop, wide - 2, lines * RowHigh, Panel);
        }
        for (int i = 0; i < Slots && _from + i < _rows; i++)
        {
            float x = Edge + i / Deep * (wide + 16), y = TableTop + i % Deep * RowHigh; var (head, r) = slots[_from + i];
            if (head != null) Heading(head, x + 1, y, wide - 2, RowHigh); else if (r != null) Line(r, x + 1, y, wide - 2);
        }
    }

    /// <summary>"Name   ·   count": the count goes to the right.</summary>
    private void Heading(string text, float x, float y, float w, float h)
    {
        int at = text.IndexOf("   ·   ", StringComparison.Ordinal);
        Box(x, y, w, h, Raised); Box(x, y, 3, h, Orange); Mid(at < 0 ? text : text.Substring(0, at), x + 15, y, w - 260, h, 18, Ink, true);
        if (at >= 0) Mid(text.Substring(at + 7), x + w - 245, y, 233, h, 15, Soft, false, 1);
    }

    private void Line(TableRow r, float x, float y, float wide)
    {
        const float pic = 80, button = 74; float high = RowHigh - 1, tx = x + pic + 18, end = x + wide - button - 14;
        var back = Box(x, y, wide - button - 6, high, Panel); Box(x, y + high, wide, 1, RowRule);
        Unit(r.Unit, x + 6, y + 4, pic, high - 8);
        var state = Mid(r.Right, end - 190, y + 22, 190, 20, 14, r.Low ? Amber : Soft, r.Low, 1);
        var alert = r.Alert == null ? null : Mid(r.Alert, end - 170, y + 3, 170, 20, 14, Red, true, 1);
        var name = Mid(r.Name, tx, y + 3, end - tx - (alert == null ? 0 : Wide(alert) + 10), 20, 16, Ink, true); var line = Mid(r.Line, tx, y + 22, end - tx - Wide(state) - 12, 20, 14, Soft);
        _spots.Add(new Spot { At = back.rectTransform, Tint = back, Plain = Panel, Do = () => GoTo(r, false) }.With(state, alert, name, line));
        Button("Manage", x + wide - button - 2, y + 7, button - 4, high - 14, 14, () => GoTo(r, true));
    }

    // ----- ships -----------------------------------------------------------------------------------------------

    private const int ShipRows = 18, RedRows = 32; private const float RedHigh = 28, RedWide = 440, OursWide = W - 2 * Edge - RedWide - 16, ShipTop = 192;
    private static readonly (string Head, float X, float W)[] ShipColumns = { ("CLASS", 92, 300), ("AIR", 400, 62), ("SURFACE", 478, 66), ("SUBS", 560, 62), ("SEES AIRCRAFT", 640, 110), ("SEES SHIPS", 762, 90), ("ACTIVE SONAR", 864, 104), ("PASSIVE SONAR", 980, 112), ("PLANES", 1104, 58), ("PRICE", 1174, 70), ("YOURS", 1256, 92) };
    private string _kind; private int _redFrom, _redRows; private RectTransform _redArea; // the Ships page: which kind (null: all), and how far the enemy's list is turned

    /// <summary>
    /// Left the comparison of the classes we have or can order, best of every kind first; right the enemy's classes, to look one up quickly. The enemy's page is the same the other way round, its figures estimates. Buttons on top choose the kind for both. A click on a ship on the left, or "Ref" on the right, opens the game's own card of the class on the first monitor.
    /// </summary>
    private void Ships(List<(string Kind, List<ShipLine> Rows)> ours, List<(string Kind, List<ShipLine> Rows)> theirs, bool enemy)
    {
        var kinds = ours.Select(p => p.Kind).Concat(theirs.Select(p => p.Kind)).Distinct().ToList(); if (_kind != null && !kinds.Contains(_kind)) _kind = null;
        float at = Edge;
        foreach (string k in new string[] { null }.Concat(kinds)) { string kind = k, text = kind ?? "All"; float w = 30 + text.Length * 8f; bool on = _kind == kind; Button(text, at, 112, w, 32, 15, () => { if (on) return; _kind = kind; _from = _redFrom = 0; Again(); }, on); at += w + 2; }

        var slots = Of(enemy ? theirs : ours); string about = enemy ? "~" : ""; _rows = slots.Count; _from = Math.Max(0, Math.Min(_from, Math.Max(0, _rows - ShipRows)));
        int shown = Math.Min(ShipRows, _rows - _from);
        Box(Edge, ShipTop - 34, OursWide, shown * RowHigh + 35, Lines); Box(Edge + 1, ShipTop - 33, OursWide - 2, shown * RowHigh + 33, Panel);
        foreach (var c in ShipColumns) Mid(!enemy ? c.Head : c.Head == "YOURS" ? "SUNK" : c.Head == "PRICE" ? "" : c.Head, Edge + c.X, ShipTop - 33, c.W + 8, 32, 13, HeadInk, true);
        for (int i = 0; i < shown; i++)
        {
            float y = ShipTop + i * RowHigh, high = RowHigh - 1; var (head, r) = slots[_from + i];
            if (head != null) { Heading(head, Edge + 1, y, OursWide - 2, RowHigh); continue; }
            var back = Box(Edge + 1, y, OursWide - 2, high, Panel); Box(Edge + 1, y + high, OursWide - 2, 1, RowRule); Unit(r.Unit, Edge + 8, y + 4, 74, high - 8);
            var spot = new Spot { At = back.rectTransform, Tint = back, Plain = Panel, Do = () => Look(r.Unit) }; _spots.Add(spot);
            var ratings = new[] { r.Rating.Aaw, r.Rating.Asuw, r.Rating.Asw };
            var text = new[] { Short(r.Name), Rated(ratings[0]), Rated(ratings[1]), Rated(ratings[2]), r.Air, r.Surface, r.Active, r.Passive, r.Helicopters, enemy ? "" : r.Price, enemy && r.Owned == "0" ? "\u2013" : r.Owned };
            for (int c = 0; c < text.Length; c++)
            {
                bool rating = c > 0 && c < 4;
                spot.With(Mid(text[c], Edge + ShipColumns[c].X, rating ? y + 5 : y, ShipColumns[c].W, rating ? 24 : high, c == 0 ? 16 : 15, c < 4 ? Ink : Soft, c < 4));
                if (!rating) continue;
                float full = 56, of = ratings[c - 1]; Box(Edge + ShipColumns[c].X, y + 31, full, 4, Lines); if (of > 0) Box(Edge + ShipColumns[c].X, y + 31, full * of / 100, 4, enemy ? Red : Blue);
            }
            if (r.Unit == _wanted) Mid("Loading…", Edge + OursWide - 90, y, 84, high, 14, Orange);
        }
        float under = ShipTop + ShipRows * RowHigh + 8;
        if (_rows > ShipRows) Mid($"Lines {_from + 1} to {Math.Min(_from + ShipRows, _rows)} of {_rows}: turn the mouse wheel for the rest", Edge + OursWide - 460, 112, 460, 32, 15, Orange, false, 1);
        Put("Click a ship for her card. Ratings: 100 is the strongest class of either side at that job; half as strong is 71, a quarter 50. Ranges are those of the ship itself, without her aircraft. " + (enemy ? "All of this is estimated: each figure is up to 15% too high or too low." : "Yours: after the slash the most you can order, * shared by several classes."), Edge, under, OursWide, 14, Soft);

        float x = W - Edge - RedWide; var red = Of(enemy ? ours : theirs); _redRows = red.Count; _redFrom = Math.Max(0, Math.Min(_redFrom, Math.Max(0, _redRows - RedRows)));
        Frame(enemy ? "Your ships" : "Enemy ships", x, 112, RedWide, Foot - 112, _redRows > RedRows ? $"{_redFrom + 1} to {Math.Min(_redFrom + RedRows, _redRows)} of {_redRows}, mouse wheel" : null, enemy ? Blue : Red);
        _redArea = Box(x + 4, 146, RedWide - 5, Foot - 148, Panel).rectTransform;
        for (int i = 0; i < RedRows && _redFrom + i < _redRows; i++)
        {
            float y = 149 + i * RedHigh; var (head, r) = red[_redFrom + i];
            if (head != null) { int dot = head.IndexOf("   ·   ", StringComparison.Ordinal); Mid((dot < 0 ? head : head.Substring(0, dot)).ToUpperInvariant(), x + 16, y + 2, RedWide - 32, RedHigh - 2, 13, HeadInk, true); continue; }
            Box(x + 4, y + RedHigh - 1, RedWide - 5, 1, RowRule); bool sunk = !enemy && r.Owned != "0"; Mid(Short(r.Name), x + 16, y, RedWide - 90 - (sunk ? 70 : 0), RedHigh - 1, 15, Ink);
            if (sunk) Mid(r.Owned + " sunk", x + RedWide - 136, y, 66, RedHigh - 1, 13, Amber, false, 1);
            Button(r.Unit == _wanted ? "Wait" : "Ref", x + RedWide - 60, y + 2, 50, RedHigh - 5, 13, () => Look(r.Unit));
        }

        List<(string Head, ShipLine Row)> Of(List<(string Kind, List<ShipLine> Rows)> of) =>
            of.Where(p => _kind == null || p.Kind == _kind).SelectMany(p => new[] { ($"{p.Kind}   ·   {p.Rows.Count}", (ShipLine)null) }.Concat(p.Rows.Select(r => ((string)null, r)))).ToList();
        string Rated(int rating) => rating == 0 ? "0" : about + rating;
        string Short(string name) => name.Replace("-class", "").Replace("-Class", "").Replace(" Class", "");
    }

    // ----- front page ------------------------------------------------------------------------------------------

    private void Draw(WarRoomPage p)
    {
        const float left = 1180, gap = 16; float top = Top, right = Edge + left + gap, wide = W - Edge - right;
        if (p.HasWill) { Will(p, Edge, top, left, 232); top += 232 + gap; }

        // Our paper: the newest story large, the others in two columns below it; then what the other side's paper makes of the same battles.
        float theirs = Foot - 232;
        Frame(p.OurPaper.Name, Edge, top, left, theirs - gap - top, null, Blue);
        if (p.Ours.Count == 0) Put("No battles reported yet.", Edge + 20, top + Strip + 16, left - 40, 20, Soft);
        float y = top + Strip + 14, end = theirs - gap - 10; int n = 0;
        if (p.Ours.Count > 0 && Story(p.Ours[0], Edge + 20, ref y, left - 36, end, 28, 17, 330)) { n = 1; if (p.Ours.Count > 1) Box(Edge + 20, y - 8, left - 36, 1, Lines); y += 6; }
        Two(p.Ours, y, end, 18, 15, 128);
        Frame(p.TheirPaper.Name, Edge, theirs, left, Foot - theirs, "Their side of the story", Red); n = 0;
        Two(p.Theirs, theirs + Strip + 12, Foot - 8, 17, 14, 112);

        Frame("Intelligence", right, Top, wide, Foot - Top, p.Intel.Count == 0 ? null : "newest first"); y = Top + Strip + 1;
        if (p.Intel.Count == 0) Put("No reports yet.", right + 16, y + 12, wide - 32, 18, Soft);
        foreach (var r in p.Intel)
        {
            var tint = Box(right + 1, y, wide - 2, 1, r.Warning ? Rgb(0xC04A3C, 0x33) : Clear0); var edge = r.Warning ? Box(right + 1, y, 3, 1, Hover) : null;
            var chip = Box(right + 16, y + 11, 34, 20, r.Grade <= 'B' ? Rgb(0x2F5A3A) : r.Grade == 'C' ? Rgb(0x6B573B) : Rgb(0x6D4A46));
            var texts = new List<Text> { Mid(r.Chip, right + 16, y + 11, 34, 20, 13, r.Grade <= 'B' ? Rgb(0x8FD18F) : r.Grade == 'C' ? Rgb(0xE9CFA8) : Rgb(0xE6B4AE), true, 0), Mid(r.Age, right + wide - 156, y + 11, 140, 20, 14, Soft, false, 1) };
            var from = Mid((r.Warning ? "WARNING  ·  " : "") + r.Source, right + 60, y + 11, wide - 60 - 16 - Wide(texts[1]) - 12, 20, 15, r.Warning ? Orange : Ink, true); texts.Add(from);
            float room = wide - 60 - 28 - Wide(from) - 12 - Wide(texts[1]); if (room > 90) texts.Add(Mid(r.Words, right + 60 + Wide(from) + 12, y + 11, room - 6, 20, 14, Soft));
            var text = Put(r.Text, right + 16, y + 38, wide - 32, 17, Ink); texts.Add(text); float to = y + 38 + High(text) + 12;
            if (to > Foot - 2) { foreach (var t in texts) Drop(t); Drop(tint); Drop(edge); Drop(chip); break; }
            tint.rectTransform.sizeDelta = new Vector2(wide - 2, to - y); if (edge != null) edge.rectTransform.sizeDelta = new Vector2(3, to - y);
            Box(right + 1, to, wide - 2, 1, RowRule); y = to + 1;
        }

        void Two(List<Article> of, float from, float low, int big, int small, float photo)
        {
            float col = (left - 36 - 32) / 2;
            for (int side = 0; side < 2; side++)
            {
                float yy = from;
                while (n < of.Count && Story(of[n], Edge + 20 + side * (col + 32), ref yy, col, low, big, small, photo)) n++;
            }
        }
    }

    /// <summary>Puts a story down if all of it fits above <paramref name="end"/>.</summary>
    private bool Story(Article a, float x, ref float y, float wide, float end, int big, int small, float photo)
    {
        float deep = photo * 0.62f; var pic = Photo(a.Photo, x, y, photo, deep);
        if (pic != null) { x += photo + 16; wide -= photo + 16; }
        var head = Put(a.Headline, x, y - 3, wide, big, Ink, true); float to = y - 3 + High(head) + 3;
        var when = Put(a.At.ToString("d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "Z", x, to, wide, 13, HeadInk, true); to += High(when) + 3;
        var body = Put(a.Body, x, to, wide, small, Soft); to += High(body);
        if (pic != null) to = Math.Max(to, y + deep);
        if (to > end) { Drop(head); Drop(when); Drop(body); Drop(pic); return false; }
        y = to + 16; return true;
    }

    /// <summary>The two sides' war will as a rope that is pulled one way or the other, and how it went below it.</summary>
    private void Will(WarRoomPage p, float x0, float top, float w, float h)
    {
        Frame("War will", x0, top, w, h, p.Day);
        double us = p.OurWill[p.OurWill.Count - 1], them = p.TheirWill[p.TheirWill.Count - 1]; float x = x0 + 20, wide = w - 40, y = top + Strip + 10;
        var ours = Mid($"{us:0}", x, y, 90, 30, 28, Rgb(0x5AA5EA), true); var theirs = Mid($"{them:0}", x + wide - 90, y, 90, 30, 28, Red, true, 1);
        Mid($"{p.Side}, {Day(p.OurWill)}", x + Wide(ours) + 12, y + 2, wide / 2 - 100, 30, 15, Soft); Mid($"{p.Enemy}, {Day(p.TheirWill)}", x + wide / 2 + 10, y + 2, wide / 2 - Wide(theirs) - 22, 30, 15, Soft, false, 1);
        float share = us + them <= 0 ? 0.5f : (float)(us / (us + them)), at = y + 36; Box(x, at, wide, 10, Red); Box(x, at, wide * share, 10, Blue); Box(x + wide * share - 1.5f, at - 4, 3, 18, Ink); Box(x + wide / 2, at + 10, 1, 5, Soft);

        x += 48; wide -= 48; y = at + 28; float high = top + h - 16 - y;
        double hi = Math.Max(10, Math.Max(p.OurWill.Max(), p.TheirWill.Max()) * 1.05), lo = Math.Max(0, Math.Min(p.OurWill.Min(), p.TheirWill.Min()) * 0.9); if (hi - lo < 10) lo = Math.Max(0, hi - 10);
        for (int i = 0; i < 3; i++) { float g = y + high * i / 2; Box(x, g, wide, 1, RowRule); Mid($"{hi - (hi - lo) * i / 2:0}", x - 58, g - 10, 48, 20, 13, HeadInk, false, 1); }
        Graph(p.TheirWill.Select(v => (float)((v - lo) / (hi - lo))).ToArray(), x, y, wide, high, Red); Graph(p.OurWill.Select(v => (float)((v - lo) / (hi - lo))).ToArray(), x, y, wide, high, Rgb(0x5AA5EA));

        string Day(List<double> of) { double day = of[of.Count - 1] - of[Math.Max(0, of.Count - 25)]; return (Math.Abs(day) < 0.5 ? "steady" : (day > 0 ? "up " : "down ") + $"{Math.Abs(day):0}") + " over the last day"; }
    }
}
