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


def main():
    dist, samples, out = (os.path.abspath(a) for a in sys.argv[1:4])
    if os.path.exists(out):
        shutil.rmtree(out)
    scratch = os.path.join(out, "scratch")
    os.makedirs(scratch)
    cli = Cli(dist, out)
    parts = sys.argv[4].split(",") if len(sys.argv) > 4 else ["facts", "pictures"]
    if "facts" in parts:
        test_facts(cli, samples, scratch)
    if "pictures" in parts:
        test_pictures(cli, samples, out)
    failed = [n for n, ok in results if not ok]
    print("\n%d checks, %d failed" % (len(results), len(failed)))
    for n in failed:
        print("  FAILED: " + n)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
