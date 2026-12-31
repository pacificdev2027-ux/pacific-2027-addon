import sys, numpy as np, time
import shipkit as S, designs, render
from multiprocessing import Pool
def one(a):
    g, yaw, pitch, w = a; return render.render(g, yaw, pitch, w, ss=2, exposure=1.2, background=(70, 96, 120, 255))
if __name__ == "__main__":
    from PIL import Image
    name, out = sys.argv[1], sys.argv[2]; t = time.time(); parts, img = getattr(designs, name)(); img.save(out + "_skin.png"); print("built", round(time.time() - t))
    tex = np.asarray(img); g = [parts[k].group(tex) for k in ("hull", "superstructure")] + [parts["hangar_door"].moved(np.array({"independence": (3.35, 15.0, -19), "ffx": (0, 12.4, -34)}[name])).group(tex)]
    print(sum(len(p.f) for p in parts.values()), "faces")
    v = ((90, 0, 1500), (38, 26, 1400), (205, 26, 1400), (90, 89.9, 1500), (30, 10, 1000))
    with Pool(5) as p: r = p.map(one, [(g, *a) for a in v])
    s = Image.new("RGB", (1500, sum(i.height for i in r[:4])), (70, 96, 120)); y = 0
    for i in r[:4]: s.paste(i.convert("RGB"), (0, y)); y += i.height
    s.save(out + ".jpg", quality=88); print(s.size, round(time.time() - t))
