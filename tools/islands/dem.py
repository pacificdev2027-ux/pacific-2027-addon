"""Reads the game's height data (30 arc-second, terrain/data/y<row>x<col>.lz4, a bare LZ4 block) and lowres.raw."""
import os, numpy as np
DATA = r"D:\SteamLibrary\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\original\terrain\data"
_tiles = {}

def _lz4(src, size):
    out = bytearray(); i = 0; n = len(src)
    while i < n:
        t = src[i]; i += 1
        lit = t >> 4
        if lit == 15:
            while True:
                b = src[i]; i += 1; lit += b
                if b != 255: break
        out += src[i:i + lit]; i += lit
        if i >= n or len(out) >= size: break
        off = src[i] | src[i + 1] << 8; i += 2
        ml = t & 15
        if ml == 15:
            while True:
                b = src[i]; i += 1; ml += b
                if b != 255: break
        ml += 4
        s = len(out) - off
        if off >= ml: out += out[s:s + ml]
        else:
            p = bytes(out[s:]); out += (p * (ml // off + 1))[:ml]
    return bytes(out)

def tile(row, col):
    if (row, col) not in _tiles:
        raw = open(os.path.join(DATA, f"y{row}x{col:02d}.lz4"), "rb").read()

        _tiles[row, col] = np.frombuffer(_lz4(raw, 11520000), "<i2").reshape(2400, 2400)
    return _tiles[row, col]

def height(r, c):
    """Global sample: row from the north pole, column from 180 W, 120 to the degree."""
    c %= 43200
    return int(tile(r // 2400 + 1, c // 2400 + 1)[r % 2400, c % 2400])

def at(lat, lon):
    return height(int((90 - lat) * 120), int((lon + 180) * 120))
