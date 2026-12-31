using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Pacific2027.Coop;

/// <summary>
/// Sends co-op packets over the connection of the multiplayer mod (SeapowerMultiplayer, checked at 1.0.5). It offers nothing for other
/// mods, so its members are looked up by name; without the mod, or with one that has changed too much, there is simply no co-op.
/// </summary>
internal sealed class MultiplayerLink : ICoopLink
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static MultiplayerLink _only;
    private object _manager, _reliable; private PropertyInfo _established, _isHost, _peers; private FieldInfo _transport; private MethodInfo _toServer, _toClients, _toOne, _poll;
    private readonly Queue<(byte[] Packet, object Peer)> _in = new Queue<(byte[], object)>();
    private readonly object[] _three = new object[3], _four = new object[4];

    internal static MultiplayerLink Find(out string wrong)
    {
        wrong = null;
        if (_only != null) return _only;
        Assembly mod = null;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetName().Name == "SeapowerMultiplayer") mod = a;
        var manager = mod?.GetType("SeapowerMultiplayer.NetworkManager"); var plugin = mod?.GetType("SeapowerMultiplayer.Plugin");
        if (manager == null || plugin == null) { wrong = "the multiplayer mod is not installed or switched off"; return null; }
        if (plugin.GetProperty("Instance", Any)?.GetValue(null) == null && plugin.GetField("Instance", Any)?.GetValue(null) == null) { wrong = "the multiplayer mod has not started yet"; return null; }
        var transport = mod.GetType("SeapowerMultiplayer.Transport.ITransport"); var how = mod.GetType("SeapowerMultiplayer.Transport.TransportDelivery"); var peer = mod.GetType("SeapowerMultiplayer.Transport.PeerId");
        if (transport == null || how == null || peer == null || !Enum.IsDefined(how, "ReliableOrdered")) { wrong = "this version of the multiplayer mod is not supported"; return null; }
        var link = new MultiplayerLink
        {
            _manager = manager.GetField("Instance", Any)?.GetValue(null), _reliable = Enum.Parse(how, "ReliableOrdered"),
            _established = manager.GetProperty("IsEstablished", Any), _isHost = manager.GetProperty("IsHost", Any), _transport = manager.GetField("_transport", Any),
            _toServer = transport.GetMethod("SendToServer", new[] { typeof(byte[]), typeof(int), how }), _toClients = transport.GetMethod("BroadcastToClients", new[] { typeof(byte[]), typeof(int), how }),
            _toOne = transport.GetMethod("SendTo", new[] { peer, typeof(byte[]), typeof(int), how }), _peers = transport.GetProperty("ConnectedPeers"), _poll = manager.GetMethod("Tick", Any, null, Type.EmptyTypes, null),
        };
        var receive = manager.GetMethod("OnDataReceived", Any, null, new[] { peer, typeof(byte[]), typeof(int) }, null);
        if (link._manager == null || link._established == null || link._isHost == null || link._transport == null || link._toServer == null || link._toClients == null || link._toOne == null || link._peers == null || link._poll == null || receive == null)
        { wrong = "this version of the multiplayer mod is not supported"; return null; }
        new Harmony("local.pacific2027.coop.link").Patch(receive, prefix: new HarmonyMethod(typeof(MultiplayerLink), nameof(Received)));
        return _only = link;
    }

    private static bool Received(object[] __args)
    {
        var data = (byte[])__args[1]; int length = (int)__args[2];
        if (length < 2 || data[0] != CoopSession.Marker) return true;
        var packet = new byte[length]; Buffer.BlockCopy(data, 0, packet, 0, length); // the mod uses its buffer again
        lock (_only._in) if (_only._in.Count < 20000) _only._in.Enqueue((packet, __args[0]));
        return false;
    }

    public bool Up => (bool)_established.GetValue(_manager);
    public bool IsHost => (bool)_isHost.GetValue(_manager);
    /// <summary>Lets the mod take in what has arrived, while we wait within a frame.</summary>
    internal void Poll() => _poll.Invoke(_manager, null);

    public bool Has(object peer)
    {
        if (_transport.GetValue(_manager) is object t && _peers.GetValue(t) is IEnumerable all) foreach (var p in all) if (p.Equals(peer)) return true;
        return false;
    }

    public void Send(byte[] packet)
    {
        var t = _transport.GetValue(_manager); if (t == null) return;
        _three[0] = packet; _three[1] = packet.Length; _three[2] = _reliable;
        (IsHost ? _toClients : _toServer).Invoke(t, _three);
    }

    public void SendTo(object peer, byte[] packet)
    {
        var t = _transport.GetValue(_manager); if (t == null) return;
        _four[0] = peer; _four[1] = packet; _four[2] = packet.Length; _four[3] = _reliable;
        _toOne.Invoke(t, _four);
    }

    public bool TryReceive(out byte[] packet, out object peer)
    {
        packet = null; peer = null;
        lock (_in) { if (_in.Count == 0) return false; (packet, peer) = _in.Dequeue(); return true; }
    }

    /// <summary>This player's name in the multiplayer mod.</summary>
    internal static string MyName()
    {
        try
        {
            Type registry = null; foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetName().Name == "SeapowerMultiplayer") registry = a.GetType("SeapowerMultiplayer.PlayerRegistry");
            var me = registry?.GetProperty("Local", Any)?.GetValue(null); var t = me?.GetType();
            return (t?.GetProperty("Name", Any)?.GetValue(me) ?? t?.GetField("Name", Any)?.GetValue(me)) is string s && s.Trim() != "" ? s : "The other player";
        }
        catch (Exception) { return "The other player"; }
    }
}
