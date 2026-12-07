#!/usr/bin/env python3
"""
Скачивает шрифты интерфейса (все под SIL OFL 1.1), оставляет в них латиницу, кириллицу и знаки
и кладёт в src/Lithium.Launcher/Assets/Fonts/<Семейство>/. Из вариативных шрифтов (Manrope, Onest)
делает статичные начертания 400/500/600/700, потому что статичные файлы поддерживаются везде одинаково.

Запуск: python3 tools/fetch_fonts.py        (нужны fonttools и доступ к raw.githubusercontent.com)
Inter подключён пакетом Avalonia.Fonts.Inter и здесь не нужен.
"""
import io, os, sys, urllib.request
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer
from fontTools import subset

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "Lithium.Launcher", "Assets", "Fonts")
GF = "https://raw.githubusercontent.com/google/fonts/main/ofl/"
WEIGHTS = {"Regular": 400, "Medium": 500, "SemiBold": 600, "Bold": 700}

# Латиница, латиница-расширенная (европейские языки), кириллица, пунктуация, валюты, стрелки, цифры в кружках не нужны
UNICODES = (list(range(0x20, 0x7F)) + list(range(0xA0, 0x250)) + list(range(0x400, 0x530)) +
            list(range(0x1E00, 0x1F00)) + list(range(0x2000, 0x2070)) + list(range(0x20A0, 0x20C1)) +
            [0x2116, 0x2122, 0x2190, 0x2191, 0x2192, 0x2193, 0x2212, 0x2215, 0x221E, 0x2248, 0x2260, 0x2264, 0x2265,
             0x25B6, 0x25CF, 0x2713, 0x2715])

FAMILIES = [
    # (папка, семейство, источник начертаний, лицензия)
    ("FiraSans", "Fira Sans", {w: GF + f"firasans/FiraSans-{w}.ttf" for w in WEIGHTS}, GF + "firasans/OFL.txt"),
    ("IBMPlexSans", "IBM Plex Sans",
     {w: f"https://raw.githubusercontent.com/IBM/plex/master/packages/plex-sans/fonts/complete/ttf/IBMPlexSans-{w}.ttf" for w in WEIGHTS},
     GF + "ibmplexsans/OFL.txt"),
    ("PTSans", "PT Sans", {"Regular": GF + "ptsans/PT_Sans-Web-Regular.ttf", "Bold": GF + "ptsans/PT_Sans-Web-Bold.ttf"}, GF + "ptsans/OFL.txt"),
    ("Manrope", "Manrope", {"var": GF + "manrope/Manrope%5Bwght%5D.ttf"}, GF + "manrope/OFL.txt"),
    ("Onest", "Onest", {"var": GF + "onest/Onest%5Bwght%5D.ttf"}, GF + "onest/OFL.txt"),
    ("JetBrainsMono", "JetBrains Mono", {"var": GF + "jetbrainsmono/JetBrainsMono%5Bwght%5D.ttf"}, GF + "jetbrainsmono/OFL.txt"),
    ("IBMPlexMono", "IBM Plex Mono", {w: GF + f"ibmplexmono/IBMPlexMono-{w}.ttf" for w in WEIGHTS}, GF + "ibmplexmono/OFL.txt"),
]

def get(url):
    with urllib.request.urlopen(url, timeout=60) as r:
        return r.read()

def shrink(font):
    opt = subset.Options()
    opt.layout_features = ["*"]
    opt.name_IDs = ["*"]
    opt.name_languages = ["*"]
    opt.notdef_outline = True
    opt.hinting = False
    opt.glyph_names = False
    opt.legacy_kern = "GPOS" not in font   # старая таблица kern нужна только шрифтам без GPOS
    opt.drop_tables += ["DSIG"]
    s = subset.Subsetter(opt)
    s.populate(unicodes=UNICODES)
    s.subset(font)
    return font

def instance(data, family, style, weight):
    """Статичный экземпляр вариативного шрифта. Если в STAT нет нужного веса, имена выставляем вручную."""
    try:
        return instancer.instantiateVariableFont(TTFont(io.BytesIO(data)), {"wght": weight}, updateFontNames=True)
    except ValueError:
        f = instancer.instantiateVariableFont(TTFont(io.BytesIO(data)), {"wght": weight})
        names, ps = f["name"], f"{family.replace(' ', '')}-{style}"
        for rec in list(names.names):
            if rec.nameID in (1, 2, 3, 4, 6, 16, 17, 25): names.removeNames(nameID=rec.nameID)
        for nid, text in ((1, f"{family} {style}"), (2, "Regular"), (3, ps), (4, f"{family} {style}"), (6, ps), (16, family), (17, style)):
            names.setName(text, nid, 3, 1, 0x409)
            names.setName(text, nid, 1, 0, 0)
        f["OS/2"].usWeightClass = weight
        return f

def normalize_names(font):
    """У IBM Plex в имени 1 стоят сокращения («Medm», «SmBld») — приводим к «Семейство Начертание»."""
    n = font["name"]
    fam, sty = n.getDebugName(16), n.getDebugName(17)
    if fam and sty:
        for nid in (1, 4):
            for rec in list(n.names):
                if rec.nameID == nid: n.removeNames(nameID=nid)
            n.setName(f"{fam} {sty}", nid, 3, 1, 0x409)
            n.setName(f"{fam} {sty}", nid, 1, 0, 0)

def save(font, path):
    normalize_names(font)
    font.save(path)
    f = TTFont(path)
    n = f["name"]
    print(f"  {os.path.basename(path):34s} {os.path.getsize(path) // 1024:4d} КБ  "
          f"id1='{n.getDebugName(1)}' id2='{n.getDebugName(2)}' id16='{n.getDebugName(16)}' w={f['OS/2'].usWeightClass}")

def main():
    for folder, family, src, lic in FAMILIES:
        d = os.path.join(OUT, folder)
        os.makedirs(d, exist_ok=True)
        print(family)
        if "var" in src:
            data = get(src["var"])
            for name, w in WEIGHTS.items():
                save(shrink(instance(data, family, name, w)), os.path.join(d, f"{folder}-{name}.ttf"))
        else:
            for name, url in src.items():
                save(shrink(TTFont(io.BytesIO(get(url)))), os.path.join(d, f"{folder}-{name}.ttf"))
        with open(os.path.join(d, "OFL.txt"), "wb") as f:
            f.write(get(lic))

if __name__ == "__main__":
    main()
