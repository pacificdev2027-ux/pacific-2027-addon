using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Pacific2027.Coop;

/// <summary>The connection to the other players. Packets arrive whole, once and in order.</summary>
internal interface ICoopLink
{
    bool Up { get; }
    bool IsHost { get; }
    bool Has(object peer);
    /// <summary>To the host, or to every guest.</summary>
    void Send(byte[] packet);
    void SendTo(object peer, byte[] packet);
    bool TryReceive(out byte[] packet, out object peer);
}

/// <summary>The campaign on this PC, as far as co-op needs it.</summary>
internal interface ICoopCampaign
{
    /// <summary>A campaign is open on the map and not being loaded.</summary>
    bool Open { get; }
    /// <summary>Host: name, versions and campaign file, which must be equal on all PCs.</summary>
    string Kind { get; }
    /// <summary>Guest: why the host's campaign can't be played here, or null.</summary>
    string Refuses(string hostKind);
    object[] Roots { get; }
    string Save();
    /// <summary>Loads the text; Open turns true again when it is done. Returns what is wrong, or null.</summary>
    string Load(string text);
    void Advance(DateTime to);
    /// <summary>Runs the campaign as the clock asks and returns the times it stepped to.</summary>
    List<DateTime> Run(double seconds);
    /// <summary>Host: a fast-forward runs, so turns follow each other without a pause.</summary>
    bool Fast { get; }
    /// <summary>Host: does what a fast-forward decides between two turns (a contact settled, a stop). It goes to the others as a change.</summary>
    void Between();
    /// <summary>Host: a guest wants the fast-forward to stop.</summary>
    void StopFast(string name);
    /// <summary>Forgets what was worked out from the state before a change was put into it.</summary>
    void Changed();
    /// <summary>The two campaigns differ: keep this one's text, so that the cause can be looked for.</summary>
    void Keep();
    /// <summary>Host: these players take part (0 is the host).</summary>
    void Seat(IReadOnlyList<int> players);
    void Say(string text);
    /// <summary>Host: a guest wants the battle that is waiting to be fought.</summary>
    void Asked(string name);
    void Log(string text);
}

/// <summary>
/// One campaign on several PCs. The host keeps the clock and the order of things: every change and every step of time has a number, and all
/// carry them out in that order. Before time moves the host asks everyone to hold still, so no order is ever given in the middle of a step.
/// </summary>
internal sealed class CoopSession
{
    internal const byte Marker = 201;
    internal const int Protocol = 3;
    private const int PartSize = 32000, PartsOnTheWay = 8;
    private const int SlipSteps = 200;
    internal const double TurnSeconds = 0.3, ShareEvery = 1.5;

    private enum Kind : byte { Share = 1, Part, Begin, Hold, Change, Go, Refused, End, Fast, Join = 20, GotPart, Ready, Order, Held, Lost, Ask, StopFast }
    internal enum Stage { Alone, Invited, Joining, HandingOver, Running }

    private sealed class Guest
    {
        internal object Peer; internal byte Slot; internal string Name = "";
        internal int Sent, Got; internal bool Ready; internal ulong Check; internal int HeldFor;
    }

    private readonly ICoopLink _link; private readonly ICoopCampaign _campaign;
    private readonly List<Guest> _guests = new List<Guest>();
    internal Stage Now { get; private set; }
    internal bool IsHost => _link.IsHost;
    internal string Problem { get; private set; }
    internal int Handovers { get; private set; }
    internal int Turns { get; private set; }
    internal int RefusedOrders { get; private set; }
    internal int Orders { get; private set; }
    internal IEnumerable<string> Names => _guests.Select(g => g.Name);
    /// <summary>The number of the player at this PC; 0 is the host.</summary>
    internal int Slot => IsHost ? 0 : _mySlot;
    /// <summary>The player's name, where this PC knows it.</summary>
    internal string NameOf(int slot) => slot == Slot ? "you" : slot == 0 ? "the host" : _guests.FirstOrDefault(g => g.Slot == slot)?.Name ?? "another player";
    private List<int> Players => new[] { 0 }.Concat(_guests.Select(g => (int)g.Slot)).ToList();
    internal double Progress { get; private set; }
    /// <summary>For the guest: between saying "ready" and the host's step nothing may be ordered.</summary>
    internal bool Still => Now == Stage.Running && !IsHost && _held;

    private int _epoch, _version;
    private StateGraph _base;
    // Host: the campaign at each number since time last moved, and what the change that led on from there wrote to. An order given on an older
    // number still counts when nothing since has touched the same objects.
    private readonly List<(int Version, StateGraph At, HashSet<object> Then)> _since = new List<(int, StateGraph, HashSet<object>)>();
    // Host
    private byte[][] _parts; private byte _nextSlot = 1; private double _nextShare, _want, _turnAt; private int _hold; private bool _holding, _loaded, _again; private int _failedStarts, _slips, _seated;
    // Guest
    private byte _mySlot; private byte[][] _coming; private int _have; private int _asked; private bool _held, _loadedHere, _told;
    private StateGraph _sentFrom; private byte[] _sent; private int _order; private double _invitedAt; internal string HostSays { get; private set; } = "";

    internal CoopSession(ICoopLink link, ICoopCampaign campaign) { _link = link; _campaign = campaign; }

    // ---------------- what the player does ----------------

    /// <summary>Host: the open campaign is shared from now on.</summary>
    internal void Share() { if (IsHost && _campaign.Open) { Problem = null; Sharing = true; _what = _campaign.Kind; } }
    internal bool Sharing { get; private set; }
    private string _what;

    /// <summary>Guest: takes up the host's invitation.</summary>
    internal void Join(string name)
    {
        if (IsHost || Now != Stage.Invited) return;
        string wrong = _campaign.Refuses(HostSays); if (wrong != null) { Problem = wrong; return; }
        Problem = null; Now = Stage.Joining;
        Send(Kind.Join, w => { w.Write(Protocol); w.Write(name ?? ""); });
    }

    internal void Leave(string why = null)
    {
        if (Now != Stage.Alone && Now != Stage.Invited && _link.Up) Send(Kind.End, w => w.Write(why ?? ""));
        Sharing = HostFast = _saidFast = false; _guests.Clear(); Now = Stage.Alone; _base = null; _holding = _held = false; _coming = null; _sentFrom = null; Problem = why;
    }

    /// <summary>Host: the campaign was changed in a way that can't be sent (a battle was fought): everyone gets it anew.</summary>
    /// <summary>Host: the guests' connections and numbers.</summary>
    internal IEnumerable<(object Peer, int Slot)> Peers() => _guests.Select(g => (g.Peer, (int)g.Slot)).ToList();

    internal void HandOverAgain() { if (IsHost && _guests.Count > 0) _again = true; }

    /// <summary>Guest: asks the host to start the battle that is waiting.</summary>
    internal bool AskForBattle() { if (IsHost || Now != Stage.Running) return false; Send(Kind.Ask, w => w.Write(_epoch)); return true; }

    /// <summary>Guest: the host fast-forwards.</summary>
    internal bool HostFast { get; private set; }
    private bool _saidFast;

    /// <summary>Guest: asks the host to stop the fast-forward.</summary>
    internal void AskToStop() { if (!IsHost && Now == Stage.Running) Send(Kind.StopFast, w => w.Write(_epoch)); }

    /// <summary>The clock asks for time. Returns false when co-op doesn't mind it.</summary>
    internal bool Wants(double seconds)
    {
        if (Now == Stage.Alone || Now == Stage.Invited) return false;
        if (IsHost && Now == Stage.Running) _want = Math.Min(_want + seconds, 7200);
        return true;
    }

    // ---------------- every frame ----------------

    /// <param name="time">Real seconds.</param>
    /// <param name="look">The player may have given an order: look for changes now.</param>
    internal void Tick(double time, bool look)
    {
        if (!_link.Up)
        {
            if (Now == Stage.Invited) Now = Stage.Alone;
            else if (Now != Stage.Alone) { Leave("The connection was lost. You go on alone."); _campaign.Say(Problem); }
            while (_link.TryReceive(out _, out _)) { }
            return;
        }
        while (_link.TryReceive(out var packet, out var peer)) Take(packet, peer, time);
        if (IsHost) HostTick(time, look); else GuestTick(time, look);
    }

    private void Take(byte[] packet, object peer, double time)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(packet, 1, packet.Length - 1), Encoding.UTF8);
            var kind = (Kind)r.ReadByte();
            if (IsHost) FromGuest(kind, r, peer); else FromHost(kind, r, time);
        }
        catch (Exception ex)
        {
            _campaign.Log("Co-op: a packet could not be used: " + ex);
            if (!IsHost && Now == Stage.Running) Lost(ex.Message);
        }
    }

    // ---------------- host ----------------

    private void HostTick(double time, bool look)
    {
        if (!Sharing) return;
        foreach (var g in _guests.Where(g => !_link.Has(g.Peer)).ToList()) { _guests.Remove(g); _campaign.Say(g.Name + " has left the campaign."); }
        if (time >= _nextShare) { _nextShare = time + ShareEvery; Send(Kind.Share, w => { w.Write(Protocol); w.Write(_what); }); }
        if (_guests.Count == 0) { if (Now != Stage.Alone) { Now = Stage.Alone; _base = null; _holding = false; } return; }
        if (_again && _campaign.Open && (Now == Stage.Running || Now == Stage.Alone || _loaded)) { HandOver(); return; }
        if (Now == Stage.HandingOver)
        {
            foreach (var g in _guests) while (g.Sent < _parts.Length && g.Sent - g.Got < PartsOnTheWay) { int i = g.Sent++; SendTo(g, Kind.Part, w => { w.Write(_epoch); w.Write(i); w.Write(_parts.Length); w.Write(_parts[i].Length); w.Write(_parts[i]); }); }
            Progress = _guests.Min(g => (double)g.Got / _parts.Length);
            if (!_loaded && _campaign.Open) { _loaded = true; _base = Picture(null); }
            if (_loaded && _guests.All(g => g.Ready)) Begin();
            return;
        }
        if (Now != Stage.Running || !_campaign.Open) return;
        if (_guests.Count != _seated) { _seated = _guests.Count; _campaign.Seat(Players); look = true; }
        bool fast = _campaign.Fast;
        if (fast != _saidFast) { _saidFast = fast; Send(Kind.Fast, w => { w.Write(_epoch); w.Write(fast); }); }
        if (look) FlushHost();
        if (!_holding && _want > 0 && (fast || time >= _turnAt))
        {
            _holding = true; _hold++; _turnAt = time + TurnSeconds;
            Send(Kind.Hold, w => { w.Write(_epoch); w.Write(_hold); });
        }
        if (_holding && _guests.All(g => g.HeldFor == _hold))
        {
            _holding = false; if (fast) _campaign.Between(); FlushHost();
            double want = _want; _want = 0; _base.CloseGaps();
            var times = _campaign.Run(want);
            // Also when no time passed (the campaign paused itself): the guests hold still until they hear, and may order again after it.
            _version++; Turns++; _base = Picture(_base); _since.Clear();
            Send(Kind.Go, w => { w.Write(_epoch); w.Write(_version); w.Write(times.Count); foreach (var t in times) w.Write(t.ToBinary()); });
        }
    }

    private void HandOver()
    {
        _again = false; _saidFast = false; _since.Clear(); Handovers++; _epoch++; _version = 0; _holding = false; _want = 0; _loaded = false; Progress = 0;
        _campaign.Seat(Players);
        string text = _campaign.Save(); byte[] all = Zip(text);
        _parts = Enumerable.Range(0, (all.Length + PartSize - 1) / PartSize).Select(i => all.AsSpan(i * PartSize, Math.Min(PartSize, all.Length - i * PartSize)).ToArray()).ToArray();
        foreach (var g in _guests) { g.Sent = g.Got = 0; g.Ready = false; g.HeldFor = 0; }
        Now = Stage.HandingOver;
        _campaign.Log($"Co-op: handing the campaign over ({all.Length / 1024} KB in {_parts.Length} parts).");
        // The host loads the same text: what its game remembers beside the campaign would otherwise make a difference later.
        string wrong = _campaign.Load(text);
        if (wrong != null) { Leave("The campaign could not be loaded again: " + wrong); _campaign.Say(Problem); }
    }

    private void Begin()
    {
        ulong mine = _base.Check();
        var other = _guests.Where(g => g.Check != mine).ToList();
        if (other.Count > 0)
        {
            _campaign.Log("Co-op: after loading, the campaign of " + string.Join(", ", other.Select(g => g.Name)) + " differs.");
            if (++_failedStarts >= 3) { Leave("The campaign doesn't come out the same on both PCs. Check that you have the same mods and versions."); _campaign.Say(Problem); return; }
            HandOver(); return;
        }
        _failedStarts = 0; Now = Stage.Running;
        foreach (var g in _guests) SendTo(g, Kind.Begin, w => { w.Write(_epoch); w.Write(g.Slot); });
        _campaign.Log("Co-op: running.");
    }

    private void FlushHost()
    {
        var now = Picture(_base); var what = new List<string>();
        var change = _base.ChangesTo(now, what);
        if (change == null) return;
        _campaign.Log("Co-op: sent " + string.Join("; ", what.Take(6)) + $" ({change.Length} bytes)");
        Follow(now, change, 0, 0);
        _campaign.Changed();
    }

    private void Follow(StateGraph now, byte[] change, byte slot, int number)
    {
        var wrote = StateGraph.Set(); wrote.UnionWith(_base.Touched(change)); _since.Add((_version, _base, wrote));
        _base = now; _version++; Orders++;
        Send(Kind.Change, w => { w.Write(_epoch); w.Write(_version); w.Write(slot); w.Write(number); w.Write(change.Length); w.Write(change); });
    }

    private void FromGuest(Kind kind, BinaryReader r, object peer)
    {
        if (!Sharing) return;
        var g = _guests.FirstOrDefault(x => x.Peer.Equals(peer));
        if (kind == Kind.Join)
        {
            if (r.ReadInt32() != Protocol) return;
            if (g == null) { if (_nextSlot == 255) return; _guests.Add(g = new Guest { Peer = peer, Slot = _nextSlot++ }); }
            g.Name = r.ReadString(); if (g.Name.Length > 40) g.Name = g.Name.Substring(0, 40);
            _again = true; _campaign.Say(g.Name + " joins the campaign.");
            return;
        }
        if (g == null) return;
        if (kind == Kind.End) { _guests.Remove(g); _campaign.Say(g.Name + " has left the campaign."); return; }
        if (r.ReadInt32() != _epoch) return;
        switch (kind)
        {
            case Kind.GotPart: g.Got = Math.Max(g.Got, r.ReadInt32()); break;
            case Kind.Ask: if (Now == Stage.Running) _campaign.Asked(g.Name); break;
            case Kind.StopFast: if (Now == Stage.Running) _campaign.StopFast(g.Name); break;
            case Kind.Ready: g.Ready = true; g.Check = r.ReadUInt64(); break;
            case Kind.Lost: _campaign.Log("Co-op: " + g.Name + " lost the thread: " + r.ReadString()); _again = true; break;
            case Kind.Held:
                g.HeldFor = r.ReadInt32(); int at = r.ReadInt32(); ulong check = r.ReadUInt64();
                if (Now == Stage.Running && at == _version && check != _base.Check()) { _campaign.Log($"Co-op: the campaign of {g.Name} differs at step {at}."); _campaign.Keep(); _again = true;
                    // Once can happen. When it goes on, something on one PC works differently, and sending the campaign again won't mend that.
                    _slips = _version <= SlipSteps ? _slips + 1 : 1;
                    if (_slips >= 4) { Leave("The campaign keeps coming out differently on the two PCs. Compare the settings of the mods that change it."); _campaign.Say(Problem); }
                }
                break;
            case Kind.Order:
                int based = r.ReadInt32(), number = r.ReadInt32(); var change = Bytes(r);
                if (Now != Stage.Running || !_campaign.Open) { SendTo(g, Kind.Refused, w => { w.Write(_epoch); w.Write(number); }); break; }
                FlushHost();
                var at0 = based == _version ? _base : _since.FirstOrDefault(x => x.Version == based).At;
                try
                {
                    var wrote = at0?.Touched(change);
                    if (wrote == null || _since.Any(x => x.Version >= based && wrote.Any(x.Then.Contains))) { RefusedOrders++; SendTo(g, Kind.Refused, w => { w.Write(_epoch); w.Write(number); }); break; }
                    at0.Put(change);
                }
                catch (Exception ex) { _campaign.Log("Co-op: an order of " + g.Name + " could not be put in: " + ex); _base.Restore(); _again = true; break; }
                _campaign.Changed();
                // Written down anew: the others know the campaign by the newest numbers, not by those the order was given on.
                var after = Picture(_base); Follow(after, _base.ChangesTo(after) ?? StateGraph.Nothing(_base), g.Slot, number);
                break;
        }
    }

    // ---------------- guest ----------------

    private void GuestTick(double time, bool look)
    {
        if (Now == Stage.Invited && time - _invitedAt > 6) Now = Stage.Alone;
        if (Now == Stage.HandingOver && _loadedHere && !_told && _campaign.Open)
        {
            _told = true; _base = Picture(null); ulong check = _base.Check();
            Send(Kind.Ready, w => { w.Write(_epoch); w.Write(check); });
        }
        if (Now != Stage.Running || !_campaign.Open) return;
        if (_held) return;
        if (_sentFrom == null && (look || _asked != 0)) FlushGuest();
        if (_asked != 0 && _sentFrom == null)
        {
            int h = _asked; _asked = 0; _held = true; ulong check = _base.Check();
            Send(Kind.Held, w => { w.Write(_epoch); w.Write(h); w.Write(_version); w.Write(check); });
        }
    }

    private void FlushGuest()
    {
        var now = Picture(_base); var what = new List<string>();
        var change = _base.ChangesTo(now, what);
        if (change == null) return;
        _campaign.Log("Co-op: ordered " + string.Join("; ", what.Take(6)) + $" ({change.Length} bytes)");
        _sentFrom = _base; _sent = change; _base = now; _order++;
        Send(Kind.Order, w => { w.Write(_epoch); w.Write(_version); w.Write(_order); w.Write(change.Length); w.Write(change); });
        _campaign.Changed();
    }

    /// <summary>Another player's change comes in while an order of this player is under way or not yet sent: it goes under it.</summary>
    private void PutUnder(byte[] change)
    {
        var what = new List<string>(); var local = _base.ChangesTo(Picture(_base), what); if (local != null) { _crossing = string.Join("; ", what.Take(4)); _onlyRead = what.Count > 0 && what.All(w => w.StartsWith("SideMessage ", StringComparison.Ordinal)); }
        if (_sentFrom != null)
        {
            if (local != null) TakeBackLocal();
            var agreed = _sentFrom; agreed.Restore(); agreed.Put(change); _sentFrom = Picture(agreed);
            agreed.Put(_sent); _base = Picture(_sentFrom); // the host decides by the same rule whether it stands
            // Written down anew: the next change may come before the answer, and the campaign has other numbers now.
            _sent = _sentFrom.ChangesTo(_base) ?? StateGraph.Nothing(_sentFrom);
            return;
        }
        var old = _base;
        if (local != null) old.Restore();
        old.Put(change); _base = Picture(old);
        if (local == null) return;
        if (old.Apart(change, local)) old.Put(local); else Crossed();
    }

    private void TakeBackLocal() { _base.Restore(); Crossed(); }

    private string _crossing; private bool _saidCrossFast, _onlyRead;

    /// <summary>In a fast-forward the steps follow so closely that a detail the game changed by itself can cross too: said once, and not as if an order was given.</summary>
    private void Crossed()
    {
        RefusedOrders++; if (_crossing != null) _campaign.Log("Co-op: crossed: " + (_crossing.Length > 300 ? _crossing.Substring(0, 300) : _crossing)); _crossing = null;
        bool read = _onlyRead; _onlyRead = false; if (read) return; // a message was marked as read here: no order was given
        if (!HostFast) { _campaign.Say("Your last order crossed with another player's and was not carried out. Please give it again."); return; }
        if (!_saidCrossFast) _campaign.Say("Orders given during a fast-forward may not be carried out. Press \"Stop here\" first."); _saidCrossFast = true;
    }

    /// <summary>What was done here since the last agreed state is taken back: something else came first.</summary>
    private void TakeBack()
    {
        var agreed = _sentFrom ?? _base;
        if (_sentFrom == null && _base.ChangesTo(Picture(_base)) == null) return;
        _campaign.Log("Co-op: an order was taken back.");
        agreed.Restore(); _campaign.Changed(); _sentFrom = null; _base = Picture(agreed); Crossed();
    }

    private void Lost(string why)
    {
        _campaign.Log("Co-op: out of step, asking for the campaign again: " + why);
        Send(Kind.Lost, w => { w.Write(_epoch); w.Write(why ?? ""); });
        _held = true; // nothing more is ordered until it comes
    }

    private void FromHost(Kind kind, BinaryReader r, double time)
    {
        switch (kind)
        {
            case Kind.Share:
                int protocol = r.ReadInt32(); HostSays = r.ReadString(); _invitedAt = time;
                if (Now == Stage.Alone) Now = Stage.Invited;
                if (protocol != Protocol) HostSays = "another version of co-op";
                return;
            case Kind.End:
                string why = r.ReadString();
                if (Now == Stage.Alone || Now == Stage.Invited) return;
                Now = Stage.Alone; Leave(why.Length > 0 ? why : "The host has ended co-op. You go on alone."); _campaign.Say(Problem);
                return;
            case Kind.Part:
                if (Now == Stage.Alone || Now == Stage.Invited) return;
                int epoch = r.ReadInt32(), i = r.ReadInt32(), count = r.ReadInt32(); var part = Bytes(r);
                if (count < 1 || count > 4000 || i < 0 || i >= count) return;
                if (epoch != _epoch || _coming == null) { if (Now == Stage.Running) _campaign.Keep(); _epoch = epoch; _coming = new byte[count][]; _have = 0; _version = 0; _held = false; _asked = 0; _sentFrom = null; _base = null; _loadedHere = _told = false; Now = Stage.HandingOver; Handovers++; }
                if (_coming[i] == null) { _coming[i] = part; _have++; }
                Progress = (double)_have / count;
                Send(Kind.GotPart, w => { w.Write(_epoch); w.Write(_have); });
                if (_have < count || _loadedHere) return;
                _loadedHere = true;
                string wrong; try { wrong = _campaign.Load(Unzip(_coming.SelectMany(p => p).ToArray())); } catch (Exception ex) { wrong = ex.Message; }
                if (wrong != null) { Leave("The host's campaign could not be loaded: " + wrong); _campaign.Say(Problem); }
                return;
        }
        if (Now != Stage.Running && Now != Stage.HandingOver) return;
        if (r.ReadInt32() != _epoch) return;
        switch (kind)
        {
            case Kind.Fast: HostFast = r.ReadBoolean(); if (HostFast) _saidCrossFast = false; break;
            case Kind.Begin: HostFast = false; _mySlot = r.ReadByte(); Now = Stage.Running; break;
            case Kind.Hold: _asked = r.ReadInt32(); break;
            case Kind.Refused:
                if (r.ReadInt32() == _order && _sentFrom != null) TakeBack();
                break;
            case Kind.Change:
                int version = r.ReadInt32(); byte slot = r.ReadByte(); int number = r.ReadInt32(); var change = Bytes(r);
                if (version != _version + 1) { Lost("a change is missing"); return; }
                if (slot != 0 && number == _order && _sentFrom != null && slot == _mySlot) { _version = version; _sentFrom = null; Orders++; return; }
                try { PutUnder(change); } catch (Exception ex) { Lost(ex.Message); return; }
                _campaign.Changed(); _version = version;
                break;
            case Kind.Go:
                int next = r.ReadInt32(); var times = new DateTime[Math.Min(r.ReadInt32(), 10000)];
                for (int k = 0; k < times.Length; k++) times[k] = DateTime.FromBinary(r.ReadInt64());
                if (next != _version + 1) { Lost("a step is missing"); return; }
                TakeBack(); _base.CloseGaps();
                foreach (var t in times) _campaign.Advance(t);
                _version = next; Turns++; _base = Picture(_base); _held = false;
                break;
        }
    }

    // ---------------- helpers ----------------

    private StateGraph Picture(StateGraph like) => StateGraph.Take(like, _campaign.Roots);

    private static byte[] Bytes(BinaryReader r)
    {
        int n = r.ReadInt32(); if (n < 0 || n > 20_000_000) throw new InvalidDataException("broken packet");
        var b = r.ReadBytes(n); return b.Length == n ? b : throw new InvalidDataException("broken packet");
    }

    private static byte[] Packet(Kind kind, Action<BinaryWriter> body)
    {
        var m = new MemoryStream(); using (var w = new BinaryWriter(m, Encoding.UTF8, true)) { w.Write(Marker); w.Write((byte)kind); body(w); }
        return m.ToArray();
    }
    /// <summary>To the host; or to every guest, and an invitation to everyone connected.</summary>
    private void Send(Kind kind, Action<BinaryWriter> body)
    {
        var p = Packet(kind, body);
        if (!IsHost || kind == Kind.Share) _link.Send(p); else foreach (var g in _guests) _link.SendTo(g.Peer, p);
    }
    private void SendTo(Guest g, Kind kind, Action<BinaryWriter> body) => _link.SendTo(g.Peer, Packet(kind, body));

    private static byte[] Zip(string s)
    {
        var m = new MemoryStream(); using (var z = new DeflateStream(m, CompressionLevel.Fastest, true)) { var b = Encoding.UTF8.GetBytes(s); z.Write(b, 0, b.Length); }
        return m.ToArray();
    }
    private static string Unzip(byte[] b) { using var r = new StreamReader(new DeflateStream(new MemoryStream(b), CompressionMode.Decompress), Encoding.UTF8); return r.ReadToEnd(); }
}
