"""Tests of glance-cli.exe, the command line and MCP server. No window is involved, so no hidden desktop is needed;
every process is started without a console window.

  python tools/test_cli.py <dist\\Glance> <samples_dir> <out_dir>

<samples_dir> is what tools/make_samples.py writes, plus rounded-cube.step and "Cube 10x10.igs" for STEP and IGES.
Pictures land in <out_dir>\\pics for a person to look at; the numbers are checked against the samples' known sizes.
"""
import json
import math
import os
import shutil
import subprocess
import sys
import time

NO_WINDOW = 0x08000000
results = []


def check(name, ok, detail=""):
    results.append((name, bool(ok)))
    print("%s  %s  %s" % ("PASS" if ok else "FAIL", name, detail if not ok or detail else ""))
    sys.stdout.flush()


def near(a, b, tol):
    return a is not None and b is not None and abs(a - b) <= tol


class Cli:
    def __init__(self, dist, out):
        self.exe = os.path.join(dist, "glance-cli.exe")
        self.data = os.path.join(out, "data")
        os.makedirs(self.data, exist_ok=True)
        self.env = dict(os.environ, GLANCE_DATA_DIR=self.data)

    def run(self, *args, timeout=600, env=None):
        """Runs one command; returns (exit code, parsed JSON or None, milliseconds, raw stdout)."""
        t = time.perf_counter()
        r = subprocess.run([self.exe] + [str(a) for a in args], capture_output=True, timeout=timeout,
                           env=dict(self.env, **(env or {})), creationflags=NO_WINDOW)
        ms = (time.perf_counter() - t) * 1000
        try:
            doc = json.loads(r.stdout.decode("utf-8"))
        except ValueError:
            doc = None
        return r.returncode, doc, ms, r.stdout


def sizes(doc):
    s = doc["size_mm"]
    return s["x"], s["y"], s["z"]


def test_facts(cli, samples, scratch):
    S = lambda n: os.path.join(samples, n)

    # ── The plate: 80 x 50 x 10 mm, a 12 mm hole at (20, 25) and an 8 mm hole at (60, 25), both through, 10 deep. ──
    code, d, ms, raw = cli.run("facts", S("plate-holes.stl"), "--material", "aluminum")
    check("facts plate: exit 0 and ok", code == 0 and d and d["ok"], raw[:300])
    check("facts plate: STL, assumed millimeters", d["format"] == "STL" and d["units"]["file_unit"] == "mm" and d["units"]["source"] == "assumed")
    check("facts plate: size 80 x 50 x 10", all(near(a, b, 1e-3) for a, b in zip(sizes(d), (80, 50, 10))), sizes(d))
    st = d["stock_mm"]
    check("facts plate: stock 80 x 50 x 10, not turned", near(st["length"], 80, 1e-3) and near(st["width"], 50, 1e-3) and near(st["thickness"], 10, 1e-3) and not st["turned"], st)
    check("facts plate: watertight, no open edges", d["watertight"] is True and d["open_edges"] == 0)
    exact = 80 * 50 * 10 - math.pi * (36 + 16) * 10            # true cylinders; the mesh's are 96-sided
    check("facts plate: volume within 0.05 % of the true part", near(d["volume_mm3"], exact, exact * 5e-4), d["volume_mm3"])
    check("facts plate: weight in aluminum", d["weight"]["material"] == "aluminum" and near(d["weight"]["grams"], d["volume_mm3"] / 1000 * 2.7, 0.01), d["weight"])
    h = d["holes"]
    check("facts plate: two holes, two sizes", h["known"] and h["count"] == 2 and len(h["groups"]) == 2, h.get("count"))
    g = sorted(h["groups"], key=lambda g: g["diameter_mm"])
    check("facts plate: 8 mm and 12 mm", near(g[0]["diameter_mm"], 8, 0.01) and near(g[1]["diameter_mm"], 12, 0.01), [x["diameter_mm"] for x in g])
    check("facts plate: both 10 mm deep", all(near(x["depth_mm"], 10, 0.01) for x in g))
    h8, h12 = g[0]["holes"][0], g[1]["holes"][0]
    check("facts plate: 8 mm hole at (60, 25, 5), along Z", all(near(a, b, 0.01) for a, b in zip(h8["center_mm"], (60, 25, 5))) and h8["axis"] == [0, 0, 1], h8)
    check("facts plate: 12 mm hole at (20, 25, 5), along Z", all(near(a, b, 0.01) for a, b in zip(h12["center_mm"], (20, 25, 5))) and h12["axis"] == [0, 0, 1], h12)
    check("facts plate: hole ends at z 0 and 10", sorted(e[2] for e in h12["ends_mm"]) == [0, 10], h12["ends_mm"])
    check("facts plate: no notes", d["notes"] == [], d["notes"])
    print("    facts plate-holes.stl: %.0f ms" % ms)

    code, d, _, _ = cli.run("facts", S("plate-holes.stl"), "--density", "1")
    check("facts --density 1: grams = cm3", code == 0 and d["weight"]["material"] == "custom" and near(d["weight"]["grams"], d["volume_mm3"] / 1000, 0.01))
    code, d, _, _ = cli.run("facts", S("plate-holes.stl"))
    check("facts without a material: a weight for every material", code == 0 and len(d["weight_by_material_g"]) == 12 and near(d["weight_by_material_g"]["steel"], d["volume_mm3"] / 1000 * 7.85, 0.01))

    # ── Units ──
    code, d, _, _ = cli.run("facts", S("plate-inch-declared.stl"))
    check("units: declared inches", d["units"]["source"] == "stated" and d["units"]["file_unit"] == "in" and near(sizes(d)[0], 80, 1e-3)
          and near(d["size_in_file_unit"]["x"], 80 / 25.4, 1e-4), d["units"])
    code, d, _, _ = cli.run("facts", S("plate-inch-undeclared.stl"))
    check("units: assumed inches for a 3.15-unit part", d["units"]["source"] == "assumed" and d["units"]["file_unit"] == "in" and near(sizes(d)[0], 80, 1e-3), d["units"])
    code, d, _, _ = cli.run("facts", S("plate-inch-undeclared.stl"), "--units", "mm")
    check("units: --units mm overrides", d["units"]["source"] == "command_line" and near(sizes(d)[0], 80 / 25.4, 1e-3), (d["units"], sizes(d)))
    code, d, _, _ = cli.run("facts", S("plate-fraction.stl"))
    g = sorted(d["holes"]["groups"], key=lambda g: g["diameter_mm"])
    check("units: plate in sixteenths, 5 x 3 1/8 x 5/8 in", all(near(a, b, 1e-3) for a, b in zip(sizes(d), (127, 79.375, 15.875))), sizes(d))
    check("units: its holes 1/2 and 3/4 in", near(g[0]["diameter_mm"], 12.7, 0.01) and near(g[1]["diameter_mm"], 19.05, 0.01), [x["diameter_mm"] for x in g])
    code, d, _, _ = cli.run("facts", S("block-inch.3mf"))
    check("units: 3MF states inches", d["format"] == "3MF" and d["units"]["source"] == "stated" and all(near(a, b, 1e-3) for a, b in zip(sizes(d), (50.8, 25.4, 12.7))), sizes(d))
    code, d, _, _ = cli.run("facts", S("blocks.glb"))
    check("units: glTF meters by the standard, Y up", d["units"]["source"] == "standard" and d["up_axis"] == "Y", d["units"])

    # ── Every format ──
    for name, size in [("rounded-cube.step", (10, 10, 10)), ("Cube 10x10.igs", (10, 10, 10)), ("box-binary.ply", (60, 40, 20)),
                       ("box-ascii.ply", (30, 20, 10)), ("assembly.3mf", (40, 50, 35)), ("two-blocks.gltf", (110, 20, 30)), ("knot.stl", None), ("vase.obj", None)]:
        code, d, ms, raw = cli.run("facts", S(name))
        ok = code == 0 and d and d["ok"] and (size is None or all(near(a, b, 1e-2) for a, b in zip(sizes(d), size)))
        check("format: %s" % name, ok, raw[:300] if not ok else "%.0f ms" % ms)
    code, d, _, _ = cli.run("facts", S("rounded-cube.step"))
    check("STEP: stated millimeters, watertight", d["format"] == "STEP" and d["units"]["source"] == "stated" and d["watertight"])
    code, d, _, _ = cli.run("facts", S("bracket-ascii.stl"))
    check("not watertight: no volume, no weight, a note", d["watertight"] is False and d["volume_mm3"] is None and "weight_by_material_g" not in d and d["notes"], d["notes"])
    code, d, _, _ = cli.run("facts", S("vase.obj"))
    check("OBJ stands on Y", d["up_axis"] == "Y")

    # ── Problems ──
    empty, broken, text = (os.path.join(scratch, n) for n in ("empty.stl", "broken.step", "notes.txt"))
    open(empty, "wb").close()
    open(broken, "wb").write(b"ISO-10303-21;\nHEADER;\nthis is not a model\n")
    open(text, "w").write("hello")
    code, d, _, _ = cli.run("facts", os.path.join(scratch, "missing.stl"))
    check("missing file: exit 3, not_found", code == 3 and d["ok"] is False and d["error"]["code"] == "not_found", d)
    code, d, _, _ = cli.run("facts", empty)
    check("empty file: exit 3, unreadable", code == 3 and d["error"]["code"] == "unreadable", d)
    code, d, _, _ = cli.run("facts", broken)
    check("broken STEP: exit 3, unreadable", code == 3 and d["error"]["code"] == "unreadable", d)
    code, d, _, _ = cli.run("facts", text)
    check("unsupported kind: exit 3, unsupported_format", code == 3 and d["error"]["code"] == "unsupported_format", d)
    code, d, _, _ = cli.run("facts", S("knot-large.stl"), "--max-mb", "10")
    check("oversized: exit 4, too_large", code == 4 and d["error"]["code"] == "too_large", d)
    garbage = os.path.join(scratch, "garbage.stl")
    open(garbage, "wb").write(bytes((i * 37 + 11) % 256 for i in range(400)))
    code, d, _, _ = cli.run("facts", garbage)
    check("random bytes as STL: answered, with a warning", d is not None and (code == 3 or any("damaged" in n for n in d.get("notes", []))), d)
    misbehave = os.path.join(scratch, "misbehave.stl")
    shutil.copy(S("plate-holes.stl"), misbehave)
    code, d, ms, _ = cli.run("facts", misbehave, "--timeout", "1", env={"GLANCE_TEST_CLI": "hang"})
    check("time limit: exit 5, timeout, within a few seconds", code == 5 and d["error"]["code"] == "timeout" and ms < 8000, (code, d, ms))
    code, d, ms, _ = cli.run("facts", misbehave, S("plate-holes.stl"), "--timeout", "1", env={"GLANCE_TEST_CLI": "hang"})
    check("batch: a hanging file times out, the next one still answers", code == 6 and d["results"][0]["error"]["code"] == "timeout" and d["results"][1]["ok"], d)
    code, d, ms, _ = cli.run("facts", misbehave, S("plate-holes.stl"), env={"GLANCE_TEST_CLI": "crash"})
    check("batch: a crashing reader is a result, not the end", code == 6 and d["results"][0]["error"]["code"] in ("crashed", "out_of_memory") and d["results"][1]["ok"], d)
    code, d, ms, _ = cli.run("facts", misbehave, S("plate-holes.stl"), "--max-memory-mb", "512", env={"GLANCE_TEST_CLI": "memory"})
    check("batch: a reader that eats memory is stopped at the limit", code == 6 and d["results"][0]["error"]["code"] in ("out_of_memory", "crashed") and d["results"][1]["ok"], d)
    print("    memory hog stopped after %.0f ms" % ms)
    code, d, _, raw = cli.run("facts", S("plate-holes.stl"), "--material", "cheese", "--compact")
    check("usage error with --compact: one line", code == 2 and raw.strip().count(b"\n") == 0, raw)
    code, d, _, raw = cli.run("picture", S("plate-holes.stl"), "--view", "top", "--out", os.path.join(scratch, "one.png"), "--compact")
    check("picture JSON names each key once", raw.count(b'"view"') == 1, raw[:400])
    for args, what in [(["facts", S("plate-holes.stl"), "--bogus", "1"], "unknown option"), (["facts", S("plate-holes.stl"), "--material", "cheese"], "unknown material"),
                       (["frobnicate"], "unknown command"), (["facts"], "no file"), (["facts", S("plate-holes.stl"), "--units", "furlong"], "bad unit")]:
        code, d, _, _ = cli.run(*args)
        check("usage error, %s: exit 2 with a hint" % what, code == 2 and d["error"]["code"] == "usage", d)

    # ── Several files and a folder ──
    code, d, ms, _ = cli.run("facts", samples)
    n = len([f for f in os.listdir(samples) if os.path.splitext(f)[1].lower() in (".stl", ".obj", ".3mf", ".ply", ".glb", ".gltf", ".step", ".stp", ".iges", ".igs")])
    check("folder: every model, none failed", code == 0 and d["count"] == n and d["failed"] == 0 and len(d["results"]) == n, (code, d and d.get("count"), d and d.get("failed")))
    print("    facts on a folder of %d models: %.0f ms" % (n, ms))
    code, d, _, _ = cli.run("facts", S("plate-holes.stl"), os.path.join(scratch, "missing.stl"), "--material", "steel")
    check("several files, one missing: exit 6, one result each", code == 6 and d["count"] == 2 and d["failed"] == 1
          and d["results"][0]["ok"] and d["results"][0]["weight"]["material"] == "steel" and d["results"][1]["error"]["code"] == "not_found", d)


def opaque_box(img):
    """The box around everything drawn (alpha above a quarter), as (x0, y0, x1, y1)."""
    return img.getchannel("A").point(lambda a: 255 if a > 64 else 0).getbbox()


def amber(img):
    return sum(1 for r, g, b, *a in img.getdata() if r > 200 and 140 < g < 220 and b < 90 and (not a or a[0] > 200))


def test_pictures(cli, samples, out):
    from PIL import Image
    S = lambda n: os.path.join(samples, n)
    pics = os.path.join(out, "pics")
    os.makedirs(pics, exist_ok=True)
    P = lambda n: os.path.join(pics, n)

    # ── The plate from the front and the top, transparent ──
    code, d, ms, raw = cli.run("picture", S("plate-holes.stl"), "--view", "front,top", "--size", "800x600", "--out", P("plate.png"))
    check("picture: exit 0, two pictures", code == 0 and d["ok"] and len(d["pictures"]) == 2, raw[:300])
    front, top = d["pictures"]
    check("picture: front view names its axes", front["view"] == "front" and front["right"] == "+X" and front["up"] == "+Z" and front["looking_toward"] == "+Y", front)
    check("picture: top view names its axes", top["right"] == "+X" and top["up"] == "+Y" and top["looking_toward"] == "-Z", top)
    img = Image.open(front["path"]).convert("RGBA")
    check("picture: 800 x 600 as asked", img.size == (800, 600), img.size)
    check("picture: transparent background", img.getpixel((2, 2))[3] == 0 and img.getpixel((797, 597))[3] == 0)
    x0, y0, x1, y1 = opaque_box(img)
    check("picture: front of an 80 x 10 plate is about 8 : 1", 6.5 < (x1 - x0) / (y1 - y0) < 9.5, (x0, y0, x1, y1))
    check("picture: the part is centred with a margin", abs((x0 + x1) / 2 - 400) < 6 and x0 >= 25 and x1 <= 775, (x0, x1))
    img = Image.open(top["path"]).convert("RGBA")
    x0, y0, x1, y1 = opaque_box(img)
    at = lambda x, y: (int(x0 + (x1 - x0) * x / 80), int(y1 - (y1 - y0) * y / 50))
    check("picture: top view, see-through at the 12 mm hole (20, 25)", img.getpixel(at(20, 25))[3] == 0, img.getpixel(at(20, 25)))
    check("picture: top view, see-through at the 8 mm hole (60, 25)", img.getpixel(at(60, 25))[3] == 0, img.getpixel(at(60, 25)))
    check("picture: top view, solid between them (40, 25)", img.getpixel(at(40, 25))[3] == 255, img.getpixel(at(40, 25)))
    print("    picture, two views of plate-holes.stl: %.0f ms" % ms)

    # ── Background, style ──
    code, d, _, _ = cli.run("picture", S("plate-holes.stl"), "--view", "iso", "--background", "white", "--out", P("plate-white.png"))
    img = Image.open(d["pictures"][0]["path"])
    check("picture: --background white is opaque white", img.mode == "RGB" and img.getpixel((1, 1)) == (255, 255, 255), (img.mode, img.getpixel((1, 1))))
    code, d, _, _ = cli.run("picture", S("plate-holes.stl"), "--view", "iso", "--background", "#203040", "--out", P("plate-blue.png"))
    img2 = Image.open(d["pictures"][0]["path"]).convert("RGB")
    check("picture: --background #203040", img2.getpixel((1, 1)) == (0x20, 0x30, 0x40), img2.getpixel((1, 1)))
    code, d, _, _ = cli.run("picture", S("plate-holes.stl"), "--view", "iso", "--background", "white", "--style", "shaded", "--out", P("plate-shaded.png"))
    img3 = Image.open(d["pictures"][0]["path"]).convert("RGB")
    lines = sum(1 for a, b in zip(img.convert("RGB").getdata(), img3.getdata()) if sum(a) + 60 < sum(b))
    check("picture: --style edges darkens the edges that --style shaded leaves out", lines > 1000, lines)

    # ── Section ──
    code, d, _, raw = cli.run("picture", S("plate-holes.stl"), "--section", "x@0.25", "--background", "white", "--out", P("plate-section.png"))
    check("section: iso and the view facing the cut", code == 0 and [p["view"] for p in d["pictures"]] == ["iso", "right"], raw[:300])
    check("section: reported in mm", d["section"]["axis"] == "X" and near(d["section"]["at_mm"], 20, 1e-3) and d["section"]["kept"] == "X <= 20 mm", d["section"])
    img = Image.open(d["pictures"][1]["path"]).convert("RGB")
    check("section: the cut face shows, hatched amber", amber(img) > 20000, amber(img))
    w, h = img.size
    cx = [x for x in range(w) if img.getpixel((x, h // 2)) != (255, 255, 255)]
    check("section: through the 12 mm hole, the hole's wall is in the middle of the cut", cx and amber(img.crop((w // 2 - 5, h // 2 - 5, w // 2 + 5, h // 2 + 5))) == 0, len(cx))
    code, d, _, _ = cli.run("picture", S("plate-holes.stl"), "--section", "z=5", "--flip", "--view", "bottom", "--out", P("plate-flip.png"))
    check("section: --flip keeps the other side", code == 0 and d["section"]["kept"] == "Z >= 5 mm" and amber(Image.open(d["pictures"][0]["path"]).convert("RGBA")) > 20000)

    # ── Contact sheet ──
    code, d, ms, _ = cli.run("picture", S("plate-holes.stl"), "--sheet", "--background", "white", "--out", P("plate-sheet.png"))
    sh = d["pictures"][0]
    check("sheet: seven views, four to a row", code == 0 and sh["view"] == "sheet" and len(sh["cells"]) == 7 and (sh["width"], sh["height"]) == (1600, 600), (sh["width"], sh["height"]))
    check("sheet: the file is that size", Image.open(sh["path"]).size == (1600, 600))
    print("    sheet of seven views: %.0f ms" % ms)
    code, d, _, _ = cli.run("picture", S("vase.obj"), "--view", "front", "--out", P("vase.png"))
    check("Y-up file: front view has +Y up", d["pictures"][0]["up"] == "+Y" and d["pictures"][0]["right"] == "+X", d["pictures"][0])

    # ── Inline, several files, problems ──
    code, d, _, _ = cli.run("picture", S("knot.stl"), "--view", "top", "--size", "200", "--out", "-")
    import base64, io
    png = base64.b64decode(d["pictures"][0]["png_base64"])
    check("picture --out -: the PNG comes back in the JSON", png[:8] == b"\x89PNG\r\n\x1a\n" and Image.open(io.BytesIO(png)).size == (200, 200) and "path" not in d["pictures"][0])
    folder = os.path.join(pics, "several")
    code, d, _, _ = cli.run("picture", S("plate-holes.stl"), S("knot.stl"), S("rounded-cube.step"), "--view", "iso", "--size", "300x200", "--out", folder)
    names = sorted(os.listdir(folder)) if os.path.isdir(folder) else []
    check("several files: one picture each in the folder", code == 0 and d["count"] == 3 and names == ["knot-iso.png", "plate-holes-iso.png", "rounded-cube-iso.png"], names)
    for args, what in [(["--view", "sideways"], "unknown view"), (["--section", "z=500"], "section misses the part"), (["--size", "5000"], "too large a picture"),
                       (["--background", "plaid"], "unknown background"), ([], "no --out")]:
        a = ["picture", S("plate-holes.stl")] + args + ([] if what == "no --out" else ["--out", P("x.png")])
        code, d, _, _ = cli.run(*a)
        check("picture usage error, %s: exit 2" % what, code == 2 and d["error"]["code"] == "usage", d)


def test_compare(cli, samples, out):
    from PIL import Image
    S = lambda n: os.path.join(samples, n)
    P = lambda n: os.path.join(out, "pics", n)
    os.makedirs(os.path.join(out, "pics"), exist_ok=True)
    row = lambda d, q: next(r for r in d["rows"] if r["quantity"] == q)

    # plate-rev-b: 6 mm deeper towards +Y, the 12 mm hole untouched, the 8 mm hole now 10 mm. Volume 38,369 -> 42,885.
    for second, axes in (("plate-rev-b.stl", "file"), ("plate-rev-b.glb", "z_up")):
        code, d, ms, raw = cli.run("compare", S("plate-holes.stl"), S(second), "--material", "steel", "--out", P("cmp-%s.png" % second))
        ok = code == 0 and d and d["ok"]
        check("compare plate / %s: exit 0" % second, ok, raw[:300])
        if not ok:
            continue
        check("compare %s: frame %s" % (second, axes), d["axes"] == axes, d["axes"])
        check("compare %s: 6 mm deeper in Y, nothing else in size" % second, row(d, "size_y_mm")["change"] == 6 and row(d, "size_x_mm")["same"] and row(d, "size_z_mm")["same"],
              [(r["quantity"], r.get("change")) for r in d["rows"][:3]])
        v = row(d, "volume_mm3")
        check("compare %s: volume 38,369 -> 42,885 mm3" % second, near(v["first"], 38369, 2) and near(v["second"], 42885, 2) and near(v["change_percent"], 11.77, 0.05), v)
        check("compare %s: weight row in steel" % second, near(row(d, "weight_g")["change"], v["change"] / 1000 * 7.85, 0.01))
        h = d["holes"]
        check("compare %s: 12 mm hole the same, 8 mm gone, 10 mm new" % second, h["same"] == 1 and [x["diameter_mm"] for x in h["only_in_first"]] == [8]
              and [x["diameter_mm"] for x in h["only_in_second"]] == [10] and all(near(a, b, 0.01) for a, b in zip(h["only_in_second"][0]["center_mm"], (60, 25, 5))), h)
        check("compare %s: in the same place" % second, d["placement"]["same_place"] and "units_warning" not in d["placement"], d["placement"])
        img = Image.open(d["picture"]["path"]).convert("RGB")
        px = list(img.getdata())
        blue = sum(1 for r, g, b in px if b > 150 and r < 80)
        amber_ = sum(1 for r, g, b in px if r > 200 and 140 < g < 220 and b < 90)
        check("compare %s: the picture shows the removed hole in blue and the new strip in amber" % second, blue > 500 and amber_ > 2000, (blue, amber_))
    print("    compare of two plates with a picture: %.0f ms" % ms)

    code, d, _, _ = cli.run("compare", S("plate-holes.stl"), S("plate-moved.stl"))
    check("compare moved plate: not in the same place, 300 mm apart, no picture asked", code == 0 and not d["placement"]["same_place"]
          and near(d["placement"]["centers_apart_mm"], 300, 1e-3) and "picture" not in d, d["placement"])
    code, d, _, _ = cli.run("compare", S("plate-holes.stl"), S("plate-wrong-units.stl"))
    check("compare wrong units: a 25.4 warning", "25.4" in d["placement"].get("units_warning", ""), d["placement"])
    code, d, _, _ = cli.run("compare", S("plate-holes.stl"), S("plate-holes.stl"))
    check("compare a file with itself: every row the same, every hole the same", all(r.get("same") for r in d["rows"]) and d["holes"]["same"] == 2 and not d["holes"]["only_in_first"])
    code, d, _, _ = cli.run("compare", S("plate-holes.stl"))
    check("compare with one file: usage error", code == 2 and d["error"]["code"] == "usage")
    code, d, _, _ = cli.run("compare", S("plate-holes.stl"), S("nope.stl"))
    check("compare with a missing file: exit 3 naming it", code == 3 and d["error"]["code"] == "not_found" and d["error"]["file"].endswith("nope.stl"), d)

    # ── Describing itself ──
    r = subprocess.run([cli.exe, "help"], capture_output=True, env=cli.env, creationflags=NO_WINDOW)
    check("help: text with every command", r.returncode == 0 and all(c in r.stdout.decode() for c in ("facts", "picture", "compare", "describe", "mcp")))
    code, d, _, _ = cli.run("describe")
    check("describe: every command, option, code and material", code == 0 and [c["name"] for c in d["commands"]] == ["facts", "picture", "compare", "describe", "mcp", "mcp-setup"]
          and "units" in d["options"] and d["exit_codes"]["5"] and "timeout" in d["error_codes"] and len(d["materials_g_per_cm3"]) == 12)
    code, d, _, _ = cli.run("version")
    check("version", code == 0 and d["version"])
    code, d, _, _ = cli.run("mcp-setup")
    market = os.path.join(os.path.dirname(cli.exe), "claude")
    check("mcp-setup: commands with this copy's path, for both apps", code == 0 and d["glance_cli"] == cli.exe and cli.exe in d["claude_code"]["server_only"]
          and d["claude_desktop"]["entry"]["glance"]["command"] == cli.exe and d["claude_desktop"]["entry"]["glance"]["args"] == ["mcp"]
          and (not os.path.isdir(market) or market in d["claude_code"]["plugin_commands"][0]), d)
    if os.path.isdir(market):
        mk = json.load(open(os.path.join(market, ".claude-plugin", "marketplace.json"), encoding="utf-8-sig"))
        pj = json.load(open(os.path.join(market, "glance", ".claude-plugin", "plugin.json"), encoding="utf-8-sig"))
        mc = json.load(open(os.path.join(market, "glance", ".mcp.json"), encoding="utf-8-sig"))
        code, v, _, _ = cli.run("version")
        check("shipped plugin: a marketplace with the plugin in a subfolder, stamped with Glance's version",
              mk["plugins"][0]["source"] == "./glance" and mk["plugins"][0]["name"] == "glance" and v["version"].startswith(pj["version"])
              and os.path.exists(os.path.join(market, "glance", "skills", "glance", "SKILL.md"))
              and mc["mcpServers"]["glance"]["command"].endswith("/Programs/Glance/glance-cli.exe"), (mk, pj))


class Server:
    """glance-cli mcp driven over its stdin and stdout, as an MCP client would, one JSON message per line."""

    def __init__(self, cli, *args, env=None):
        import queue, threading
        self.p = subprocess.Popen([cli.exe, "mcp"] + list(args), stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                  env=dict(cli.env, **(env or {})), creationflags=NO_WINDOW)
        self.q, self.next = queue.Queue(), 0
        threading.Thread(target=self._read, daemon=True).start()
        threading.Thread(target=lambda: self.p.stderr.read(), daemon=True).start()

    def _read(self):
        for line in self.p.stdout:
            self.q.put(line)
        self.q.put(None)

    def send_raw(self, text):
        self.p.stdin.write(text.encode("utf-8") + b"\n")
        self.p.stdin.flush()

    def send(self, method, params=None, notify=False, modern=False):
        msg = {"jsonrpc": "2.0", "method": method}
        if params is not None or modern:
            msg["params"] = dict(params or {})
        if modern:
            msg["params"]["_meta"] = {"io.modelcontextprotocol/protocolVersion": "2026-07-28", "io.modelcontextprotocol/clientCapabilities": {},
                                      "io.modelcontextprotocol/clientInfo": {"name": "test_cli", "version": "1"}}
        if not notify:
            self.next += 1
            msg["id"] = self.next
        self.send_raw(json.dumps(msg))
        return msg.get("id")

    def read(self, timeout=120):
        import queue
        try:
            line = self.q.get(timeout=timeout)
        except queue.Empty:
            return None
        return json.loads(line) if line else None

    def ask(self, method, params=None, modern=False, timeout=120):
        rid = self.send(method, params, modern=modern)
        while True:
            m = self.read(timeout)
            if m is None or m.get("id") == rid:
                return m

    def call(self, name, args, modern=False, timeout=180):
        m = self.ask("tools/call", {"name": name, "arguments": args}, modern=modern, timeout=timeout)
        r = (m or {}).get("result") or {}
        text = next((c["text"] for c in r.get("content", []) if c["type"] == "text"), "{}")
        images = [c for c in r.get("content", []) if c["type"] == "image"]
        return m, r, json.loads(text), images

    def close(self, timeout=10):
        self.p.stdin.close()
        try:
            return self.p.wait(timeout)
        except subprocess.TimeoutExpired:
            self.p.kill()
            return None


def cli_processes(dist):
    cmd = "@(Get-Process glance-cli -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '%s*' }).Count" % dist.replace("'", "''")
    r = subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command", cmd], capture_output=True, text=True, creationflags=NO_WINDOW)
    return int(r.stdout.strip() or 0)


def test_mcp(cli, samples, out, scratch):
    import base64, io
    from PIL import Image
    S = lambda n: os.path.join(samples, n)
    saved = os.path.join(out, "mcp-saved")
    srv = Server(cli, "--output-dir", saved, "--read-root", samples, "--read-root", scratch)

    # ── The older protocol revisions: initialize first ──
    m = srv.ask("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "test_cli", "version": "1"}})
    r = m and m.get("result") or {}
    check("mcp initialize: the client's revision, tools, server info", r.get("protocolVersion") == "2025-06-18" and "tools" in r.get("capabilities", {})
          and r.get("serverInfo", {}).get("name") == "glance" and len(r.get("instructions", "")) > 100, m)
    m = srv.ask("initialize", {"protocolVersion": "1999-01-01", "capabilities": {}, "clientInfo": {"name": "old", "version": "1"}})
    check("mcp initialize with an unknown revision: offers 2025-11-25", m["result"]["protocolVersion"] == "2025-11-25", m)
    srv.send("notifications/initialized", notify=True)
    m = srv.ask("tools/list")
    tools = {t["name"]: t for t in m["result"]["tools"]}
    check("mcp tools/list: the tools, each described with a schema", set(tools) == {"model_facts", "model_pictures", "compare_models"}
          and all(len(t["description"]) > 200 and t["inputSchema"]["type"] == "object" and t["inputSchema"]["required"] for t in tools.values()), list(tools))
    check("mcp tools/list (older revision): no resultType", "resultType" not in m["result"])
    check("mcp ping", srv.ask("ping").get("result") == {})

    # ── Each tool ──
    m, r, d, imgs = srv.call("model_facts", {"paths": [S("plate-holes.stl")], "material": "aluminum"})
    g = sorted(d.get("holes", {}).get("groups", []), key=lambda x: x["diameter_mm"])
    check("mcp model_facts: the plate's numbers", r.get("isError") is False and near(d["size_mm"]["x"], 80, 1e-3) and len(g) == 2
          and near(g[0]["diameter_mm"], 8, 0.01) and near(g[1]["diameter_mm"], 12, 0.01) and d["weight"]["material"] == "aluminum" and not imgs, r)
    m, r, d, imgs = srv.call("model_facts", {"paths": [samples]})
    check("mcp model_facts on a folder: a result per file", r.get("isError") is False and d["count"] >= 20 and d["failed"] == 0, (d.get("count"), d.get("failed")))
    m, r, d, imgs = srv.call("model_pictures", {"path": S("plate-holes.stl"), "views": ["front", "top"], "width": 400, "height": 300})
    sizes_ = [Image.open(io.BytesIO(base64.b64decode(i["data"]))).size for i in imgs]
    check("mcp model_pictures: two PNG images of the asked size", r.get("isError") is False and len(imgs) == 2 and all(i["mimeType"] == "image/png" for i in imgs)
          and sizes_ == [(400, 300), (400, 300)], (r.get("isError"), sizes_))
    check("mcp model_pictures: the text says what each picture shows, without the bytes", [p["view"] for p in d["pictures"]] == ["front", "top"]
          and "png_base64" not in json.dumps(d) and d["pictures"][1]["up"] == "+Y")
    m, r, d, imgs = srv.call("model_pictures", {"path": S("plate-holes.stl"), "sheet": True})
    check("mcp model_pictures sheet: one 1600 x 600 image", len(imgs) == 1 and Image.open(io.BytesIO(base64.b64decode(imgs[0]["data"]))).size == (1600, 600))
    print("    sheet as an MCP image: %d KB of base64" % (len(imgs[0]["data"]) // 1024))
    m, r, d, imgs = srv.call("compare_models", {"first": S("plate-holes.stl"), "second": S("plate-rev-b.glb"), "width": 600, "height": 400})
    check("mcp compare_models: rows, holes and one overlay image", r.get("isError") is False and len(imgs) == 1 and d["holes"]["same"] == 1
          and Image.open(io.BytesIO(base64.b64decode(imgs[0]["data"]))).size == (600, 400) and "png_base64" not in json.dumps(d), (r.get("isError"), d.get("holes")))
    m, r, d, imgs = srv.call("compare_models", {"first": S("plate-holes.stl"), "second": S("plate-rev-b.stl"), "picture": False})
    check("mcp compare_models without a picture: numbers only", r.get("isError") is False and not imgs and "picture" not in d)
    m, r, d, imgs = srv.call("model_pictures", {"path": S("plate-holes.stl"), "section_axis": "x", "section_at_mm": 20, "views": ["right"], "save_as": "plate-cut"})
    target = os.path.join(saved, "plate-cut.png")
    check("mcp save_as: written in the output folder, and shown", r.get("isError") is False and os.path.exists(target) and d["pictures"][0]["path"] == target and len(imgs) == 1, d)
    m, r, d, imgs = srv.call("model_pictures", {"path": S("plate-holes.stl"), "save_as": "quiet.png", "return_images": False})
    check("mcp save_as with return_images false: path only", r.get("isError") is False and not imgs and os.path.exists(os.path.join(saved, "quiet.png")))

    # ── Mistakes and refusals: tool errors the model can act on ──
    for args, code, what in [
            ({"path": S("plate-holes.stl"), "save_as": "..\\escape.png"}, "invalid_arguments", "save_as with a folder in it"),
            ({"path": S("plate-holes.stl"), "save_as": "C:\\Windows\\x.png"}, "invalid_arguments", "save_as with a full path"),
            ({"path": "plate-holes.stl"}, "invalid_arguments", "a relative path"),
            ({"path": os.path.join(os.environ.get("WINDIR", "C:\\Windows"), "win.ini")}, "invalid_arguments", "a file outside the read roots"),
            ({"path": S("nope.stl")}, "not_found", "a missing file"),
            ({"path": S("plate-holes.stl"), "views": ["sideways"]}, "usage", "an unknown view"),
            ({"path": S("plate-holes.stl"), "section_at_mm": 3}, "invalid_arguments", "a section without an axis"),
            ({}, "invalid_arguments", "no path")]:
        m, r, d, imgs = srv.call("model_pictures", args)
        check("mcp refuses %s: isError, code %s" % (what, code), r.get("isError") is True and d.get("error", {}).get("code") == code, d)
    check("mcp: nothing written outside the output folder", not os.path.exists(os.path.join(out, "escape.png")) and sorted(os.listdir(saved)) == ["plate-cut.png", "quiet.png"], os.listdir(saved))
    broken = os.path.join(scratch, "mcp-broken.step")
    open(broken, "wb").write(b"ISO-10303-21;\nnot really\n")
    m, r, d, imgs = srv.call("model_facts", {"paths": [broken]})
    check("mcp broken STEP: isError, unreadable", r.get("isError") is True and d["error"]["code"] == "unreadable", d)
    m = srv.ask("tools/call", {"name": "make_coffee", "arguments": {}})
    check("mcp unknown tool: JSON-RPC error -32602", m.get("error", {}).get("code") == -32602, m)
    srv.send_raw("{this is not json")
    m = srv.read()
    check("mcp malformed JSON: -32700 with a null id", m.get("error", {}).get("code") == -32700 and m.get("id") is None, m)
    srv.send_raw("[1, 2, 3]")
    m = srv.read()
    check("mcp not a request object: -32600", m.get("error", {}).get("code") == -32600, m)
    m = srv.ask("resources/read", {"uri": "file:///x"})
    check("mcp unknown method: -32601", m.get("error", {}).get("code") == -32601, m)

    # ── The current revision, 2026-07-28: no handshake, _meta on every request ──
    m = srv.ask("server/discover", modern=True)
    r = m.get("result", {})
    check("mcp server/discover: 2026-07-28, complete, server info", r.get("supportedVersions") == ["2026-07-28"] and r.get("resultType") == "complete"
          and r.get("_meta", {}).get("io.modelcontextprotocol/serverInfo", {}).get("name") == "glance" and "tools" in r.get("capabilities", {}), m)
    m = srv.ask("tools/list", modern=True)
    check("mcp tools/list (2026-07-28): resultType, ttlMs, cacheScope", m["result"].get("resultType") == "complete" and m["result"].get("ttlMs", 0) > 0 and m["result"].get("cacheScope") == "public")
    m, r, d, imgs = srv.call("model_facts", {"paths": [S("rounded-cube.step")]}, modern=True)
    check("mcp tools/call (2026-07-28): a STEP file's facts", r.get("resultType") == "complete" and r.get("isError") is False and near(d["size_mm"]["x"], 10, 1e-3), r)
    srv.send_raw(json.dumps({"jsonrpc": "2.0", "id": 900, "method": "tools/list", "params": {"_meta": {"io.modelcontextprotocol/protocolVersion": "2030-01-01", "io.modelcontextprotocol/clientCapabilities": {}}}}))
    m = srv.read()
    check("mcp unsupported revision: -32022 listing 2026-07-28", m.get("id") == 900 and m.get("error", {}).get("code") == -32022 and m["error"]["data"]["supported"] == ["2026-07-28"], m)
    srv.send_raw(json.dumps({"jsonrpc": "2.0", "id": 901, "method": "tools/list", "params": {"_meta": {"io.modelcontextprotocol/protocolVersion": "2026-07-28"}}}))
    m = srv.read()
    check("mcp request without clientCapabilities: -32602", m.get("id") == 901 and m.get("error", {}).get("code") == -32602, m)
    code = srv.close()
    check("mcp: exits when stdin closes", code == 0, code)

    # ── A file that hangs, one that crashes, and a cancelled call: the server stays up and leaves nothing running ──
    misbehave = os.path.join(scratch, "misbehave.stl")
    shutil.copy(S("plate-holes.stl"), misbehave)
    srv = Server(cli, "--timeout", "2", env={"GLANCE_TEST_CLI": "hang"})
    srv.ask("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "t", "version": "1"}})
    t = time.perf_counter()
    m, r, d, imgs = srv.call("model_facts", {"paths": [misbehave]})
    check("mcp hanging file: isError timeout, within the limit", r.get("isError") is True and d["error"]["code"] == "timeout" and time.perf_counter() - t < 20, (d, time.perf_counter() - t))
    rid = srv.send("tools/call", {"name": "model_facts", "arguments": {"paths": [misbehave]}})
    time.sleep(0.5)
    srv.send("notifications/cancelled", {"requestId": rid, "reason": "test"}, notify=True)
    m = srv.ask("ping", timeout=10)
    check("mcp cancelled call: the server answers the next request", m is not None and m.get("result") == {}, m)
    late = srv.read(timeout=4)
    check("mcp cancelled call: never answered", late is None, late)
    time.sleep(0.5)
    left = cli_processes(os.path.dirname(cli.exe))
    check("mcp cancelled call: its process is gone (only the server is left)", left == 1, left)
    srv.close()
    srv = Server(cli, env={"GLANCE_TEST_CLI": "crash"})
    m, r, d, imgs = srv.call("model_facts", {"paths": [misbehave]}, modern=True)
    check("mcp crashing reader: isError, the server carries on", r.get("isError") is True and d["error"]["code"] in ("crashed", "out_of_memory")
          and srv.ask("server/discover", modern=True).get("result") is not None, d)
    srv.close()
    time.sleep(0.5)
    check("mcp: no glance-cli process left behind", cli_processes(os.path.dirname(cli.exe)) == 0)


def main():
    dist, samples, out = (os.path.abspath(a) for a in sys.argv[1:4])
    if os.path.exists(out):
        shutil.rmtree(out)
    scratch = os.path.join(out, "scratch")
    os.makedirs(scratch)
    cli = Cli(dist, out)
    parts = sys.argv[4].split(",") if len(sys.argv) > 4 else ["facts", "pictures", "compare", "mcp"]
    if "facts" in parts:
        test_facts(cli, samples, scratch)
    if "pictures" in parts:
        test_pictures(cli, samples, out)
    if "compare" in parts:
        test_compare(cli, samples, out)
    if "mcp" in parts:
        test_mcp(cli, samples, out, scratch)
    failed = [n for n, ok in results if not ok]
    print("\n%d checks, %d failed" % (len(results), len(failed)))
    for n in failed:
        print("  FAILED: " + n)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
