using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.State;
using Pacific2027.Coop;

// Usage: CoopTests <campaign.json> <a save of it>
// Two copies of one save. One is changed at random, the change is sent to the other, and both must then save to the same text.
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) failures++; }
var def = CampaignDefinition.Load(Path.GetFullPath(args[0])); string text = File.ReadAllText(args[1]);
CampaignSave.Header head = null;
CampaignState Load() { var s = CampaignSave.Read(text, def, out head, out var refused); if (s == null) throw new Exception(refused); return s; }
string Text(CampaignState s) => CampaignSave.Write(s, head);
// Who commands what: every ship the campaign starts with is told apart by nation, and each nation's own.
var commands = Commands.Read(def, File.ReadAllText(args[0]));
Check(commands != null && commands.Wrong() == null, "the commands of the nations are complete" + (commands?.Wrong() is string wrong ? ": " + wrong : ""));
var strange = new List<string>(); var fleet = new Dictionary<string, int>(); string blue = def.PlayerSide(null).id;
foreach (var f in def.forces.Where(f => f.side == blue && f.type == ForceType.Surface && f.units != null))
{
    var group = new TaskForce { Name = f.name }; string home = def.bases.FirstOrDefault(x => x.id == f.@base)?.nation;
    foreach (var u in f.units)
    {
        string unit = u.Split(' ')[0]; int at = u.IndexOf(" named ", StringComparison.Ordinal);
        foreach (var name in at < 0 ? new[] { (string)null } : u.Substring(at + 7).Split(';'))
        {
            string nation = commands.NationOf(new Hull { UnitIni = unit, Name = name?.Trim(), Nation = f.nation }, group); fleet[nation] = fleet.TryGetValue(nation, out var n) ? n + 1 : 1;
            if (nation != home) strange.Add($"{name?.Trim() ?? unit} ({f.name}): {nation}, based in {home}");
        }
    }
}
Console.WriteLine("      ships at the start: " + string.Join(", ", fleet.OrderByDescending(x => x.Value).Select(x => x.Key + " " + x.Value)));
foreach (var x in strange) Console.WriteLine("      " + x);
Check(def.PlayerSide(null).nations.All(fleet.ContainsKey), "every nation has ships of its own");

var a = Load(); var b = Load();
Check(Text(a) == Text(b), "two readings of the save are equal");
string part = args.Length > 2 ? args[2] : null;
if (part is null or "data")
{
var missing = new List<string>(); int gates = 0;
foreach (var (list, type) in new[] { (Gates.Orders, typeof(string)), (Gates.Silent, typeof(void)), (Gates.Makers, null), (Gates.Spenders, null), (Gates.NobodysOrders, null) }) gates += Gates.Find(list, type, missing).Count();
Check(missing.Count == 0, $"the campaign mod has all {gates} order functions we watch" + (missing.Count > 0 ? "; not found: " + string.Join(", ", missing) : ""));

{   // Every place in the campaign mod that writes the points must be watched, or known to run only while time passes.
    var watched = new HashSet<string>(new[] { Gates.Spenders, Gates.NobodysOrders }.SelectMany(l => l).SelectMany(x => x.Names.Split(' ').Select(n => x.Type.Name + "." + n))); watched.UnionWith(Gates.Elsewhere);
    using var core = Mono.Cecil.AssemblyDefinition.ReadAssembly(typeof(CampaignState).Assembly.Location); var unknown = new List<string>(); int places = 0;
    foreach (var t in core.MainModule.GetTypes()) foreach (var m in t.Methods.Where(m => m.HasBody))
    {
        bool points = false, reads = false, sets = false;
        foreach (var i in m.Body.Instructions)
        {
            points |= i.Operand is Mono.Cecil.FieldReference f && f.Name == "Points" && f.DeclaringType.Name == nameof(CampaignState);
            if (i.Operand is Mono.Cecil.MethodReference c) { reads |= c.Name == "PointsOf"; sets |= c.Name is "set_Item" or "Add" or "Remove" && c.DeclaringType.FullName.Contains("Dictionary`2<System.String,System.Int32>"); points |= c.Name == "get_Points" && c.DeclaringType.Name == nameof(CampaignState); }
        }
        if (!points || !sets) continue;
        places++; var outer = t; while (outer.DeclaringType != null) outer = outer.DeclaringType;
        if (!watched.Contains(outer.Name + "." + m.Name) && !watched.Contains(outer.Name + ".*")) unknown.Add(outer.Name + "." + m.Name);
    }
    Check(places > 15 && unknown.Count == 0, $"all {places} places that change the points are known" + (unknown.Count > 0 ? "; new: " + string.Join(", ", unknown) : ""));
}
{   // A refused order closes the gaps in a map on one PC only; the next entry must still land in the same place on both.
    var x = Load(); var y = Load(); var gx = StateGraph.Take(null, x); var gy = StateGraph.Take(null, y);
    string first = x.BaseOwner.Keys.First(); foreach (var s in new[] { x, y }) { s.BaseOwner[first + "~"] = "?"; s.BaseOwner.Remove(first); }
    string Order(CampaignState s) { s.BaseOwner["new"] = "?"; string o = string.Join(",", s.BaseOwner.Keys); s.BaseOwner.Remove("new"); return o; }
    var gone = StateGraph.Take(null, x); gone.CloseGaps(); bool apart = Order(x) != Order(y);
    StateGraph.Take(null, x).CloseGaps(); StateGraph.Take(null, y).CloseGaps();
    Check(apart && Order(x) == Order(y), "gaps left in a map do not set the PCs apart");
}
{   // The guests' commanders
    var book = CommanderBook.Load(Environment.GetEnvironmentVariable("DCM_DIR") ?? @"D:\SteamLibrary\steamapps\workshop\content\1286220\3813157776"); bool Against(string x, string y) => book.Trait(x)?.excludes?.Contains(y) == true || book.Trait(y)?.excludes?.Contains(x) == true;
    var flaws = book.OfKind("flaw").Select(t => t.id).ToList();
    var free = OfficerRules.Free(flaws, new HashSet<string> { "rigid" }, "aggressive", Against);
    Check(!free.Contains("rigid") && !free.Contains("hesitant") && !free.Contains("craven") && free.Contains("political"), "a flaw that is taken or goes against the strength is not offered (" + string.Join(", ", free) + " of " + string.Join(", ", flaws) + ")");
    Check(flaws.Count > 4 && book.OfKind("personality").Count() > 4 && book.OfKind("personality").All(p => OfficerRules.Free(flaws, new HashSet<string>(flaws.Take(3)), p.id, Against).Count > 0), "with four players there is a flaw left for every strength");
    var o = new Dictionary<int, string> { [1] = "a|b", [2] = "c|d" };
    OfficerRules.Reseat(o, new[] { 0, 2, 3 }); bool back = o.Count == 2 && o[2] == "c|d" && o[3] == "a|b";
    OfficerRules.Reseat(o, new[] { 0, 2, 3, 4 }); Check(back && !o.ContainsKey(4) && !o.ContainsKey(0), "a guest who comes back has their commander again, a new one picks");
}
{   // The purses
    var s = Load(); string me = s.PlayerSideId; var purses = new Dictionary<string, int>(); var pick = new Random(4); bool even = true;
    Purses.Settle(s, commands, purses);
    Console.WriteLine("      " + s.PointsOf(me) + " points are split: " + string.Join(", ", purses.Select(p => p.Key + " " + p.Value)) + "; daily income " + string.Join(", ", commands.All.Zip(Purses.Weights(s, commands), (c, w) => c.Id + " " + w)));
    for (int i = 0; i < 2000; i++)
    {
        var who = commands.Shares(2)[pick.Next(2)]; int amount = pick.Next(1, 200);
        switch (pick.Next(4))
        {
            case 0: s.Points[me] = s.PointsOf(me) + amount; Purses.Settle(s, commands, purses); break;
            case 1: amount = Math.Min(amount, s.PointsOf(me)); s.Points[me] = s.PointsOf(me) - amount; Purses.Settle(s, commands, purses); break;
            case 2: if (Purses.Of(purses, who) >= amount) { s.Points[me] = s.PointsOf(me) - amount; Purses.Give(purses, who, -amount); } break;
            case 3: Purses.Send(purses, who, commands.Shares(2).First(x => x != who)[0], amount); break;
        }
        even &= Purses.Total(purses) == s.PointsOf(me) && purses.Values.All(v => v >= 0);
    }
    Check(even, "the purses add up to the side's points through 2000 payments, and none falls below nothing");
}
var ga = StateGraph.Take(null, a); var gb = StateGraph.Take(null, b);
Check(ga.Objects.Count == gb.Objects.Count && ga.Check() == gb.Check(), $"both are numbered alike: {ga.Objects.Count} objects");
var w = Stopwatch.StartNew(); for (int i = 0; i < 20; i++) ga = StateGraph.Take(ga, a); Console.WriteLine($"      a picture takes {w.ElapsedMilliseconds / 20.0} ms");
w.Restart(); for (int i = 0; i < 20; i++) ga.Check(); Console.WriteLine($"      its check number {w.ElapsedMilliseconds / 20.0} ms");
Check(ga.ChangesTo(StateGraph.Take(ga, a)) == null, "no change, nothing to send");

var rng = new Random(1); int sent = 0, most = 0, bad = 0, undone = 0; string start = Text(a);
for (int round = 0; round < 300; round++)
{
    bool fromA = rng.Next(2) == 0; var (mine, other) = fromA ? (a, b) : (b, a);
    var before = StateGraph.Take(ga, mine); string was = round % 20 == 0 ? Text(mine) : null;
    for (int k = rng.Next(1, 12); k > 0; k--) Fuzz.Change(before, rng);
    if (was != null)
    {
        before.Restore(); if (Text(mine) != was) bad++; undone++;
        before = StateGraph.Take(before, mine); // refilled maps: the other copy must follow, as after a refused order
        a = Again(mine); b = Again(mine); continue;
    }
    var change = before.ChangesTo(StateGraph.Take(before, mine));
    if (change == null) continue;
    StateGraph.Take(before, other).Put(change); sent++; most = Math.Max(most, change.Length);
    if (StateGraph.Take(ga, a).Check() != StateGraph.Take(ga, b).Check()) { bad++; break; }
}
CampaignState Again(CampaignState s) { text = Text(s); return Load(); }
Check(bad == 0, $"{sent} random changes sent both ways, {undone} taken back; the largest was {most} bytes");
Check(Text(a) == Text(b), "both copies save to the same text afterwards");
Check(Text(a) != start, "and the campaign did change");
try { StateGraph.Take(null, a).Put(new byte[] { 3, 0 }); Check(false, "a broken change is refused"); } catch (Exception) { Check(true, "a broken change is refused"); }
Check(!FieldRules.Allowed(typeof(Process)) && !FieldRules.Allowed(typeof(List<FileInfo>)) && !FieldRules.Allowed(typeof(Action)), "a change cannot name foreign types");
}
// A third argument picks one part, so that the parts can run side by side: "data", "1" to "3", or "d<number>" for a busy table with that seed.
if (part is null or "1") Table.Play(1, 1, Load, Text, Again2, Check);
if (part is null or "2") Table.Play(3, 2, Load, Text, Again2, Check);
if (part is null or "3") Table.Play(2, 3, Load, Text, Again2, Check, dense: true);
if (part != null && part[0] == 'd' && int.TryParse(part.Substring(1), out int seed)) Table.Play(2, seed, Load, Text, Again2, Check, dense: true);
CampaignState Again2(string t) { text = t; return Load(); }
Console.WriteLine(failures == 0 ? "All co-op tests passed" : $"{failures} co-op test(s) failed");
return failures;

/// <summary>A host and guests with a slow line between them, who all give orders while time runs.</summary>
sealed class Table
{
    sealed class Line : ICoopLink
    {
        internal Table T; internal int Me; internal readonly Queue<(double At, byte[] P, object From)> In = new();
        public bool Up { get; set; } = true; public bool IsHost => Me == 0;
        public bool Has(object peer) => T._up[(int)peer];
        void To(int i, byte[] p) { var q = T._lines[i].In; double at = T._time + 0.02 + T._rng.NextDouble() * 0.06; if (q.Count > 0) at = Math.Max(at, q.Last().At); q.Enqueue((at, p, Me)); T.Bytes += p.Length; }
        public void Send(byte[] p) { if (Me != 0) To(0, p); else for (int i = 1; i < T._lines.Count; i++) To(i, p); }
        public void SendTo(object peer, byte[] p) => To((int)peer, p);
        public bool TryReceive(out byte[] p, out object peer) { p = null; peer = null; if (In.Count == 0 || In.Peek().At > T._time) return false; (_, p, peer) = In.Dequeue(); return true; }
    }
    sealed class Copy : ICoopCampaign
    {
        internal CampaignState S; internal Func<string, CampaignState> Read; internal Func<CampaignState, string> Text; internal Table T; internal double OpenAt; internal readonly List<string> Said = new(), Logged = new(); internal bool Slip;
        public bool Open => S != null && T._time >= OpenAt;
        public string Kind => "the same"; public string Refuses(string k) => k == Kind ? null : "other"; public object[] Roots => new object[] { S };
        public string Save() => Text(S);
        public string Load(string text) { S = Read(text); OpenAt = T._time + 0.5; return null; }
        public void Advance(DateTime to)
        {
            // Stands in for the simulation: what it does depends only on the state.
            S.Now = to; var g = StateGraph.Take(null, S); var rng = new Random((int)(to.Ticks / 10000000 % 100000)); for (int k = 0; k < 5; k++) Fuzz.Change(g, rng);
            if (Slip) { Slip = false; S.NewRules = !S.NewRules; }
        }
        public List<DateTime> Run(double seconds) { var l = new List<DateTime>(); for (int i = 0; i < 2; i++) { Advance(S.Now.AddSeconds(seconds / 2)); l.Add(S.Now); } return l; }
        internal int Fasts, Betweens, Stopped; public bool Fast => Fasts > 0; public void StopFast(string name) { Stopped++; Fasts = 0; }
        // As a fast-forward does: something the host's PC alone works out, outside a step.
        public void Between() { Betweens++; Fasts--; Fuzz.Change(StateGraph.Take(null, S), new Random(Betweens)); }
        public void Changed() { } public void Keep() { } public void Seat(System.Collections.Generic.IReadOnlyList<int> players) { } public void Say(string t) => Said.Add(t); public void Asked(string name) => Said.Add("asked by " + name); public void Log(string t) => Logged.Add(t);
    }
    readonly List<Line> _lines = new(); readonly List<Copy> _copies = new(); readonly List<CoopSession> _all = new(); readonly List<bool> _up = new(); double _time; Random _rng; long Bytes;

    internal static void Play(int guests, int seed, Func<CampaignState> load, Func<CampaignState, string> text, Func<string, CampaignState> read, Action<bool, string> check, bool dense = false)
    {
        var t = new Table { _rng = new Random(seed) }; var r = new Random(seed + 50);
        for (int i = 0; i <= guests; i++) { t._up.Add(true); var l = new Line { T = t, Me = i }; var c = new Copy { T = t, Read = read, Text = text, S = i == 0 ? load() : null }; t._lines.Add(l); t._copies.Add(c); t._all.Add(new CoopSession(l, c)); }
        t._all[0].Share(); int clicks = 0; bool slipped = false, fastSeen = false;
        for (int f = 0; f < 60 * 25; f++)
        {
            t._time += 1 / 60.0;
            for (int i = 0; i <= guests; i++)
            {
                var s = t._all[i]; var c = t._copies[i]; bool look = false;
                if (s.Now == CoopSession.Stage.Invited) s.Join("guest " + i);
                if (s.Now == CoopSession.Stage.Running && c.Open && !s.Still && f < 60 * 23 && r.Next(dense ? 12 : 90) == 0) { Fuzz.Change(StateGraph.Take(null, c.S), r, dense ? 150 : 0); look = true; clicks++; }
                if (i == 0) { s.Wants(1.0); if (f == 60 * 6 || f == 60 * 17) c.Fasts = 40; if (f == 60 * 18) c.Fasts = 100000; }
                if (i == 1 && f > 60 * 18 && f % 60 == 0 && s.HostFast && s.Now == CoopSession.Stage.Running) { fastSeen = true; s.AskToStop(); }
                if (!slipped && f > 60 * 12 && i == 1 && s.Now == CoopSession.Stage.Running) { c.Slip = slipped = true; }
                s.Tick(t._time, look);
            }
        }
        var h = t._all[0]; var texts = t._copies.Select(c => text(c.S)).ToList(); bool running = t._all.All(s => s.Now == CoopSession.Stage.Running);
        // The last step may still be on its way to a guest: let it arrive with the clock standing.
        for (int f = 0; f < 60; f++) { t._time += 1 / 60.0; foreach (var s in t._all) s.Tick(t._time, false); }
        texts = t._copies.Select(c => text(c.S)).ToList();
        check(running && texts.All(x => x == texts[0]), $"{guests} guest(s) and the host stay alike over {h.Turns} steps and {clicks} orders ({t._all.Sum(s => s.RefusedOrders) / 2} crossed)");
        check(slipped && h.Handovers >= 2 && h.Handovers <= guests + 1, $"a slip on one PC is noticed and mended ({h.Handovers} handovers)");
        check(fastSeen && t._copies[0].Betweens > 45 && t._copies[0].Stopped > 0 && !t._all[1].HostFast, $"fast-forward: {t._copies[0].Betweens} decisions of the host between turns reach the guests, and a guest can stop it");
        check(t._all.All(s => s.Turns > 20), $"all took part; {t.Bytes / 1024} KB went over the line");
        if (h.Handovers > guests + 1) foreach (var c in t._copies) Console.WriteLine("   " + string.Join("\n   ", c.Logged.Where(l => l.Contains("differs") || l.Contains("lost") || l.Contains("could not") || l.Contains("handing")).Select(l => l.Substring(0, Math.Min(400, l.Length))).Take(8)));
        if (!running || texts.Any(x => x != texts[0])) foreach (var c in t._copies) Console.WriteLine("   " + string.Join("\n   ", c.Logged.Where(l => !l.Contains("sent ") && !l.Contains("ordered ")).TakeLast(8)));
        t._up[1] = false; t._lines[1].Up = false; t._time += 1; t._all[1].Tick(t._time, false); t._all[0].Tick(t._time, false);
        check(t._all[1].Now == CoopSession.Stage.Alone && t._copies[1].Said.Last().Contains("connection"), "a lost line is told to the guest");
    }
}

static class Fuzz
{
    internal static void Change(StateGraph g, Random rng, int few = 0)
    {
        for (int tries = 0; tries < 200; tries++)
        {
            var o = g.Objects[rng.Next(few > 0 ? few : g.Objects.Count)]; var t = o.GetType();
            if (o is IList list && t.IsGenericType)
            {
                if (list.Count == 0) continue;
                int i = rng.Next(list.Count);
                if (rng.Next(2) == 0) list.RemoveAt(i); else list.Insert(i, Copy(list[i]));
                return;
            }
            if (o is IDictionary map)
            {
                if (map.Count == 0 || ((CampaignState)g.Objects[0]).BaseOwner == map) continue; // a save with unknown bases is refused
                var key = map.Keys.Cast<object>().ElementAt(rng.Next(map.Count));
                object value = map[key]; map.Remove(key);
                if (key is string s) map[s + "~" + rng.Next(1000)] = Copy(value);
                return;
            }
            if (t.IsGenericType || t.IsArray) continue;
            var f = FieldRules.Of(t).Where(x => !x.IsInitOnly).ToList(); if (f.Count == 0) continue;
            var pick = f[rng.Next(f.Count)]; var v = pick.GetValue(o);
            if (v is int n) pick.SetValue(o, n + 1);
            else if (v is double d) pick.SetValue(o, d + 0.5);
            else if (v is bool b) pick.SetValue(o, !b);
            else if (v is string x) pick.SetValue(o, x + "é");
            else if (v is DateTime at) pick.SetValue(o, at.AddMinutes(1));
            else continue;
            return;
        }
    }

    private static object Copy(object o)
    {
        if (o == null || o is string || o.GetType().IsValueType || o.GetType().IsGenericType || o.GetType().IsArray) return o;
        return typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(o, null);
    }
}
