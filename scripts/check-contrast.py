import re, sys, pathlib

css = pathlib.Path("src/Katas.Web/wwwroot/css/site.css").read_text()

def block(sel):
    m = re.search(re.escape(sel) + r"\s*\{(.*?)\n\}", css, re.S)
    return dict(re.findall(r"--([a-z0-9-]+):\s*([^;]+);", m.group(1)))

dark = block(":root")
light = {**dark, **block(':root[data-theme="light"]')}

def rgb(v, pal, depth=0):
    v = v.strip()
    if v.startswith("var("):
        return rgb(pal[v[6:-1]], pal, depth + 1)
    if v.startswith("rgba"):
        n = [float(x) for x in re.findall(r"[\d.]+", v)]
        return n[0], n[1], n[2], n[3]
    v = v.lstrip("#")
    if len(v) == 3: v = "".join(c * 2 for c in v)
    return int(v[0:2], 16), int(v[2:4], 16), int(v[4:6], 16), 1.0

def over(fg, bg):
    """Composite a translucent colour over an opaque one."""
    r, g, b, a = fg
    br, bg_, bb, _ = bg
    return (r * a + br * (1 - a), g * a + bg_ * (1 - a), b * a + bb * (1 - a), 1.0)

def lum(c):
    def ch(x):
        x /= 255
        return x / 12.92 if x <= 0.03928 else ((x + 0.055) / 1.055) ** 2.4
    return 0.2126 * ch(c[0]) + 0.7152 * ch(c[1]) + 0.0722 * ch(c[2])

def ratio(f, b):
    l1, l2 = sorted((lum(f), lum(b)), reverse=True)
    return (l1 + 0.05) / (l2 + 0.05)

# (label, foreground token, background token, minimum required)
PAIRS = [
    ("body text",              "fg",        "bg",        4.5),
    ("body text on elevated",  "fg",        "bg-elev",   4.5),
    ("body text on elev-2",    "fg",        "bg-elev-2", 4.5),
    ("muted text",             "fg-dim",    "bg",        4.5),
    ("muted on elevated",      "fg-dim",    "bg-elev",   4.5),
    ("muted on elev-2",        "fg-dim",    "bg-elev-2", 4.5),
    ("links / accent",         "accent",    "bg",        4.5),
    ("accent on elevated",     "accent",    "bg-elev",   4.5),
    ("accent-2",               "accent-2",  "bg",        4.5),
    ("success text",           "junior",    "bg",        4.5),
    ("warning text",           "mid",       "bg",        4.5),
    ("danger text",            "senior",    "bg",        4.5),
    ("success on elevated",    "junior",    "bg-elev",   4.5),
    ("warning on elevated",    "mid",       "bg-elev",   4.5),
    ("danger on elevated",     "senior",    "bg-elev",   4.5),
    ("text on accent button",  "on-accent", "accent",    4.5),
    ("code text",              "fg",        "code-bg",   4.5),
    ("syntax: comment",        "sx-comment","code-bg",   4.5),
    ("syntax: punctuation",    "sx-punct",  "code-bg",   4.5),
    ("syntax: number",         "sx-number", "code-bg",   4.5),
    ("syntax: string",         "sx-string", "code-bg",   4.5),
    ("syntax: keyword",        "sx-keyword","code-bg",   4.5),
    ("syntax: function",       "sx-func",   "code-bg",   4.5),
    ("syntax: variable",       "sx-var",    "code-bg",   4.5),
    ("run output",             "output-fg", "output-bg", 4.5),
    ("control border (3:1)",   "border-strong", "bg",     3.0),
    ("control border on elev", "border-strong", "bg-elev", 3.0),
]
# Tinted backgrounds are translucent: composite them first.
TINTED = [
    ("accent on accent tint",  "accent",   "tint-accent",   "bg-elev", 4.5),
    ("success on ok tint",     "junior",   "tint-ok",       "bg-elev", 4.5),
    ("warning on warn tint",   "mid",      "tint-warn",     "bg-elev", 4.5),
    ("danger on bad tint",     "senior",   "tint-bad",      "bg-elev", 4.5),
    ("body on accent tint",    "fg",       "tint-accent",   "bg-elev", 4.5),
]

fails = 0
for name, pal in (("DARK", dark), ("LIGHT", light)):
    print(f"\n===== {name} =====")
    print(f"{'pair':30} {'ratio':>7}  {'min':>4}  verdict")
    for label, f, b, req in PAIRS:
        r = ratio(rgb(pal[f], pal), rgb(pal[b], pal))
        ok = r >= req
        fails += 0 if ok else 1
        print(f"{label:30} {r:6.2f}:1  {req:4.1f}  {'ok' if ok else '**FAIL**'}")
    for label, f, tint, base, req in TINTED:
        bgc = over(rgb(pal[tint], pal), rgb(pal[base], pal))
        r = ratio(rgb(pal[f], pal), bgc)
        ok = r >= req
        fails += 0 if ok else 1
        print(f"{label:30} {r:6.2f}:1  {req:4.1f}  {'ok' if ok else '**FAIL**'}")
print(f"\n{fails} failing pair(s)")
sys.exit(1 if fails else 0)
