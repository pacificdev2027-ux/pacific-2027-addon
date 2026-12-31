"""Which C# functions a frozen Sea Power is running: reads the game's memory (never writes) and samples a thread's stack.
Usage: python -I where_is_it_stuck.py <pid> [samples] [thread id]"""
import bisect, collections, ctypes as C, ctypes.wintypes as W, struct, sys, time
k = C.WinDLL("kernel32", use_last_error=True); ps = C.WinDLL("psapi")
pid = int(sys.argv[1]); samples = int(sys.argv[2]) if len(sys.argv) > 2 else 12
k.OpenProcess.restype = k.OpenThread.restype = k.CreateToolhelp32Snapshot.restype = W.HANDLE
k.ReadProcessMemory.argtypes = [W.HANDLE, C.c_void_p, C.c_void_p, C.c_size_t, C.POINTER(C.c_size_t)]
for f in (k.SuspendThread, k.ResumeThread, k.CloseHandle): f.argtypes = [W.HANDLE]
k.GetThreadContext.argtypes = [W.HANDLE, C.c_void_p]
h = k.OpenProcess(0x0410, False, pid)
if not h: sys.exit("cannot open the game: error %d" % C.get_last_error())
def rd(a, n):
    b = C.create_string_buffer(n); g = C.c_size_t()
    return b.raw[:g.value] if k.ReadProcessMemory(h, a, b, n, C.byref(g)) else b""
def q(a): b = rd(a, 8); return struct.unpack("<Q", b)[0] if len(b) == 8 else 0
def st(a):
    b = rd(a, 96) or rd(a, 16); b = b.split(b"\0")[0]
    return b.decode("ascii", "replace") if 0 < len(b) < 96 else "?"
ps.EnumProcessModulesEx.argtypes = [W.HANDLE, C.c_void_p, W.DWORD, C.POINTER(W.DWORD), W.DWORD]
ps.GetModuleBaseNameW.argtypes = [W.HANDLE, C.c_void_p, C.c_wchar_p, W.DWORD]
arr = (C.c_void_p * 1024)(); need = W.DWORD(); ps.EnumProcessModulesEx(h, arr, C.sizeof(arr), C.byref(need), 3)
mods = []
for m in arr[:need.value // 8]:
    n = C.create_unicode_buffer(200); ps.GetModuleBaseNameW(h, m, n, 200)
    pe = struct.unpack("<I", rd(m + 0x3c, 4))[0]; mods.append((m, struct.unpack("<I", rd(m + pe + 0x50, 4))[0], n.value, pe))
mono = next(m for m in mods if m[2].lower().startswith("mono-2.0"))
def export(m, name):
    base, _, _, pe = m; d = base + struct.unpack("<I", rd(base + pe + 0x88, 4))[0]
    nn, fa, na, oa = struct.unpack("<IIII", rd(d + 24, 16)); names = struct.unpack("<%dI" % nn, rd(base + na, 4 * nn))
    for i, r in enumerate(names):
        if st(base + r) == name: return base + struct.unpack("<I", rd(base + fa + 4 * struct.unpack("<H", rd(base + oa + 2 * i, 2))[0], 4))[0]
f = export(mono, "mono_get_root_domain"); b = rd(f, 32); i = b.find(b"\x48\x8b\x05")
domain = q(f + i + 7 + struct.unpack("<i", b[i + 3:i + 7])[0])
methods = []; dm = rd(domain, 0x600)
for o in range(0, len(dm) - 7, 8):
    t = struct.unpack_from("<Q", dm, o)[0]; head = rd(t, 16) if t > 0x10000 else b""
    if len(head) == 16 and struct.unpack("<Q", head[:8])[0] == domain:
        nc = struct.unpack_from("<i", head, 8)[0]
        if 0 < nc < 100000:
            for c in struct.unpack("<%dQ" % nc, rd(t + 16, 8 * nc)):
                b = rd(c, 24 + 64 * 8); ne = struct.unpack_from("<i", b, 4)[0] if len(b) > 24 else 0
                for ji in struct.unpack_from("<%dQ" % min(max(ne, 0), 64), b, 24) if ne > 0 else ():
                    j = rd(ji, 32)
                    if len(j) == 32: me, _, cs, sz = struct.unpack("<QQQi", j[:28]); methods.append((cs, sz, me))
            if methods: break
methods.sort(); starts = [m[0] for m in methods]; print(len(methods), "compiled functions known")
known = {}
def name(me):
    if me not in known:
        b = rd(me, 40); kl, _, nm = struct.unpack("<QQQ", b[8:32]) if len(b) == 40 else (0, 0, 0)
        known[me] = f"{st(q(kl + 0x48))}.{st(nm)}"
    return known[me]
def find(a):
    i = bisect.bisect_right(starts, a) - 1
    if i >= 0 and a < methods[i][0] + methods[i][1]: return f"{name(methods[i][2])} +0x{a - methods[i][0]:x}"
def native(a): return next((f"[{m[2]}+0x{a - m[0]:x}]" for m in mods if m[0] <= a < m[0] + m[1]), None)
class TE(C.Structure): _fields_ = [("s", W.DWORD), ("u", W.DWORD), ("tid", W.DWORD), ("pid", W.DWORD), ("a", W.LONG), ("b", W.LONG), ("f", W.DWORD)]
if len(sys.argv) > 3: tid = int(sys.argv[3])
else:
    s = k.CreateToolhelp32Snapshot(4, 0); e = TE(); e.s = C.sizeof(e); k.Thread32First.argtypes = k.Thread32Next.argtypes = [W.HANDLE, C.c_void_p]; ok = k.Thread32First(s, C.byref(e)); tid = 0
    while ok and not tid:
        if e.pid == pid: tid = e.tid
        ok = k.Thread32Next(s, C.byref(e))
th = k.OpenThread(0x4A, False, tid); print("thread", tid)
raw = C.create_string_buffer(1232 + 16); ctx = (C.addressof(raw) + 15) & ~15
tops = collections.Counter(); every = None
for n in range(samples):
    C.memset(ctx, 0, 1232); C.memmove(ctx + 0x30, struct.pack("<I", 0x100003), 4)
    k.SuspendThread(th)
    try:
        good = k.GetThreadContext(th, ctx); cx = C.string_at(ctx, 1232); rsp, = struct.unpack_from("<Q", cx, 0x98); rip, = struct.unpack_from("<Q", cx, 0xF8)
        stack = b"".join(rd(rsp + i * 4096, 4096) for i in range(24))
        if not stack: stack = rd(rsp, 0x1000 - (rsp & 0xFFF))
    finally: k.ResumeThread(th)
    fr = [find(a) for a in struct.unpack("<%dQ" % (len(stack) // 8), stack[:len(stack) // 8 * 8])]; fr = [x for x in fr if x]
    tops[find(rip) or native(rip) or hex(rip)] += 1
    s = list(dict.fromkeys(fr)); every = [x for x in every if x in s] if every is not None else s
    if n == samples - 1: print("\n-- last sample, innermost first"); print("\n".join(s[:70]))
    time.sleep(0.05)
print("\n-- running:"); print("\n".join(f"{c} {t}" for t, c in tops.most_common(12)))
print("\n-- in every sample (the loop is in one of the first), innermost first"); print("\n".join(every[:60]))
