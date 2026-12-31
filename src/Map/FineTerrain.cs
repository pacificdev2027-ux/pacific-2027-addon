using System;
using System.Collections.Generic;
using System.IO;

namespace Pacific2027.Map;

/// <summary>
/// The game's own terrain heights (terrain/data/yNxNN.lz4: 20 by 20 degrees, a point every half nautical mile, metres, negative
/// under water). DCM's map has a point every 3 nm, too coarse to tell a beach from the hill behind it. Independent of the game.
/// </summary>
internal sealed class FineTerrain
{
    private const int Side = 2400, Bytes = Side * Side * 2;
    private readonly string _folder;
    private readonly Dictionary<int, byte[]> _tiles = new Dictionary<int, byte[]>(); // a place at a tile's corner needs four
    private int _key = -1; // the tile last used
    private byte[] _tile;

    internal FineTerrain(string folder) { _folder = folder; }

    /// <summary>
    /// Height in metres, or null when the tile cannot be read. Between points it is interpolated, as the game draws it; the
    /// points lie on whole 120ths of a degree (checked against the coast of Jeju on the game's own map).
    /// </summary>
    internal double? At(double lat, double lon)
    {
        double y = (90.0 - lat) * 120, x = (((lon + 180.0) % 360 + 360) % 360) * 120;
        int row = Math.Max(0, Math.Min(9 * Side - 1, (int)y)), col = Math.Min(18 * Side - 1, (int)x);
        int key = row / Side * 18 + col / Side;
        if (key != _key)
        {
            if (!_tiles.TryGetValue(key, out _tile))
            {
                string file = Path.Combine(_folder, $"y{row / Side + 1}x{col / Side + 1:00}.lz4");
                if (_tiles.Count >= 6) _tiles.Clear();
                _tiles[key] = _tile = File.Exists(file) ? Unpack(File.ReadAllBytes(file), Bytes) : null;
            }
            _key = key;
        }
        if (_tile == null) return null;
        double fy = y - row, fx = x - col;
        row %= Side; col %= Side;
        int r1 = Math.Min(Side - 1, row + 1), c1 = Math.Min(Side - 1, col + 1); // the last point of a tile stands for its neighbour's first
        return (Raw(row, col) * (1 - fx) + Raw(row, c1) * fx) * (1 - fy) + (Raw(r1, col) * (1 - fx) + Raw(r1, c1) * fx) * fy;
    }

    private short Raw(int row, int col) { int i = 2 * (row * Side + col); return (short)(_tile[i] | _tile[i + 1] << 8); }

    /// <summary>One raw LZ4 block.</summary>
    internal static byte[] Unpack(byte[] from, int size)
    {
        var to = new byte[size];
        int i = 0, o = 0;
        while (i < from.Length)
        {
            int token = from[i++], n = token >> 4;
            if (n == 15) { int b; do { b = from[i++]; n += b; } while (b == 255); }
            Buffer.BlockCopy(from, i, to, o, Math.Min(n, size - o));
            i += n; o = Math.Min(size, o + n);
            if (i >= from.Length || o >= size) break;
            int back = from[i] | from[i + 1] << 8; i += 2;
            n = token & 15;
            if (n == 15) { int b; do { b = from[i++]; n += b; } while (b == 255); }
            n += 4;
            if (back == 0 || back > o) throw new InvalidDataException("terrain tile: bad LZ4 data");
            for (int end = Math.Min(size, o + n); o < end; o++) to[o] = to[o - back];
        }
        if (o != size) throw new InvalidDataException($"terrain tile: {o} of {size} bytes");
        return to;
    }
}
