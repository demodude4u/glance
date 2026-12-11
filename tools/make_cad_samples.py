"""Writes the STEP and IGES samples the test suites open, next to the ones tools/make_samples.py writes.

  python tools/make_cad_samples.py <out_dir>

rounded-cube.step and "Cube 10x10.igs" are made by tools/make_cad_samples.cpp with the OpenCascade SDK the build uses
(compiled with the same Visual C++ tools as tools/build_step.py). linkrods.step, an assembly, is copied from that
SDK's own sample data. Run .\\build.ps1 first: the program runs with the DLLs in dist\\Glance\\step, where the
visualisation libraries OpenCascade imports but never calls are already stubbed.
"""
import glob
import os
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_step import ROOT, run_vc, vs_tools  # noqa: E402

LIBS = ["TKernel", "TKMath", "TKG2d", "TKG3d", "TKGeomBase", "TKGeomAlgo", "TKBRep", "TKTopAlgo", "TKPrim", "TKFillet",
        "TKBO", "TKBool", "TKShHealing", "TKXSBase", "TKDE", "TKDESTEP", "TKDEIGES"]


def main():
    out = os.path.abspath(sys.argv[1])
    os.makedirs(out, exist_ok=True)
    occt = sorted(glob.glob(os.path.join(ROOT, "build", "deps", "occt", "*")))
    if not occt:
        sys.exit("OpenCascade SDK not found under build\\deps\\occt (see README, Building)")
    occt = occt[0]
    step_dir = os.path.join(ROOT, "dist", "Glance", "step")
    if not os.path.isdir(step_dir):
        sys.exit("dist\\Glance\\step not found: run .\\build.ps1 first")

    work = os.path.join(ROOT, "build", "cad-samples")
    os.makedirs(work, exist_ok=True)
    src = os.path.join(ROOT, "tools", "make_cad_samples.cpp")
    run_vc(vs_tools(),
           'cl /nologo /O2 /EHsc /MD /std:c++17 /DNDEBUG /DNOMINMAX /DWIN32_LEAN_AND_MEAN /wd4996 /I"%s" "%s" '
           '/Fe:make_cad_samples.exe /link /LIBPATH:"%s" %s /SUBSYSTEM:CONSOLE'
           % (os.path.join(occt, "inc"), src, os.path.join(occt, "win64", "vc14", "lib"), " ".join(l + ".lib" for l in LIBS)), work)

    env = dict(os.environ, PATH=os.pathsep.join([step_dir, os.path.join(occt, "win64", "vc14", "bin"), os.environ.get("PATH", "")]))
    r = subprocess.run([os.path.join(work, "make_cad_samples.exe"), out], env=env, capture_output=True, text=True,
                       creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    if r.returncode != 0:
        sys.exit("make_cad_samples.exe failed (%s)\n%s%s" % (r.returncode, r.stdout[-2000:], r.stderr[-2000:]))
    shutil.copy2(os.path.join(occt, "data", "step", "linkrods.step"), out)
    for name in ("rounded-cube.step", "Cube 10x10.igs", "linkrods.step"):
        print("%-18s %8d bytes" % (name, os.path.getsize(os.path.join(out, name))))


if __name__ == "__main__":
    main()
