"""What a Dynamic Campaign Mod or Sea Power update changed under the add-on's patches.

python -I tools/mod_update_check.py           quick: is the installed version the one we were tested with? (check.ps1 runs this)
python -I tools/mod_update_check.py --diff    decompiles a changed version and lists, per file of ours, the patched methods that changed or are gone
python -I tools/mod_update_check.py --accept <dcm version>   records the installed versions as tested (after fixing and testing)
Needs ilspycmd (dotnet tool). Decompiled code is for reading only.
"""
import hashlib, json, os, re, shutil, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
SRC = os.path.join(ROOT, "Pacific2027Addon", "src")
BASE = os.path.join(HERE, "mod_baseline.json")
STEAM = r"D:\SteamLibrary\steamapps"
DLLS = {
    "Dynamic Campaign Mod": STEAM + r"\workshop\content\1286220\3813157776\DynamicCampaignMod.dll",
    "Sea Power": STEAM + r"\common\Sea Power\Sea Power_Data\Managed\Seapower-Scripts.dll",
}


def sha(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest()


def new_dir(name):
    return os.path.join(ROOT, "decomp", "new-" + ("dcm" if name.startswith("Dynamic") else "game"))


def tree(folder):
    out = {}
    for d, _, files in os.walk(folder):
        for f in files:
            if f.endswith(".cs"):
                out.setdefault(f[:-3], []).append(os.path.join(d, f))
    return out


def text(paths):
    return "\n".join(open(p, encoding="utf-8-sig", errors="replace").read() for p in sorted(paths)).replace("\r", "")


def member(code, name):
    """Every declaration of the member with its body, as one string ('' if there is none)."""
    if name == ".ctor":
        return code
    found = []
    for m in re.finditer(r"^[ \t]+(?:\[[^\n]*\][ \t]*)?(?:public|private|internal|protected|static)[^\n;={}()]*\b" + re.escape(name) + r"\b[^\n]*", code, re.M):
        i, line = m.end(), m.group(0)
        if line.rstrip().endswith(";"):
            found.append(line)
            continue
        start = code.find("{", m.start())
        if start < 0:
            continue
        depth, i = 0, start
        while i < len(code):
            depth += (code[i] == "{") - (code[i] == "}")
            i += 1
            if depth == 0:
                break
        found.append(code[m.start():i])
    return "\n".join(found)


def targets():
    """(our file, their type, member or None) for everything the add-on patches or reaches by name."""
    seen = set()
    name = r'(?:nameof\(\s*[\w.<>]*?(\w+)\s*\)|"(\w+)")'
    for d, dirs, files in os.walk(SRC):
        dirs[:] = [x for x in dirs if x not in ("obj", "bin")]
        for f in files:
            if not f.endswith(".cs"):
                continue
            ours, code = os.path.relpath(os.path.join(d, f), SRC), open(os.path.join(d, f), encoding="utf-8-sig").read()
            for m in re.finditer(r"typeof\(\s*([\w.]+)\s*\)(?:\s*,\s*" + name + ")?", code):
                seen.add((ours, m.group(1).split(".")[-1], m.group(2) or m.group(3)))
            for m in re.finditer(r'"([\w.+]+\.\w+):(\w+)"', code):
                seen.add((ours, re.split(r"[.+]", m.group(1))[-1], m.group(2)))
            for m in re.finditer(r'TypeByName\(\s*"([\w.+]+)"\s*\)(?:\s*,\s*' + name + ")?", code):
                seen.add((ours, re.split(r"[.+]", m.group(1))[-1], m.group(2) or m.group(3)))
            # ____field parameters belong to the type patched just above them
            for m in re.finditer(r"HarmonyPatch\(typeof\(([\w.]+)\)", code):
                end = code.find("[HarmonyPatch", m.end())
                for g in re.finditer(r"\b___(\w+)", code[m.end():end if end > 0 else len(code)]):
                    seen.add((ours, m.group(1).split(".")[-1], g.group(1)))
    return seen


def main():
    base = json.load(open(BASE)) if os.path.exists(BASE) else {}
    if "--accept" in sys.argv:
        version = sys.argv[sys.argv.index("--accept") + 1]
        for name, dll in DLLS.items():
            now = sha(dll)
            if base.get(name, {}).get("sha256") == now:
                continue
            fresh = new_dir(name)
            keep = "decomp/dcm-" + version if name.startswith("Dynamic") else "decomp/game-" + now[:8]
            if os.path.isdir(fresh) and not os.path.exists(os.path.join(ROOT, keep)):
                shutil.move(fresh, os.path.join(ROOT, keep))
            if not os.path.isdir(os.path.join(ROOT, keep)):
                sys.exit(f"No decompiled code for {name}: run --diff first.")
            base[name] = {"sha256": now, "code": keep}
        json.dump(base, open(BASE, "w"), indent=2)
        print("Recorded as tested.")
        return
    changed = [n for n, dll in DLLS.items() if base.get(n, {}).get("sha256") != sha(dll)]
    if not changed:
        print("Mod versions: Dynamic Campaign Mod and Sea Power are the ones the add-on was tested with.")
        return
    print("Mod versions: CHANGED since the add-on was tested: " + ", ".join(changed) + ". See notes\\after-a-mod-update.md.")
    if "--diff" not in sys.argv:
        return
    wanted = targets()
    for name in changed:
        fresh = new_dir(name)
        mark = os.path.join(fresh, "source.sha256")
        if not (os.path.exists(mark) and open(mark).read() == sha(DLLS[name])):
            if os.path.exists(fresh):
                shutil.rmtree(fresh)
            os.makedirs(fresh)
            refs = ["-r", os.path.dirname(DLLS["Sea Power"]), "-r", STEAM + r"\common\Sea Power\BepInEx\core"] if name.startswith("Dynamic") else []
            subprocess.run(["ilspycmd", "-p", "-o", fresh, *refs, DLLS[name]], check=True, stdout=subprocess.DEVNULL)
            open(mark, "w").write(sha(DLLS[name]))
        old, new = tree(os.path.join(ROOT, base[name]["code"])), tree(fresh)
        print(f"\n== {name}: patched or used by name, and different now")
        hits = 0
        for ours, kind, what in sorted(wanted, key=lambda t: (t[0], t[1], t[2] or "")):
            if kind not in old:
                continue
            if kind not in new:
                print(f"  {ours}: {kind} is GONE")
                hits += 1
                continue
            if what is None:
                continue
            a, b = member(text(old[kind]), what), member(text(new[kind]), what)
            if a and a != b:
                print(f"  {ours}: {kind}.{what} " + ("changed" if b else "is GONE"))
                hits += 1
        print(f"  {hits} to look at. Compare the two versions under decomp\\.")


main()
