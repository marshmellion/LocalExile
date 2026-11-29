# Builds the custom orbs' pictures from the game's own currency art (.dds files, 80 x 80): recoloured, with glow, so
# they sit beside the real orbs. The game's art is not ours to share, so the pictures are made on each player's own
# computer from their own client (the setup does it; without Python and Pillow the orbs keep their simple art).
#   make_orb_art.py --client <LocalExile folder>       reads the client there, puts the pictures into the content packs
#   make_orb_art.py <folder with the .dds> <out folder> [preview.png]
import sys, math, os, glob, re, base64, subprocess, tempfile, json
try:
    from PIL import Image, ImageFilter, ImageChops, ImageDraw, ImageEnhance
except ImportError:
    print("make_orb_art: Python's Pillow is missing (python -m pip install pillow); the orbs keep their simple art")
    sys.exit(3)
import colorsys

GAME_ART = ["Art/2DItems/Currency/CurrencyModValues.dds", "Art/2DItems/Currency/EldritchChaosOrb.dds",
            "Art/2DItems/Currency/CurrencyRerollSocketNumbers.dds", "Art/2DItems/Currency/CurrencyVaal.dds",
            "Art/2DItems/Currency/CurrencyGemQuality.dds", "Art/2DItems/Currency/AnnullOrb.dds",
            "Art/2DItems/Currency/CurrencyRerollRare.dds", "Art/2DItems/Currency/CurrencyImplicitMod.dds",
            "Art/2DItems/Currency/CurrencyUpgradeToRare.dds", "Art/2DItems/Currency/CurrencyImprint.dds",
            "Art/2DItems/Currency/CurrencyRerollMagic.dds", "Art/2DItems/Currency/AncientOrb.dds",
            "Art/2DItems/Currency/CurrencyMapQuality.dds", "Art/2DItems/Currency/SacredOrb.dds",
            "Art/2DItems/Currency/CurrencyAddModToRare.dds", "Art/2DItems/Currency/HarbingerOrb.dds",
            "Art/2DItems/Currency/VialTemperedFlesh.dds", "Art/2DItems/Currency/VialTemperedMind.dds",
            "Art/2DItems/Currency/CurrencyDuplicate.dds", "Art/2DItems/Currency/HellscapeMythicOrb.dds",
            "Art/2DItems/Currency/SurveyorsCompass.dds", "Art/2DItems/Currency/AtlasRadiusTier4.dds"]
# Content pack picture (its path's file name) -> the picture this script makes.
PACK_PICTURES = {"RadiantOrb.dds": "radiant_orb.png", "KrangleOrb.dds": "krangle_orb.png",
                 "LimitBreakOrb.dds": "limit_break_orb.png", "DefiledVaalOrb.dds": "defiled_vaal_orb.png",
                 "FlawlessPrism.dds": "flawless_prism.png", "PrefixTuningOrb.dds": "prefix_tuning_orb.png",
                 "SuffixTuningOrb.dds": "suffix_tuning_orb.png", "EntropyShard.dds": "entropy_shard.png",
                 "CullingOrb.dds": "culling_orb.png", "EnshrinementOrb.dds": "enshrinement_orb.png",
                 "TranspositionOrb.dds": "transposition_orb.png", "CrystallizationOrb.dds": "crystallization_orb.png",
                 "SculptorsChisel.dds": "sculptors_chisel.png", "CruciblesAsh.dds": "crucibles_ash.png",
                 "EldritchOverclock.dds": "eldritch_overclock.png",
                 "UsurpationOrb.dds": "usurpation_orb.png", "ConvergenceMote.dds": "convergence_mote.png",
                 "SeveranceTincture.dds": "severance_tincture.png", "TwinSoulOrb.dds": "twin_soul_orb.png",
                 "SymbiosisVial.dds": "symbiosis_vial.png", "VaalResonator.dds": "vaal_resonator.png",
                 "GemcuttersParable.dds": "gemcutters_parable.png", "ScribesChisel.dds": "scribes_chisel.png",
                 "HeresyCompass.dds": "heresy_compass.png", "CartographersPendulum.dds": "cartographers_pendulum.png",
                 "ForgedBlueprint.dds": "forged_blueprint.png", "AncestorInk.dds": "ancestor_ink.png"}

def export_from_client(root, paths, to):
    """The files as the client has them (before any patch), through LocalExile's content patcher."""
    project = os.path.join(root, "tools", "ContentPatch")
    for i in range(0, len(paths), 60):
        r = subprocess.run(["dotnet", "run", "--project", project, "-c", "Release", "--", "export", to] + paths[i:i + 60],
                           cwd=root, capture_output=True, text=True)
        if r.returncode != 0:
            raise SystemExit("make_orb_art: the content patcher could not read the client:\n" + r.stdout[-2000:] + r.stderr[-2000:])

client_mode = len(sys.argv) > 2 and sys.argv[1] == "--client"
if client_mode:
    root = os.path.abspath(sys.argv[2])
    src = tempfile.mkdtemp(prefix="orbart")
    export_from_client(root, GAME_ART, src)
    out = tempfile.mkdtemp(prefix="orbout")
else:
    src, out = sys.argv[1], sys.argv[2]

def load(name):
    hits = [f for f in glob.glob(os.path.join(src, "**", "*.dds"), recursive=True) if os.path.basename(f).lower() == name.lower() + ".dds"]
    return Image.open(hits[0] if hits else f"{src}/{name}.dds").convert("RGBA")

def tint(im, shadow, mid, high, keep=0.25):
    """Gradient map by brightness: dark -> shadow, middle -> mid, light -> high, mixed with a little of the original."""
    px = im.load(); w, h = im.size
    res = Image.new("RGBA", im.size)
    rp = res.load()
    def lerp(a, b, t): return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            l = (0.299 * r + 0.587 * g + 0.114 * b) / 255
            c = lerp(shadow, mid, l / 0.5) if l < 0.5 else lerp(mid, high, (l - 0.5) / 0.5)
            c = tuple(int(c[i] * (1 - keep) + (r, g, b)[i] * keep) for i in range(3))
            rp[x, y] = (*c, a)
    return res

def glow(im, colour, radius, strength):
    a = im.split()[3].filter(ImageFilter.GaussianBlur(radius))
    a = a.point(lambda v: min(255, int(v * strength)))
    g = Image.new("RGBA", im.size, (*colour, 0)); g.putalpha(a)
    return g

def rays(size, colour, count, inner, outer, width, blur):
    layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer); c = size / 2
    for i in range(count):
        ang = 2 * math.pi * i / count
        w = width * (1 if i % 2 == 0 else 0.6); o = outer * (1 if i % 2 == 0 else 0.8)
        pts = [(c + inner * math.cos(ang - w), c + inner * math.sin(ang - w)),
               (c + o * math.cos(ang), c + o * math.sin(ang)),
               (c + inner * math.cos(ang + w), c + inner * math.sin(ang + w))]
        d.polygon(pts, fill=(*colour, 200))
    return layer.filter(ImageFilter.GaussianBlur(blur))

def compose(base, layers_below, layers_above=()):
    canvas = Image.new("RGBA", base.size, (0, 0, 0, 0))
    for l in layers_below: canvas = Image.alpha_composite(canvas, l)
    canvas = Image.alpha_composite(canvas, base)
    for l in layers_above: canvas = Image.alpha_composite(canvas, l)
    return canvas

def shrink(im, scale):
    w, h = im.size; s = im.resize((int(w * scale), int(h * scale)), Image.LANCZOS)
    c = Image.new("RGBA", im.size, (0, 0, 0, 0)); c.paste(s, ((w - s.width) // 2, (h - s.height) // 2), s); return c

def highlight(im, colour, amount):
    """Screen a soft light from the upper left over the orb (the game's art is lit from there)."""
    w, h = im.size
    light = Image.new("L", im.size, 0); d = ImageDraw.Draw(light)
    d.ellipse((w * 0.12, h * 0.08, w * 0.62, h * 0.55), fill=int(255 * amount))
    light = light.filter(ImageFilter.GaussianBlur(w * 0.12))
    light = ImageChops.multiply(light, im.split()[3])
    layer = Image.new("RGBA", im.size, (*colour, 0)); layer.putalpha(light)
    return Image.alpha_composite(im, layer)

def premultiply(im):
    """The game's item art is premultiplied (colour already times alpha; the client draws colour + background x (1 - alpha)).
    Straight colour shows a soft glow as a solid disc, so every picture is written premultiplied."""
    r, g, b, a = im.split()
    return Image.merge("RGBA", [ImageChops.multiply(c, a) for c in (r, g, b)] + [a])

def as_game_draws(im, background):
    """A premultiplied picture over a background, as the client blends it."""
    bg = Image.new("RGBA", im.size, (*background, 255))
    inv = ImageChops.invert(im.split()[3])
    out = [ImageChops.add(c, ImageChops.multiply(bc, inv)) for c, bc in zip(im.split()[:3], bg.split()[:3])]
    return Image.merge("RGBA", out + [Image.new("L", im.size, 255)])

# Radiant Orb: the Divine Orb, sun-gold, rays behind it.
b = shrink(load("currencymodvalues"), 0.86)
b = tint(b, (40, 14, 0), (215, 125, 20), (255, 240, 185), keep=0.3)
b = ImageEnhance.Contrast(b).enhance(1.35)
b = highlight(b, (255, 250, 220), 0.3)
radiant = compose(b, [rays(80, (255, 185, 50), 16, 20, 40, 0.13, 1.0), glow(b, (255, 170, 60), 5, 1.3)])
radiant = premultiply(radiant)
radiant.save(f"{out}/radiant_orb.png")

# Krangle Orb: the Eldritch Chaos Orb in blood red, crimson mist around it.
b = shrink(load("eldritchchaosorb"), 0.9)
b = tint(b, (25, 0, 4), (170, 18, 28), (255, 170, 150), keep=0.12)
b = ImageEnhance.Contrast(b).enhance(1.2)
b = highlight(b, (255, 200, 190), 0.25)
krangle = compose(b, [glow(b, (150, 0, 20), 6, 1.5), glow(b, (255, 40, 40), 2.5, 0.6)])
krangle = premultiply(krangle)
krangle.save(f"{out}/krangle_orb.png")

# Limit Break Orb: the Jeweller's Orb, molten gold with a fiery edge.
b = shrink(load("currencyrerollsocketnumbers"), 0.92)
b = tint(b, (30, 6, 0), (200, 80, 10), (255, 225, 130), keep=0.3)
b = ImageEnhance.Contrast(b).enhance(1.5)
b = highlight(b, (255, 245, 200), 0.25)
limit = compose(b, [glow(b, (255, 80, 0), 5, 1.4)])
limit = premultiply(limit)
limit.save(f"{out}/limit_break_orb.png")

# Defiled Vaal Orb: the Vaal Orb, darkened to purple with a sickly green aura.
b = shrink(load("currencyvaal"), 0.9)
b = tint(b, (12, 0, 18), (95, 30, 120), (190, 255, 170), keep=0.15)
b = ImageEnhance.Contrast(b).enhance(1.2)
defiled = compose(b, [glow(b, (60, 200, 70), 5, 1.3), glow(b, (90, 20, 120), 2.5, 0.8)])
defiled = premultiply(defiled)
defiled.save(f"{out}/defiled_vaal_orb.png")

def first(*names):
    """The first of these pictures the folder has (a client export may lack one: the orb is then drawn from another)."""
    for name in names:
        try: return load(name)
        except (FileNotFoundError, OSError): pass
    raise SystemExit("make_orb_art: none of " + ", ".join(names) + " found")

# Flawless Prism: the Gemcutter's Prism in white gold, a rainbow halo around it.
b = shrink(first("currencygemquality", "currencyrerollsocketnumbers"), 0.9)
b = tint(b, (30, 24, 40), (215, 200, 170), (255, 255, 245), keep=0.35)
b = ImageEnhance.Contrast(b).enhance(1.3)
b = highlight(b, (255, 255, 255), 0.35)
flawless = compose(b, [glow(b, (120, 90, 255), 7, 1.1), glow(b, (60, 220, 255), 4.5, 0.9), glow(b, (255, 230, 120), 2.5, 0.9)])
flawless = premultiply(flawless); flawless.save(f"{out}/flawless_prism.png")

# Prefix Tuning Orb: the Blessed Orb in deep sapphire. (No game picture is used for more than two of these orbs.)
b = shrink(first("currencyimplicitmod", "currencymodvalues"), 0.88)
b = tint(b, (0, 6, 40), (30, 90, 220), (190, 235, 255), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.3)
b = highlight(b, (220, 240, 255), 0.3)
prefix = compose(b, [glow(b, (40, 110, 255), 5, 1.4)])
prefix = premultiply(prefix); prefix.save(f"{out}/prefix_tuning_orb.png")

# Suffix Tuning Orb: the Regal Orb in emerald.
b = shrink(first("currencyupgradetorare", "currencymodvalues"), 0.88)
b = tint(b, (0, 26, 8), (25, 170, 70), (200, 255, 200), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.3)
b = highlight(b, (225, 255, 225), 0.3)
suffix = compose(b, [glow(b, (40, 230, 90), 5, 1.4)])
suffix = premultiply(suffix); suffix.save(f"{out}/suffix_tuning_orb.png")

# Shard of Entropy: the Chaos Orb drained to ash with a violet flicker.
b = shrink(first("currencyrerollrare", "currencyvaal"), 0.9)
b = tint(b, (8, 6, 12), (110, 100, 125), (235, 215, 255), keep=0.1)
b = ImageEnhance.Contrast(b).enhance(1.45)
entropy = compose(b, [glow(b, (150, 60, 255), 6, 1.3), glow(b, (255, 60, 160), 2.5, 0.6)])
entropy = premultiply(entropy); entropy.save(f"{out}/entropy_shard.png")

# Orb of Culling: the Orb of Annulment in bone white with a blood-red edge.
b = shrink(first("annullorb", "currencyvaal"), 0.9)
b = tint(b, (40, 0, 0), (200, 185, 170), (255, 250, 240), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.3)
b = highlight(b, (255, 255, 255), 0.25)
culling = compose(b, [glow(b, (220, 10, 20), 5.5, 1.5)])
culling = premultiply(culling); culling.save(f"{out}/culling_orb.png")

# Orb of Enshrinement: the Eternal Orb in pale cyan, rays of white light behind it.
b = shrink(first("currencyimprint", "currencymodvalues"), 0.84)
b = tint(b, (0, 20, 36), (90, 200, 225), (245, 255, 255), keep=0.25)
b = ImageEnhance.Contrast(b).enhance(1.3)
b = highlight(b, (255, 255, 255), 0.35)
enshrine = compose(b, [rays(80, (190, 245, 255), 12, 18, 40, 0.11, 1.2), glow(b, (120, 230, 255), 5, 1.3)])
enshrine = premultiply(enshrine); enshrine.save(f"{out}/enshrinement_orb.png")

# Orb of Transposition: the Orb of Alteration in teal with a magenta edge.
b = shrink(first("currencyrerollmagic", "currencyrerollrare"), 0.9)
b = tint(b, (0, 24, 30), (20, 190, 190), (220, 255, 250), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.3)
transposition = compose(b, [glow(b, (255, 40, 200), 5.5, 1.3), glow(b, (40, 240, 230), 2.5, 0.8)])
transposition = premultiply(transposition); transposition.save(f"{out}/transposition_orb.png")

# Orb of Crystallization: the Ancient Orb as clear ice.
b = shrink(first("ancientorb", "currencyaddmodtorare"), 0.9)
b = tint(b, (10, 30, 60), (150, 205, 240), (255, 255, 255), keep=0.15)
b = ImageEnhance.Contrast(b).enhance(1.35)
b = highlight(b, (255, 255, 255), 0.4)
crystal = compose(b, [glow(b, (150, 220, 255), 6, 1.3), glow(b, (255, 255, 255), 2, 0.7)])
crystal = premultiply(crystal); crystal.save(f"{out}/crystallization_orb.png")

# Sculptor's Chisel of Delirium: the Cartographer's Chisel in Delirium's silver mist.
b = shrink(first("currencymapquality", "currencyrerollsocketnumbers"), 0.9)
b = tint(b, (20, 20, 26), (170, 172, 185), (255, 255, 255), keep=0.1)
b = ImageEnhance.Contrast(b).enhance(1.3)
sculptor = compose(b, [glow(b, (235, 235, 255), 7, 1.4), glow(b, (120, 120, 150), 3, 0.8)])
sculptor = premultiply(sculptor); sculptor.save(f"{out}/sculptors_chisel.png")

# Crucible's Ash: the Sacred Orb as embers under ash.
b = shrink(first("sacredorb", "currencymodvalues"), 0.88)
b = tint(b, (18, 14, 12), (120, 70, 45), (255, 170, 60), keep=0.1)
b = ImageEnhance.Contrast(b).enhance(1.4)
ash = compose(b, [glow(b, (255, 90, 10), 5.5, 1.4), glow(b, (255, 210, 90), 2, 0.6)])
ash = premultiply(ash); ash.save(f"{out}/crucibles_ash.png")

# Eldritch Overclock: the Eldritch Chaos Orb overdriven in electric blue and white.
b = shrink(load("eldritchchaosorb"), 0.86)
b = tint(b, (4, 0, 40), (60, 90, 255), (240, 250, 255), keep=0.15)
b = ImageEnhance.Contrast(b).enhance(1.45)
b = highlight(b, (255, 255, 255), 0.3)
overclock = compose(b, [rays(80, (120, 160, 255), 14, 16, 40, 0.1, 1.2), glow(b, (255, 60, 60), 6, 1.1), glow(b, (90, 140, 255), 3, 1.0)])
overclock = premultiply(overclock); overclock.save(f"{out}/eldritch_overclock.png")

def sized(im):
    """A smaller game picture (the vials are 64 wide) brought to the orbs' size."""
    full = load("currencymodvalues").size
    return im if im.size == full else im.resize(full, Image.LANCZOS)

# Orb of Usurpation: the Exalted Orb in black iron with a crimson edge.
b = shrink(first("currencyaddmodtorare", "currencymodvalues"), 0.88)
b = tint(b, (6, 4, 8), (70, 60, 75), (255, 190, 190), keep=0.1)
b = ImageEnhance.Contrast(b).enhance(1.45)
usurp = compose(b, [glow(b, (200, 0, 30), 6, 1.6), glow(b, (255, 120, 60), 2, 0.5)])
usurp = premultiply(usurp); usurp.save(f"{out}/usurpation_orb.png")

# Mote of Convergence: the Harbinger's Orb as a point of white gold light.
b = shrink(first("harbingerorb", "currencymodvalues"), 0.8)
b = tint(b, (50, 30, 0), (250, 205, 90), (255, 255, 240), keep=0.15)
b = ImageEnhance.Contrast(b).enhance(1.3)
b = highlight(b, (255, 255, 255), 0.4)
mote = compose(b, [rays(80, (255, 235, 170), 10, 20, 40, 0.1, 1.2), glow(b, (255, 220, 120), 6, 1.4)])
mote = premultiply(mote); mote.save(f"{out}/convergence_mote.png")

# Tincture of Severance: a Vial split between violet and gold.
b = shrink(sized(first("vialtemperedflesh", "currencyvaal")), 0.9)
b = tint(b, (20, 0, 40), (150, 70, 220), (255, 225, 150), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.3)
tincture = compose(b, [glow(b, (255, 200, 80), 5.5, 1.2), glow(b, (160, 60, 255), 2.5, 0.9)])
tincture = premultiply(tincture); tincture.save(f"{out}/severance_tincture.png")

# Orb of the Twin-Soul: the Mirror of Kalandra in violet and rose.
b = shrink(first("currencyduplicate", "currencymodvalues"), 0.86)
b = tint(b, (20, 0, 36), (170, 90, 230), (255, 225, 245), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.3)
b = highlight(b, (255, 255, 255), 0.3)
twin = compose(b, [rays(80, (255, 170, 230), 12, 18, 40, 0.1, 1.1), glow(b, (255, 90, 190), 6, 1.2), glow(b, (140, 90, 255), 3, 1.0)])
twin = premultiply(twin); twin.save(f"{out}/twin_soul_orb.png")

# Vial of Symbiosis: a Vial in living green with a warm core.
b = shrink(sized(first("vialtemperedmind", "currencyvaal")), 0.9)
b = tint(b, (0, 26, 14), (40, 190, 110), (240, 255, 200), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.3)
vial = compose(b, [glow(b, (60, 255, 140), 5.5, 1.3), glow(b, (255, 240, 120), 2, 0.6)])
vial = premultiply(vial); vial.save(f"{out}/symbiosis_vial.png")

# Vaal Resonator: the Tainted Mythic Orb in Vaal red and old gold.
b = shrink(first("hellscapemythicorb", "currencyvaal"), 0.9)
b = tint(b, (30, 0, 0), (190, 30, 20), (255, 215, 120), keep=0.15)
b = ImageEnhance.Contrast(b).enhance(1.35)
resonator = compose(b, [glow(b, (255, 180, 40), 6, 1.2), glow(b, (255, 20, 20), 2.5, 0.9)])
resonator = premultiply(resonator); resonator.save(f"{out}/vaal_resonator.png")

# Gemcutter's Parable: the Gemcutter's Prism in corrupted crimson with a teal heart.
b = shrink(first("currencygemquality", "currencyvaal"), 0.9)
b = tint(b, (30, 0, 6), (200, 20, 50), (255, 220, 200), keep=0.15)
b = ImageEnhance.Contrast(b).enhance(1.4)
b = highlight(b, (255, 240, 230), 0.3)
parable = compose(b, [rays(80, (255, 90, 110), 12, 18, 40, 0.1, 1.1), glow(b, (40, 230, 220), 6.5, 1.0), glow(b, (255, 30, 60), 3, 1.1)])
parable = premultiply(parable); parable.save(f"{out}/gemcutters_parable.png")

# Scribe's Chisel: the Cartographer's Chisel in old gold with an ink-blue glow.
b = shrink(first("currencymapquality", "currencyrerollsocketnumbers"), 0.9)
b = tint(b, (30, 16, 0), (215, 160, 50), (255, 245, 200), keep=0.15)
b = ImageEnhance.Contrast(b).enhance(1.35)
scribe = compose(b, [glow(b, (30, 60, 220), 6.5, 1.5), glow(b, (255, 210, 90), 2, 0.7)])
scribe = premultiply(scribe); scribe.save(f"{out}/scribes_chisel.png")

# Cartographer's Compass of Heresy: the Surveyor's Compass in heretic violet with a blood-red needle glow.
b = shrink(first("surveyorscompass", "currencymodvalues"), 0.9)
b = tint(b, (16, 0, 30), (130, 50, 190), (255, 210, 255), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.35)
compass = compose(b, [glow(b, (230, 20, 60), 6, 1.3), glow(b, (170, 90, 255), 2.5, 0.9)])
compass = premultiply(compass); compass.save(f"{out}/heresy_compass.png")

# Cartographer's Pendulum: the Awakened Sextant in brass with a pale blue swing of light.
b = shrink(first("atlasradiustier4", "currencymodvalues"), 0.9)
b = tint(b, (26, 14, 0), (200, 150, 60), (255, 250, 215), keep=0.2)
b = ImageEnhance.Contrast(b).enhance(1.3)
b = highlight(b, (255, 255, 255), 0.3)
pendulum = compose(b, [glow(b, (120, 190, 255), 6.5, 1.3), glow(b, (255, 215, 110), 2.5, 0.8)])
pendulum = premultiply(pendulum); pendulum.save(f"{out}/cartographers_pendulum.png")

# Blueprint of the Forged: the Exalted Orb in blued steel with a forge's orange glow.
b = shrink(first("currencyaddmodtorare", "currencymodvalues"), 0.88)
b = tint(b, (4, 10, 26), (60, 110, 190), (220, 240, 255), keep=0.15)
b = ImageEnhance.Contrast(b).enhance(1.4)
b = highlight(b, (255, 255, 255), 0.25)
blueprint = compose(b, [glow(b, (255, 120, 20), 6.5, 1.4), glow(b, (90, 160, 255), 2.5, 0.8)])
blueprint = premultiply(blueprint); blueprint.save(f"{out}/forged_blueprint.png")

# Ink of the Ancestors: the Eternal Orb as black ink with a jade sheen.
b = shrink(first("currencyimprint", "currencymodvalues"), 0.86)
b = tint(b, (2, 4, 4), (20, 60, 50), (150, 255, 210), keep=0.1)
b = ImageEnhance.Contrast(b).enhance(1.5)
ink = compose(b, [glow(b, (40, 230, 160), 6, 1.4), glow(b, (255, 255, 255), 1.5, 0.4)])
ink = premultiply(ink); ink.save(f"{out}/ancestor_ink.png")

# As the game draws them, on the inventory's dark blue and on a light background.
sheet = Image.new("RGBA", (27 * 88, 176), (24, 21, 19, 255))
for i, im in enumerate([radiant, krangle, limit, defiled, flawless, prefix, suffix, entropy, culling, enshrine, transposition, crystal, sculptor, ash, overclock,\
                        usurp, mote, tincture, twin, vial, resonator, parable, scribe, compass, pendulum, blueprint, ink]):
    sheet.paste(as_game_draws(im, (14, 16, 38)), (i * 88 + 4, 4))
    sheet.paste(as_game_draws(im, (90, 85, 70)), (i * 88 + 4, 92))
if not client_mode:
    sheet.save(sys.argv[3] if len(sys.argv) > 3 else f"{out}/orb_art_preview.png")
else:
    # Into the content packs (imageBase64 of each orb's .dds entry); the next start puts them into the game.
    content = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "content")
    changed = 0
    for pack in glob.glob(os.path.join(content, "*.json")):
        text = open(pack, encoding="utf-8").read()
        def swap(m):
            global changed
            name = m.group(1).split("/")[-1]
            if name not in PACK_PICTURES: return m.group(0)
            changed += 1
            data = base64.b64encode(open(os.path.join(out, PACK_PICTURES[name]), "rb").read()).decode()
            return m.group(0).replace(m.group(2), data)
        new = re.sub(r'"path":\s*"([^"]+)",\s*"imageBase64":\s*"([^"]+)"', swap, text)
        if new != text: open(pack, "w", encoding="utf-8", newline="").write(new)
    print(f"make_orb_art: {changed} orb picture(s) made from your client's art")
