"""Frees Sea Power from Noesis' endless search of a deleted element's property table. Usage: python -I free_it.py <pid> <main thread id>. Ask the player first: it writes into the game."""
import sys,struct,ctypes as C,time,io,contextlib
pid_,tid_=sys.argv[1:3]; sys.argv=['x',pid_,'1',tid_]
with contextlib.redirect_stdout(io.StringIO()): exec(open('where_is_it_stuck.py',encoding='utf-8').read())
noe=next(m for m in mods if m[2]=='Noesis.dll'); B=noe[0]; code=bytes.fromhex('4883f901745dffc24123d18bc248c1e0044903c0488b08483bcb75e4'); at=rd(B+0x1f900,0x200).find(code)
assert at>0,'another Noesis version'
LO,HI=B+0x1f900+at,B+0x1f900+at+len(code); print('loop',hex(LO-B),hex(HI-B)); assert LO<=B+0x1f984<HI and LO<=B+0x1f997<HI
k.WriteProcessMemory.argtypes=[W.HANDLE,C.c_void_p,C.c_void_p,C.c_size_t,C.POINTER(C.c_size_t)]
hw=k.OpenProcess(0x0438,False,int(pid_)); assert hw
def wr(a,b): assert k.WriteProcessMemory(hw,a,C.create_string_buffer(b,len(b)),len(b),None), C.get_last_error()
def regs():
    C.memset(ctx,0,1232); C.memmove(ctx+0x30,struct.pack('<I',0x100003),4); assert k.GetThreadContext(th,ctx)
    return struct.unpack_from('<17Q',C.string_at(ctx,1232),0x78)
def sample():
    k.SuspendThread(th)
    try: return regs()
    finally: k.ResumeThread(th)
freed=0; end=time.time()+40
while time.time()<end and freed<40:
    a=[]
    for _ in range(12): a.append(sample()); time.sleep(.01)
    if not all(LO<=x[16]<HI and x[7]==a[0][7] and x[4]==a[0][4] for x in a): time.sleep(.2); continue
    obj,tab,mask=a[0][7],a[0][8],a[0][9]
    if q(obj+0x28)!=tab or mask>4095: print('not what I expected, stopping',hex(obj)); break
    slot=tab+16*(a[0][2]&mask); k.SuspendThread(th)
    try: old=rd(slot,8); wr(obj+0x34,b'\0\0\0\0'); wr(slot,struct.pack('<Q',1))
    finally: k.ResumeThread(th)
    for _ in range(200):
        x=sample()
        if not(LO<=x[16]<HI and x[7]==obj): break
        time.sleep(.005)
    if rd(slot,8)==struct.pack('<Q',1): wr(slot,old)
    freed+=1; print('freed',freed,hex(obj),'now at',find(x[16]) or native(x[16]) or hex(x[16]))
print('done',freed)
