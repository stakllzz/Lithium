#!/usr/bin/env python3
"""
Генератор логотипа Lithium Launcher: lithium.ico, lithium.png, lithium-mark.png, lithium-logo.svg.

Знак — атом лития (ядро, внутренняя оболочка с 2 электронами, внешняя с 1), в котором ядро — кнопка «Играть».
Внешний электрон «выходит» из орбиты: разрыв в кольце. Под каждый размер ICO знак рисуется отдельно
(на 16–32 px убираются мелкие детали и утолщаются линии), а не просто уменьшается.

Запуск: python3 tools/make_icon.py   (нужен Pillow)
"""
import math, struct, io, os, sys
from PIL import Image, ImageDraw

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "Lithium.Launcher", "Assets")
INK = (10, 10, 10)

def detail(px):
    """Параметры знака в долях холста для данного размера."""
    if px <= 16: return dict(ring=0.095, gap=30, ev=0.105, inner=False, tri=1.38)
    if px <= 24: return dict(ring=0.075, gap=27, ev=0.09,  inner=False, tri=1.30)
    if px <= 32: return dict(ring=0.058, gap=24, ev=0.078, inner=False, tri=1.20)
    if px <= 48: return dict(ring=0.044, gap=22, ev=0.07,  inner=True,  tri=1.08)
    return           dict(ring=0.032, gap=20, ev=0.062, inner=True,  tri=1.0)

R_OUT, R_IN, E_ANGLE = 0.335, 0.19, -45.0

def mark(d, S, color, cx=0.5, cy=0.5, inner_alpha=0.5):
    """Рисует знак на RGBA-слое d (ImageDraw.Draw) в системе координат холста S пикселей."""
    p = detail(S // SS) if False else None  # заглушка, параметры передаём снаружи

def draw_mark(img, S, prm, color, inner_alpha=0.5):
    """img — RGBA-слой размером S×S (уже в суперсэмплинге)."""
    d = ImageDraw.Draw(img)
    c = S / 2

    def disc(x, y, r, fill):
        d.ellipse([x - r, y - r, x + r, y + r], fill=fill)

    col = color + (255,)
    # внешняя орбита: дуга с разрывом вокруг электрона, закруглённые концы
    s = prm["ring"] * S
    R = R_OUT * S
    gap = prm["gap"]
    a0, a1 = E_ANGLE + gap, E_ANGLE - gap + 360
    d.arc([c - R - s / 2, c - R - s / 2, c + R + s / 2, c + R + s / 2], a0, a1, fill=col, width=max(1, round(s)))
    for a in (a0, a1):
        disc(c + R * math.cos(math.radians(a)), c + R * math.sin(math.radians(a)), s / 2, col)
    # внешний электрон — в разрыве
    ex, ey = c + R * math.cos(math.radians(E_ANGLE)), c + R * math.sin(math.radians(E_ANGLE))
    disc(ex, ey, prm["ev"] * S, col)

    # внутренняя оболочка с двумя электронами
    if prm["inner"]:
        r = R_IN * S
        si = 0.018 * S
        ic = color + (round(255 * inner_alpha),)
        layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
        ld = ImageDraw.Draw(layer)
        ld.ellipse([c - r - si / 2, c - r - si / 2, c + r + si / 2, c + r + si / 2], outline=ic, width=max(1, round(si)))
        img.alpha_composite(layer)
        for a in (160, 340):
            disc(c + r * math.cos(math.radians(a)), c + r * math.sin(math.radians(a)), 0.027 * S, col)

    # ядро — скруглённый треугольник «Играть»
    k = prm["tri"]
    w, h, rr = 0.17 * k, 0.20 * k, 0.024 * k
    ox = 0.014 * k   # оптический центр треугольника правее геометрического
    pts = [(-w * 0.42 + ox, -h / 2), (-w * 0.42 + ox, h / 2), (w * 0.58 + ox, 0)]
    # сжимаем на радиус и обводим кругом — получаем скруглённые углы
    def shrink(poly, r):
        n = len(poly); out = []
        for i in range(n):
            x0, y0 = poly[i - 1]; x1, y1 = poly[i]; x2, y2 = poly[(i + 1) % n]
            def unit(ax, ay, bx, by):
                dx, dy = bx - ax, by - ay; L = math.hypot(dx, dy); return dx / L, dy / L
            u1 = unit(x1, y1, x0, y0); u2 = unit(x1, y1, x2, y2)
            bis = (u1[0] + u2[0], u1[1] + u2[1]); bl = math.hypot(*bis)
            bis = (bis[0] / bl, bis[1] / bl)
            sin_half = math.sqrt((1 - (u1[0] * u2[0] + u1[1] * u2[1])) / 2)
            dist = r / sin_half
            out.append((x1 + bis[0] * dist, y1 + bis[1] * dist))
        return out
    inner_pts = shrink(pts, rr)
    P = [(c + x * S, c + y * S) for x, y in inner_pts]
    d.polygon(P, fill=col)
    for i in range(3):
        x0, y0 = P[i]; x1, y1 = P[(i + 1) % 3]
        d.line([x0, y0, x1, y1], fill=col, width=round(2 * rr * S))
        disc(x0, y0, rr * S, col)

def tile_layer(S, flat):
    """Белая плитка со скруглением и еле заметной тенью по низу (на мелких размерах — плоская)."""
    m, rad = 0.035 * S, 0.225 * S
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([m, m, S - m, S - m], radius=rad, fill=255)
    grad = Image.new("RGBA", (S, S))
    gp = grad.load()
    for y in range(S):
        t = y / (S - 1)
        v = 255 if flat else round(255 - 24 * (t ** 1.6))
        for x in range(S): gp[x, y] = (v, v, v, 255)
    out = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    out.paste(grad, (0, 0), mask)
    if not flat:   # тонкая внутренняя кромка
        edge = Image.new("L", (S, S), 0)
        ImageDraw.Draw(edge).rounded_rectangle([m, m, S - m, S - m], radius=rad, outline=255, width=max(1, round(S * 0.006)))
        out.paste(Image.new("RGBA", (S, S), (200, 200, 200, 255)), (0, 0), edge)
    return out

SS = 4
def render_icon(px):
    S = px * (8 if px <= 64 else SS)
    prm = detail(px)
    img = tile_layer(S, flat=px <= 32)
    layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    draw_mark(layer, S, prm, INK, inner_alpha=0.45)
    img.alpha_composite(layer)
    return img.resize((px, px), Image.LANCZOS)

def render_mark(px=512):
    """Только знак — белый на прозрачном фоне (для тёмного интерфейса приложения)."""
    S = px * 4
    layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    draw_mark(layer, S, detail(256), (255, 255, 255), inner_alpha=0.5)
    return layer.resize((px, px), Image.LANCZOS)

def write_ico(path, images):
    """ICO вручную: BMP-записи для < 256 px (совместимо со всем), PNG для 256."""
    entries, blobs = [], []
    for im in images:
        w, h = im.size
        if w >= 256:
            buf = io.BytesIO(); im.save(buf, "PNG"); data = buf.getvalue()
        else:
            px = im.convert("RGBA").load()
            rows = bytearray()
            for y in range(h - 1, -1, -1):
                for x in range(w):
                    r, g, b, a = px[x, y]
                    rows += bytes((b, g, r, a))
            mask_row = ((w + 31) // 32) * 4
            data = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(rows), 0, 0, 0, 0) + bytes(rows) + bytes(mask_row * h)
        entries.append((w, h, data)); blobs.append(data)
    head = struct.pack("<HHH", 0, 1, len(entries))
    off = 6 + 16 * len(entries)
    table = b""
    for (w, h, data) in entries:
        table += struct.pack("<BBBBHHII", 0 if w >= 256 else w, 0 if h >= 256 else h, 0, 0, 1, 32, len(data), off)
        off += len(data)
    with open(path, "wb") as f:
        f.write(head + table + b"".join(blobs))

def svg():
    """Векторный мастер (крупная деталировка), та же геометрия."""
    S = 512; c = S / 2; prm = detail(256)
    def pt(r, a): return c + r * S * math.cos(math.radians(a)), c + r * S * math.sin(math.radians(a))
    a0, a1 = E_ANGLE + prm["gap"], E_ANGLE - prm["gap"] + 360
    x0, y0 = pt(R_OUT, a0); x1, y1 = pt(R_OUT, a1); ex, ey = pt(R_OUT, E_ANGLE)
    rr = R_OUT * S
    w, h, rad, ox = 0.17, 0.20, 0.024, 0.014
    tri = [(-w * 0.42 + ox, -h / 2), (-w * 0.42 + ox, h / 2), (w * 0.58 + ox, 0)]
    cx = [c + x * S for x, _ in tri]; cy = [c + y * S for _, y in tri]
    ip = [pt(R_IN, 160), pt(R_IN, 340)]
    m = 0.035 * S
    return f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {S} {S}" width="{S}" height="{S}" role="img" aria-label="Lithium Launcher">
  <defs>
    <linearGradient id="tile" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#e7e7e7"/></linearGradient>
  </defs>
  <rect x="{m:.1f}" y="{m:.1f}" width="{S - 2 * m:.1f}" height="{S - 2 * m:.1f}" rx="{0.225 * S:.1f}" fill="url(#tile)" stroke="#c8c8c8" stroke-width="3"/>
  <g fill="none" stroke="#0a0a0a" stroke-linecap="round" stroke-linejoin="round">
    <path d="M {x0:.2f} {y0:.2f} A {rr:.2f} {rr:.2f} 0 1 1 {x1:.2f} {y1:.2f}" stroke-width="{prm["ring"] * S:.2f}"/>
    <circle cx="{c}" cy="{c}" r="{R_IN * S:.2f}" stroke-width="{0.018 * S:.2f}" stroke-opacity=".45"/>
    <path d="M {cx[0]:.2f} {cy[0]:.2f} L {cx[1]:.2f} {cy[1]:.2f} L {cx[2]:.2f} {cy[2]:.2f} Z" fill="#0a0a0a" stroke-width="{2 * rad * S:.2f}" transform="translate({c} {c}) scale(0.86) translate({-c} {-c})"/>
  </g>
  <g fill="#0a0a0a">
    <circle cx="{ex:.2f}" cy="{ey:.2f}" r="{prm["ev"] * S:.2f}"/>
    <circle cx="{ip[0][0]:.2f}" cy="{ip[0][1]:.2f}" r="{0.027 * S:.2f}"/>
    <circle cx="{ip[1][0]:.2f}" cy="{ip[1][1]:.2f}" r="{0.027 * S:.2f}"/>
  </g>
</svg>
'''

if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    sizes = [16, 24, 32, 48, 64, 128, 256]
    write_ico(os.path.join(OUT, "lithium.ico"), [render_icon(s) for s in sizes])
    render_icon(512).save(os.path.join(OUT, "lithium.png"))
    render_mark(512).save(os.path.join(OUT, "lithium-mark.png"))
    open(os.path.join(OUT, "lithium-logo.svg"), "w", encoding="utf-8").write(svg())
    print("готово:", ", ".join(sizes.__repr__() for _ in [0]))
