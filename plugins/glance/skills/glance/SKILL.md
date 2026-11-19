---
name: glance
description: Use whenever a question or task involves a 3D model file (STL, OBJ, 3MF, PLY, glTF, GLB, STEP, STP, IGES, IGS), such as a part's size, units, stock size, volume, weight in a material, holes (diameter, depth, position), whether it is watertight, what it looks like from some side or inside (section), or what changed between two revisions. Glance answers with measured numbers and pictures, with no window; never guess these from a file name or by parsing the file yourself.
---

# Glance: facts and pictures of 3D models

Glance is installed per user at `%LOCALAPPDATA%\Programs\Glance`. Its `glance-cli.exe` measures and draws models with
the viewer's own readers and analysis. It is reached two ways; use the first one available:

1. **MCP tools** (this plugin starts the server): `model_facts`, `model_pictures`, `compare_models`. In Claude Code
   their full names start with `mcp__plugin_glance_glance__`.
2. **The command line**, from PowerShell: `& "$env:LOCALAPPDATA\Programs\Glance\glance-cli.exe" facts "<full path>"`.
   Every command prints one JSON document. `glance-cli describe` lists every command, option and output field.

Never open `Glance.exe` itself to answer a question: it is a window for a person.

## What to call

| The question | Call |
|---|---|
| How big, what units, how heavy, how many holes, stock to cut it from, watertight? | `model_facts` / `glance-cli facts <file> [--material aluminum]` |
| Many parts, or everything in a folder | `model_facts` with several paths or a folder / `glance-cli facts <folder> [--recursive]` |
| What does it look like? | `model_pictures` with `sheet: true` / `glance-cli picture <file> --sheet --background white --out <png>` |
| One side, or a detail | `model_pictures` with `views` (iso, front, back, left, right, top, bottom) |
| What is inside, a wall thickness, a pocket's depth | `model_pictures` with `section_axis` and `section_at_mm` (or `_fraction`) |
| What changed between two revisions? | `compare_models` / `glance-cli compare <old> <new> --out <png>` |

Start with the facts; look at pictures when the numbers raise a question or the user wants to see the part. One
view can hide what matters (a hole seen edge-on, a pocket from below): use a sheet, or several views.

## Reading the answers

- **Every length is millimeters** along the file's own axes; keys name their unit (`_mm`, `_mm2`, `_mm3`, `grams`).
  Give the user inches as well when the file's unit is inches (`units.file_unit` is `in`; `size_in_file_unit` has them).
- **Units can be a guess.** STL, OBJ and PLY carry bare numbers. When `units.source` is `assumed`, say so and say
  what it was based on (`units.how_decided`). If the user knows better, call again with `units`. A size 25.4 times
  too large or small is the classic sign. `stated`, `standard` and `command_line` are not guesses; `user_choice`
  is what the person chose in the Glance viewer.
- **Holes** are round, inward-facing cylinders that go all the way round, grouped by diameter. `depth_mm` of a group is
  null when its holes differ in depth (each hole has its own). Slots, partial bores and threads modelled as
  helices are not holes here. `holes.known: false` means the model was too large to analyse, not that there are none.
- **Volume and weight** need a watertight mesh; when `watertight` is false they are null. Say so rather than
  estimating.
- **Stock size** is the smallest box the part fits in, turned if that is smaller (`turned`).
- **Pictures** say which axes run right and up (`right`, `up`) and where the camera looks (`looking_toward`).
  In a section, hatched amber is the cut face. In a compare picture, blue is only in the first file, amber only in
  the second, grey in both; it compares what is visible from that view only.
- **Compare** rows give first, second, change and percent; `placement.same_place` says whether the files place the
  part in the same spot (nothing is aligned for you). Holes are matched one to one: one only in the first and one
  only in the second at the same place means a hole changed size.
- `notes` hold anything that limits the answer. Pass them on.

## When it fails

Errors are JSON: `{"ok": false, "error": {"code", "message", "hint"}}` (an MCP tool error has the same text).

| code | do |
|---|---|
| `not_found`, `invalid_arguments` (path) | Use the full path; check it with the user. |
| `unsupported_format` | Glance cannot read it; say which formats it reads. |
| `unreadable`, `crashed` | The file is damaged or not what its name says; tell the user. Do not retry. |
| `timeout` | A large STEP file can take a while the first time; retry once with a longer `--timeout` on the command line. |
| `too_large`, `out_of_memory` | Tell the user; `--max-mb` raises the size limit on the command line. |
| `outside_read_root`, `outside_output_dir` | The server was set up to read or write only certain folders; ask the user. |

The first STEP or IGES read converts the file (seconds); later reads come from Glance's cache.
