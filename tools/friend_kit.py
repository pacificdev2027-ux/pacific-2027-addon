"""Packs what a co-op partner needs into one zip: the installed add-on, the list of mods in order, and a script that compares theirs.

Usage: python -I friend_kit.py [output folder]     (default: Pacific2027Addon\\dist)
Takes the INSTALLED add-on, because both players need exactly the same build. Nothing about this PC goes in: no paths, saves or settings.
"""
import os, re, sys, time, zipfile

GAME = r'D:\SteamLibrary\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\Pacific2027Addon'
SHOP = r'D:\SteamLibrary\steamapps\workshop\content\1286220'
SETTINGS = os.path.expandvars(r'%USERPROFILE%\AppData\LocalLow\Triassic Games\Sea Power\usersettings.ini')
OURS = 'Pacific2027Addon'

CHECK = r'''# Compares your Sea Power mods with the host's. It only reads. Right-click > Run with PowerShell.
$ini = "$env:USERPROFILE\AppData\LocalLow\Triassic Games\Sea Power\usersettings.ini"
if (-not (Test-Path $ini)) { Write-Host "Start Sea Power once, then run this again."; Read-Host "Enter to close"; return }
$host_ = @(Get-Content "$PSScriptRoot\mods.txt" -Encoding UTF8 | Where-Object { $_ } | ForEach-Object { $p = $_ -split "`t", 2; [pscustomobject]@{ Id = $p[0]; Name = $p[1] } })
$mine = @(Get-Content $ini | ForEach-Object { if ($_ -match '^Mod(\d+)Directory=([^,]+),(\w+)') { [pscustomobject]@{ At = [int]$Matches[1]; Id = $Matches[2].Trim(); On = $Matches[3] -eq 'True' } } } | Sort-Object At)
$on = @($mine | Where-Object On | ForEach-Object Id); $have = @($mine | ForEach-Object Id); $bad = 0
foreach ($m in $host_) { if ($on -notcontains $m.Id) { $bad++; if ($have -contains $m.Id) { Write-Host "SWITCHED OFF  $($m.Name)" } else { Write-Host "MISSING       $($m.Name)  https://steamcommunity.com/sharedfiles/filedetails/?id=$($m.Id)" } } }
foreach ($id in $on) { if (@($host_ | ForEach-Object Id) -notcontains $id) { $bad++; Write-Host "SWITCH OFF    $id (the host does not run it)" } }
$a = @($host_ | ForEach-Object Id | Where-Object { $on -contains $_ }); $b = @($on | Where-Object { $a -contains $_ })
for ($i = 0; $i -lt $a.Count; $i++) { if ($a[$i] -ne $b[$i]) { $bad++; Write-Host "ORDER         differs from place $($i + 1): the host has $(($host_ | Where-Object Id -eq $a[$i]).Name) there"; break } }
if ($bad -eq 0) { Write-Host "Your mods match the host's: same mods, same order." }
Read-Host "Enter to close"
'''

README = '''Pacific 2027 co-op: what to install
===================================

You need Sea Power on Steam and the same mods as the host, in the same order.

1. Subscribe to the {n} Workshop mods in "mods.html" (open it in a browser; the names are links). Keel and Anchor Chain are among them:
   follow the set-up steps on their Workshop pages first.
2. Copy the folder "Pacific2027Addon" into
   ...\\steamapps\\common\\Sea Power\\Sea Power_Data\\StreamingAssets
3. In the game's Mods menu switch on exactly these mods, in the order of the list. Pacific2027Addon is number {at}. Restart the game.
4. Close the game and run "check-my-mods.ps1" (right-click > Run with PowerShell). It changes nothing and tells you what differs.

To play: join the host's lobby in the multiplayer window (Ctrl+F9). When the host shares the campaign, a Join button appears at the top.
Joining compares versions too and says what is different. Your own campaigns are not touched: in co-op only the host saves.

Made {day}. When the host updates the add-on, you need the new zip.
'''

def name_of(folder):
    p = os.path.join(folder, '_info.ini')
    if os.path.exists(p):
        m = re.search(r'(?mi)^\s*Name\s*=\s*(.+)$', open(p, encoding='utf-8-sig', errors='ignore').read())
        if m: return m.group(1).strip()
    return os.path.basename(folder)

def main():
    sys.stdout.reconfigure(encoding='utf-8')
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'dist')
    text = open(SETTINGS, encoding='utf-8-sig', errors='ignore').read(); mods = []; local = []
    for n, d, on in sorted((int(n), d.strip(), on) for n, d, on in re.findall(r'(?m)^Mod(\d+)Directory=([^,\r\n]+),(\w+)', text)):
        if on != 'True': continue
        if d == OURS: mods.append((d, 'Pacific 2027 (this add-on, in the zip)')); continue
        if not d.isdigit(): local.append(d); continue
        if not os.path.isdir(os.path.join(SHOP, d)): print('Switched on, but not installed (left out):', d); continue
        mods.append((d, name_of(os.path.join(SHOP, d))))
    if local: print('Not from the Workshop, so a friend cannot subscribe to them:', ', '.join(local))
    if OURS not in [m[0] for m in mods]: print('The add-on is switched off here.'); return 1
    esc = lambda s: s.replace('&', '&amp;').replace('<', '&lt;')
    rows = '\n'.join(f'<li>{esc(n)}</li>' if i == OURS else f'<li><a href="https://steamcommunity.com/sharedfiles/filedetails/?id={i}">{esc(n)}</a></li>' for i, n in mods)
    os.makedirs(out, exist_ok=True); path = os.path.abspath(os.path.join(out, 'Pacific2027-coop.zip'))
    with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED) as z:
        z.writestr('READ ME FIRST.txt', README.format(n=len(mods) - 1, at=[m[0] for m in mods].index(OURS) + 1, day=time.strftime('%d %B %Y')).replace('\n', '\r\n'))
        z.writestr('mods.html', '<!doctype html><meta charset="utf-8"><title>Mods for Pacific 2027 co-op</title><body style="font:16px sans-serif;max-width:40em;margin:2em auto"><h1>Mods, in this order</h1><ol>\n' + rows + '\n</ol>')
        z.writestr('mods.txt', '\r\n'.join(f'{i}\t{n}' for i, n in mods)); z.writestr('check-my-mods.ps1', '\ufeff' + CHECK.replace('\n', '\r\n'))
        for folder, _, names in os.walk(GAME):
            for n in names:
                if not n.lower().endswith('.pdb'): f = os.path.join(folder, n); z.write(f, os.path.join(OURS, os.path.relpath(f, GAME)))
    print(f'{path}: {len(mods)} mods, {os.path.getsize(path) / 1048576:.1f} MB')
    return 0

sys.exit(main())
