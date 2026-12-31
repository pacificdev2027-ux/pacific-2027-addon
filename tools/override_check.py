"""Finds lines of our '#!extend' files that have no effect in the game.

When several mods extend the same file, the game keeps a key from the first that sets it, in the order of the mod list
(IniHandler.open: extensions are read before the file itself, and a key once read is kept). Our add-on comes late in the
list, so a key that an earlier mod's extension also sets is lost without a word. Usage: python -I override_check.py
"""
import os, re, sys

GAME = r'D:\SteamLibrary\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets'
SHOP = r'D:\SteamLibrary\steamapps\workshop\content\1286220'
SETTINGS = os.path.expandvars(r'%USERPROFILE%\AppData\LocalLow\Triassic Games\Sea Power\usersettings.ini')
OURS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'mod')

def targets(path):
    out = []
    with open(path, encoding='utf-8-sig', errors='ignore') as f:
        for line in f:
            line = line.strip()
            if line.startswith('['): break
            if line.startswith('#!extend'): out += [t.strip().replace('\\', '/').lower() for t in line[8:].split(',') if t.strip()]
    return out

def keys(path):
    section, out = None, {}
    with open(path, encoding='utf-8-sig', errors='ignore') as f:
        for line in f:
            line = line.strip()
            m = re.match(r'\[([^\]]+)\]', line)
            if m: section = m.group(1).strip().lower()
            elif section and '=' in line and line[0] not in '#;/':
                k, v = line.split('=', 1)
                out.setdefault((section, k.strip().lower()), re.split(r'\s*(?://|#)', v)[0].strip())
    return out

def inis(root):
    for folder, _, names in os.walk(root):
        for n in sorted(names):
            if n.lower().endswith('.ini'): yield os.path.join(folder, n)

def main():
    if not os.path.exists(SETTINGS): return 0
    text = open(SETTINGS, encoding='utf-8-sig', errors='ignore').read()
    mods = [(int(n), d.strip()) for n, d, on in re.findall(r'(?m)^Mod(\d+)Directory=([^,\r\n]+),(\w+)', text) if on.lower() == 'true']
    ours = {}
    for path in inis(OURS):
        for t in targets(path): ours.setdefault(t, []).append(path)
    lost = 0
    for _, d in sorted(mods):
        if d.lower() == 'pacific2027addon': break       # later ones lose to us
        root = os.path.join(SHOP, d) if d.isdigit() else os.path.join(GAME, d)
        if not os.path.isdir(root): continue
        for path in inis(root):
            for t in targets(path):
                for mine in ours.get(t, ()):
                    a, b = keys(mine), keys(path)
                    for k in a:
                        if k in b and a[k] != b[k]:
                            lost += 1
                            print(f'NO EFFECT  {os.path.basename(mine)} [{k[0]}] {k[1]}: mod {d} sets it first')
    print('Overrides: ' + (f'{lost} line(s) of ours have no effect.' if lost else "none of our lines is overruled by another mod's."))
    return 1 if lost else 0

sys.exit(main())
