"""
Makes the ~27 second Perchy promo video from real app frames.

  1. dotnet run --project Perchy.Tests -- <work> --video     (renders frames + exports the Inter font)
  2. python tools/make-video.py <work> <out.mp4> [path-to-ffmpeg]

Needs Pillow and ffmpeg. 1920x1080, 30 fps, no audio (add music in your editor or on the platform).
"""
import json, math, os, subprocess, sys
from PIL import Image, ImageDraw, ImageFilter, ImageFont

WORK, OUT = sys.argv[1], sys.argv[2]
FFMPEG = sys.argv[3] if len(sys.argv) > 3 else "ffmpeg"
FR = os.path.join(WORK, "frames")
FONTS = os.path.join(WORK, "fonts")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
W, H, FPS = 1920, 1080, 30
DURATION = 27.0

def font(weight, size): return ImageFont.truetype(os.path.join(FONTS, f"Inter-{weight}.ttf"), size)

TEXT, SUB, ACCENT = (236, 236, 241), (150, 151, 165), (139, 141, 242)

# ── easing ────────────────────────────────────────────────────────────
def clamp(x, a=0.0, b=1.0): return max(a, min(b, x))
def prog(t, a, b): return clamp((t - a) / (b - a)) if b > a else float(t >= a)
def out_cubic(x): return 1 - (1 - x) ** 3
def in_out(x): return 4 * x ** 3 if x < 0.5 else 1 - (-2 * x + 2) ** 3 / 2
def out_back(x, s=1.5): x -= 1; return 1 + (s + 1) * x ** 3 + s * x ** 2
def lerp(a, b, x): return a + (b - a) * x

# ── background: soft gradient + slow glowing blobs ────────────────────
def make_background():
    bg = Image.new("RGB", (W, H))
    d = ImageDraw.Draw(bg)
    for y in range(H):
        k = y / H
        d.line([(0, y), (W, y)], fill=(int(lerp(20, 15, k)), int(lerp(21, 16, k)), int(lerp(28, 21, k))))
    return bg

def make_blob(color, r):
    im = Image.new("RGBA", (r * 4, r * 4), (0, 0, 0, 0))
    ImageDraw.Draw(im).ellipse([r, r, r * 3, r * 3], fill=color)
    return im.filter(ImageFilter.GaussianBlur(r * 0.55))

BG = make_background()
BLOBS = [(make_blob((120, 110, 255, 70), 260), (300, 220), (40, 25), 0.07),
         (make_blob((70, 170, 200, 55), 300), (1600, 860), (35, 30), 0.05),
         (make_blob((210, 120, 170, 40), 220), (1500, 140), (30, 20), 0.06)]

def background(t):
    im = BG.copy()
    for blob, (x, y), (ax, ay), sp in BLOBS:
        bx = x + ax * math.sin(t * sp * 6.28) - blob.width // 2
        by = y + ay * math.cos(t * sp * 6.28) - blob.height // 2
        im.paste(blob, (int(bx), int(by)), blob)
    return im

# a few blurred "other app" windows, so the board reads as sitting on a desktop
def make_desktop():
    im = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    for (x, y, w, h) in [(90, 250, 620, 520), (1240, 300, 600, 600), (520, 690, 760, 360)]:
        d.rounded_rectangle([x, y, x + w, y + h], 22, fill=(36, 37, 46, 255))
        d.rounded_rectangle([x, y, x + w, y + 44], 22, fill=(44, 45, 56, 255))
        d.rectangle([x, y + 22, x + w, y + 44], fill=(44, 45, 56, 255))
        for i, c in enumerate([(232, 104, 104), (230, 180, 90), (110, 196, 130)]):
            d.ellipse([x + 20 + i * 22, y + 15, x + 34 + i * 22, y + 29], fill=c + (255,))
        for j in range(5):
            d.rounded_rectangle([x + 30, y + 80 + j * 46, x + 30 + int(w * (0.75 - 0.1 * (j % 3))), y + 100 + j * 46], 8, fill=(52, 53, 64, 255))
    return im.filter(ImageFilter.GaussianBlur(5))

DESKTOP = make_desktop()

# ── the board (real app frames) ───────────────────────────────────────
SHELL = (24, 24, 1496, 1056)   # the window without its transparent margin (2x pixels)
RADIUS = 36
_cache = {}

def mask_for(size):
    key = ("mask", size)
    if key not in _cache:
        m = Image.new("L", size, 0)
        ImageDraw.Draw(m).rounded_rectangle([0, 0, size[0] - 1, size[1] - 1], RADIUS, fill=255)
        _cache[key] = m
    return _cache[key]

def board(name):
    if name not in _cache:
        im = Image.open(os.path.join(FR, name + ".png")).convert("RGB").crop(SHELL).convert("RGBA")
        im.putalpha(mask_for(im.size))
        _cache[name] = im
    return _cache[name]

def info(name):
    key = ("json", name)
    if key not in _cache:
        with open(os.path.join(FR, name + ".json"), encoding="utf-8") as f: _cache[key] = json.load(f)
    return _cache[key]

def card_rect(name, title):
    x1, y1, x2, y2 = info(name)["cards"][title]
    return (x1 - SHELL[0], y1 - SHELL[1], x2 - SHELL[0], y2 - SHELL[1])

BW, BH = SHELL[2] - SHELL[0], SHELL[3] - SHELL[1]

def shadow(size, blur=40, alpha=150):
    key = ("shadow", size, blur, alpha)
    if key not in _cache:
        pad = blur * 3
        s = Image.new("RGBA", (size[0] + pad * 2, size[1] + pad * 2), (0, 0, 0, 0))
        ImageDraw.Draw(s).rounded_rectangle([pad, pad + blur // 2, pad + size[0], pad + size[1] + blur // 2], RADIUS, fill=(0, 0, 0, alpha))
        _cache[key] = (s.filter(ImageFilter.GaussianBlur(blur)), pad)
    return _cache[key]

def place(canvas, im, cx, cy, scale, opacity=1.0, shadow_on=True):
    """Draws a board image centred at (cx, cy)."""
    w, h = max(1, int(im.width * scale)), max(1, int(im.height * scale))
    if shadow_on:
        sh, pad = shadow((w, h), blur=max(10, int(40 * scale)), alpha=int(150 * opacity))
        canvas.alpha_composite(sh, (int(cx - w / 2 - pad), int(cy - h / 2 - pad)))
    key = ("scaled", id(im), w, h)
    if key not in _cache:
        if len(_cache) > 400: [_cache.pop(k) for k in [k for k in _cache if isinstance(k, tuple) and k[0] == "scaled"][:200]]
        _cache[key] = im.resize((w, h), Image.LANCZOS)
    s = _cache[key]
    if opacity < 1:
        s = s.copy(); s.putalpha(s.getchannel("A").point(lambda a: int(a * opacity)))
    canvas.alpha_composite(s, (int(cx - w / 2), int(cy - h / 2)))

def mix(a, b, x):
    if x <= 0: return board(a)
    if x >= 1: return board(b)
    return Image.blend(board(a), board(b), x)

def to_screen(p, cx, cy, scale):
    return (cx + (p[0] - BW / 2) * scale, cy + (p[1] - BH / 2) * scale)

# ── text ──────────────────────────────────────────────────────────────
def text_center(canvas, txt, f, y, color, opacity=1.0, dy=0):
    if opacity <= 0: return
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    w = d.textlength(txt, font=f)
    d.text(((W - w) / 2, y + dy), txt, font=f, fill=color + (int(255 * opacity),))
    canvas.alpha_composite(layer)

def caption(canvas, t, a, b, title, sub=None):
    """Title (and a smaller line) at the top, fading in at a and out at b."""
    if t < a or t > b: return
    fin, fout = out_cubic(prog(t, a, a + 0.45)), 1 - prog(t, b - 0.35, b)
    o = min(fin, fout)
    dy = (1 - fin) * 24 - (1 - fout) * 12
    text_center(canvas, title, font("SemiBold", 54), 52, TEXT, o, dy)
    if sub: text_center(canvas, sub, font("Regular", 28), 126, SUB, o, dy)

def pill(canvas, txt, cx, cy, f, opacity=1.0, fill=(36, 37, 48), color=TEXT):
    if opacity <= 0: return
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    w = d.textlength(txt, font=f); h = f.size
    d.rounded_rectangle([cx - w / 2 - 26, cy - h / 2 - 16, cx + w / 2 + 26, cy + h / 2 + 18], (h + 34) / 2,
                        fill=fill + (int(235 * opacity),), outline=(62, 63, 78, int(255 * opacity)), width=2)
    d.text((cx - w / 2, cy - h / 2 - 4), txt, font=f, fill=color + (int(255 * opacity),))
    canvas.alpha_composite(layer)

LOGO = Image.open(os.path.join(ROOT, "Assets", "logo.png")).convert("RGBA")

def logo(canvas, cx, cy, size, opacity=1.0):
    if opacity <= 0 or size < 2: return
    im = LOGO.resize((int(size), int(size)), Image.LANCZOS)
    if opacity < 1: im.putalpha(im.getchannel("A").point(lambda a: int(a * opacity)))
    canvas.alpha_composite(im, (int(cx - size / 2), int(cy - size / 2)))

CURSOR = [(0, 0), (0, 34), (9, 26), (15, 40), (21, 37), (15, 24), (26, 24)]

def cursor(canvas, x, y, opacity=1.0):
    if opacity <= 0: return
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    pts = [(x + px, y + py) for px, py in CURSOR]
    d.polygon(pts, fill=(255, 255, 255, int(255 * opacity)), outline=(20, 20, 26, int(255 * opacity)), width=2)
    canvas.alpha_composite(layer)

def ring(canvas, rect, cx, cy, scale, x):
    """A soft pulse around a card (rect in board pixels)."""
    if x <= 0 or x >= 1: return
    a = math.sin(x * math.pi)
    (x1, y1), (x2, y2) = to_screen(rect[:2], cx, cy, scale), to_screen(rect[2:], cx, cy, scale)
    g = 6 + 14 * x
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    ImageDraw.Draw(layer).rounded_rectangle([x1 - g, y1 - g, x2 + g, y2 + g], 18 * scale + g, outline=ACCENT + (int(200 * a),), width=4)
    canvas.alpha_composite(layer.filter(ImageFilter.GaussianBlur(2)))

def sprite(src, rect):
    key = ("sprite", src, rect)
    if key not in _cache:
        x1, y1, x2, y2 = [int(v) for v in rect]
        im = board(src).crop((x1, y1, x2, y2)).copy()
        m = Image.new("L", im.size, 0)
        ImageDraw.Draw(m).rounded_rectangle([0, 0, im.width - 1, im.height - 1], 20, fill=255)
        im.putalpha(m)
        _cache[key] = im
    return _cache[key]

def fly(canvas, src, src_rect, dst_rect, x, cx, cy, scale, tilt=3.0):
    """A card lifted off the board and moved (x from 0 to 1)."""
    sp = sprite(src, src_rect)
    e = in_out(x)
    lift = math.sin(x * math.pi)
    sx = lerp(src_rect[0], dst_rect[0], e); sy = lerp(src_rect[1], dst_rect[1], e) - 26 * lift
    w, h = sp.width * scale * (1 + 0.05 * lift), sp.height * scale * (1 + 0.05 * lift)
    im = sp.resize((int(w), int(h)), Image.LANCZOS).rotate(-tilt * lift, expand=True, resample=Image.BICUBIC)
    px, py = to_screen((sx, sy), cx, cy, scale)
    sh, pad = shadow((int(w), int(h)), blur=18, alpha=int(120 * lift))
    canvas.alpha_composite(sh, (int(px - pad), int(py - pad + 10 * lift)))
    canvas.alpha_composite(im, (int(px), int(py)))
    cursor(canvas, px + w * 0.55, py + h * 0.45)

# ── timeline ──────────────────────────────────────────────────────────
CX, CY, SC = 960, 618, 0.80            # where the big board normally sits
TYPED = sorted(n[:-5] for n in os.listdir(FR) if n.startswith("type_") and n.endswith(".json"))
MTYPED = sorted(n[:-5] for n in os.listdir(FR) if n.startswith("mtype_") and n.endswith(".json") and "full" not in n) + ["mtype_full"]

def quick_cam(t):
    """Camera that leans in on the add box while typing."""
    zin, zout = in_out(prog(t, 7.0, 7.7)), in_out(prog(t, 10.2, 10.9))
    z = zin * (1 - zout)
    q = info("board")["quick"]
    focus = ((q[0] + q[2]) / 2 - SHELL[0] - 260, (q[1] + q[3]) / 2 - SHELL[1] + 150)
    scale = lerp(SC, 1.12, z)
    fx, fy = lerp(BW / 2, focus[0], z), lerp(BH / 2, focus[1], z)
    return CX - (fx - BW / 2) * scale, CY - (fy - BH / 2) * scale, scale

def render(t):
    c = background(t).convert("RGBA")

    # desktop windows behind the board (scenes 2-4)
    d = prog(t, 3.0, 3.8) * (1 - prog(t, 16.4, 17.0))
    if d > 0:
        dl = DESKTOP.copy(); dl.putalpha(dl.getchannel("A").point(lambda a: int(a * 0.55 * d))); c.alpha_composite(dl)

    # 1 ── intro
    if t < 3.1:
        pop = out_back(prog(t, 0.15, 0.85))
        gone = in_out(prog(t, 2.55, 3.05))
        logo(c, W / 2, 400 - 60 * gone, 210 * pop, 1 - gone)
        f1 = out_cubic(prog(t, 0.6, 1.25))
        text_center(c, "Perchy", font("Bold", 120), 540, TEXT, f1 * (1 - gone), (1 - f1) * 30 - 60 * gone)
        f2 = out_cubic(prog(t, 1.05, 1.7))
        text_center(c, "Your to-do board that stays on top.", font("Medium", 42), 700, SUB, f2 * (1 - gone), (1 - f2) * 24 - 60 * gone)
        return c

    # 2 ── the board arrives
    if t < 7.0:
        a = out_cubic(prog(t, 3.0, 3.9))
        place(c, board("board"), CX, CY + 140 * (1 - a), lerp(0.70, SC, a) + 0.006 * (t - 3.9) * (a >= 1), a)
        caption(c, t, 3.3, 7.0, "A calm board that sits on top of every app", "To do  ·  Doing  ·  Done")
        return c

    # 3 ── add a task in one line
    if t < 11.5:
        cx, cy, sc = quick_cam(t)
        k = prog(t, 7.7, 9.7)
        name = "board" if t < 7.7 else TYPED[min(len(TYPED) - 1, int(k * (len(TYPED) - 1) + 0.5))]
        img = mix(name, "added", prog(t, 9.95, 10.2)) if t >= 9.95 else board(name)
        place(c, img, cx, cy, sc)
        ring(c, card_rect("added", "Pick up the new laptop"), cx, cy, sc, prog(t, 10.2, 11.2))
        caption(c, t, 7.0, 11.5, "Add a task in one line", "Type it, press Enter. Add a date, a time or notes if you like.")
        return c

    # 4 ── drag cards across
    if t < 16.5:
        caption(c, t, 11.5, 16.5, "Drag cards as you go", "From To do, to Doing, to Done.")
        m1, m2 = prog(t, 12.1, 13.0), prog(t, 13.9, 14.8)
        if t < 12.1:
            place(c, board("added"), CX, CY, SC)
            p = to_screen(card_rect("added", "Send the Q3 report")[:2], CX, CY, SC)
            cursor(c, p[0] + 230 + 40 * (1 - out_cubic(prog(t, 11.5, 12.1))), p[1] + 50, prog(t, 11.6, 11.9))
        elif m1 < 1:
            place(c, board("move1_base"), CX, CY, SC)
            fly(c, "added", card_rect("added", "Send the Q3 report"), card_rect("move1_after", "Send the Q3 report"), m1, CX, CY, SC)
        elif t < 13.9:
            place(c, board("move1_after"), CX, CY, SC)
            ring(c, card_rect("move1_after", "Send the Q3 report"), CX, CY, SC, prog(t, 13.0, 13.7))
        elif m2 < 1:
            place(c, board("move2_base"), CX, CY, SC)
            fly(c, "move1_after", card_rect("move1_after", "Draft the December newsletter"), card_rect("move2_after", "Draft the December newsletter"), m2, CX, CY, SC)
        else:
            place(c, board("move2_after"), CX, CY, SC)
            ring(c, card_rect("move2_after", "Draft the December newsletter"), CX, CY, SC, prog(t, 14.8, 15.6))
        return c

    # 5 ── managers send tasks to people
    if t < 22.5:
        caption(c, t, 16.6, 22.5, "Send tasks to your team",
                "No accounts. It syncs through your shared OneDrive, Google Drive or Dropbox folder.")
        k = in_out(prog(t, 16.5, 17.3))
        small, ey = 0.50, 640
        ex, es = lerp(CX, 1410, k), lerp(SC, small, k)
        mx = lerp(-500, 510, k)
        # manager on the left
        mk = prog(t, 17.4, 18.7)
        mname = "board" if False else (MTYPED[min(len(MTYPED) - 1, int(mk * (len(MTYPED) - 1) + 0.5))] if t >= 17.4 else MTYPED[0])
        mimg = mix("mtype_full", "msent", prog(t, 18.9, 19.15)) if t >= 18.9 else board(mname)
        place(c, mimg, mx, ey, small, k)
        # employee on the right
        eimg = mix("move2_after", "received", prog(t, 19.9, 20.15)) if t >= 19.9 else board("move2_after")
        place(c, eimg, ex, lerp(CY, ey, k), es)
        lab = out_cubic(prog(t, 17.2, 17.7))
        pill(c, "Sarah  ·  manager", mx, 262, font("SemiBold", 24), lab)
        pill(c, "Ali", ex, 262, font("SemiBold", 24), lab)
        # the task flying across
        f = prog(t, 19.0, 19.9)
        if 0 < f < 1:
            q = info("mtype_full")["quick"]
            p0 = to_screen(((q[0] + q[2]) / 2 - SHELL[0], (q[1] + q[3]) / 2 - SHELL[1]), mx, ey, small)
            r = card_rect("received", "Prepare the client deck")
            p1 = to_screen(((r[0] + r[2]) / 2, (r[1] + r[3]) / 2), ex, ey, small)
            e = in_out(f)
            x, y = lerp(p0[0], p1[0], e), lerp(p0[1], p1[1], e) - 170 * math.sin(f * math.pi)
            layer = Image.new("RGBA", c.size, (0, 0, 0, 0))
            dd = ImageDraw.Draw(layer)
            fnt = font("Medium", 22); label = "Prepare the client deck"; tw = dd.textlength(label, font=fnt)
            dd.rounded_rectangle([x - tw / 2 - 22, y - 26, x + tw / 2 + 22, y + 26], 14, fill=(42, 43, 54, 245), outline=ACCENT + (255,), width=2)
            dd.text((x - tw / 2, y - 14), label, font=fnt, fill=TEXT + (255,))
            c.alpha_composite(layer)
        ring(c, card_rect("received", "Prepare the client deck"), ex, ey, small, prog(t, 20.15, 21.2))
        return c

    # 6 ── themes, then the end card
    if t < 24.4:
        k = in_out(prog(t, 22.5, 23.1))
        caption(c, t, 22.6, 24.4, "Easy on the eyes", "Eight calm themes, light and dark.")
        themes = ["received", "theme_Daylight", "theme_Forest", "theme_Lavender", "theme_Ocean"]
        x = prog(t, 22.9, 24.3) * (len(themes) - 1)
        i = min(int(x), len(themes) - 2)
        place(c, mix(themes[i], themes[i + 1], clamp((x - i) * 2.5 - 1.2)), lerp(1410, CX, k), lerp(640, CY, k), lerp(0.50, SC, k))
        return c

    end = in_out(prog(t, 24.4, 25.0))
    if end < 1:
        place(c, board("theme_Ocean"), CX, CY + 80 * end, SC * (1 - 0.15 * end), 1 - end)
    a1, a2, a3 = out_back(prog(t, 24.7, 25.3)), out_cubic(prog(t, 25.0, 25.6)), out_cubic(prog(t, 25.3, 25.9))
    logo(c, W / 2, 330, 170 * a1, min(1, a1))
    text_center(c, "Perchy", font("Bold", 104), 440, TEXT, a2, (1 - a2) * 24)
    text_center(c, "Free for Windows & Mac", font("Medium", 40), 590, SUB, a2, (1 - a2) * 24)
    pill(c, "github.com/C33NIE/Perchy", W / 2, 745, font("SemiBold", 34), a3, fill=(40, 41, 56), color=(196, 198, 255))
    fade = prog(t, DURATION - 0.4, DURATION)
    if fade > 0: c.alpha_composite(Image.new("RGBA", c.size, (14, 15, 20, int(255 * fade))))
    return c

# ── encode ────────────────────────────────────────────────────────────
if __name__ == "__main__":
    n = int(DURATION * FPS)
    only = os.environ.get("ONLY")  # e.g. ONLY=8.5,12.4 writes those moments as PNGs instead
    if only:
        for s in only.split(","):
            render(float(s)).convert("RGB").save(OUT.replace(".mp4", f"_{float(s):05.2f}.png"))
        sys.exit(0)
    p = subprocess.Popen([FFMPEG, "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", str(FPS),
                          "-i", "-", "-c:v", "libx264", "-preset", "slow", "-crf", "18", "-pix_fmt", "yuv420p",
                          "-movflags", "+faststart", OUT], stdin=subprocess.PIPE)
    for i in range(n):
        p.stdin.write(render(i / FPS).convert("RGB").tobytes())
        if i % 60 == 0: print(f"  {i / FPS:4.1f}s", flush=True)
    p.stdin.close(); p.wait()
    print("wrote", OUT)
