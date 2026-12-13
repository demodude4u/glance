# Glance

A small, very fast 3D model viewer for Windows 11. Double-click an STL, OBJ, 3MF, PLY, glTF, STEP or IGES file
and it is on screen before you have let go of the mouse.

- **Fast.** Native code, no runtime to start. The window opens with the model already in it, about a tenth of
  a second after launch for STL, OBJ, 3MF, PLY and glTF (a 1,000,000-triangle STL included).
- **STEP without the wait.** STEP and IGES are read by a native OpenCascade helper on all cores, then cached,
  so a file you have opened before comes back as fast as an STL. While you look at one model, Glance quietly
  prepares the other STEP files in the same folder.
- **Built for parts.** Click a hole to read its diameter, two faces for the distance or angle between them,
  an edge for its length. Section cut, bounding-box dimensions, mm / inch / inch fractions, area, volume and a
  watertight check.
- **Two revisions, side by side in time.** Bring in the earlier or later export of a part and flip between
  the two with nothing else moving, or overlay them and see what changed in colour.
- **Simple.** One window, a few buttons. Press **F1** for the handful of keys.
- **Pictures in File Explorer.** In Explorer's icon views each model shows as a small picture of itself instead of
  a plain icon.

## Using it

| | |
|---|---|
| Drag | Orbit |
| Right-drag (or Shift-drag) | Pan |
| Scroll | Zoom to the cursor |
| Double-click | Focus on a point (double-click empty space to fit) |
| F | Fit to window |
| 1 – 6, 0 | Front, back, left, right, top, bottom, isometric |
| P | Perspective / orthographic (also the **Ortho** button) |
| V | Shading: Shaded, Smooth, Studio, Metal, Lines, X-ray, Wire, Overhangs (also the toolbar button; Shift+V goes back). A mode with options shows them in a second row under the toolbar |
| Ctrl+S | Save a picture as PNG (the **Picture** button sets size and background) |
| E, W, S, G | Edges, wireframe, smooth / flat shading, grid |
| C, T | Color, light / dark |
| Z | Flip the up axis |
| M | Measure (see below) |
| X | Section cut along X, then Y, Z, off. Drag the slider or Ctrl+scroll to move it; Shift+X or **Flip** swaps sides |
| B | Bounding-box dimensions on the model |
| L | Lay flat: click a face and the model turns to rest on it (Z puts it back) |
| U | Show millimeters, inches, or inches as fractions (also the toolbar button) |
| Shift+U | STL, OBJ and PLY, and a glTF that looks too large: Fix units, choose what unit the file's numbers are in |
| I | Details: size, stock size, surface area, volume, weight, holes, watertight (see below) |
| ← → | Previous / next model in the folder (each one is framed afresh) |
| D | Compare with another file (also the **Compare** button, or drop a file with Ctrl held). While comparing, D switches the overlay on and off (see below) |
| Space | While comparing: flip between the two revisions |
| A | An assembly's parts list: show, see through or hide each part, or look at one on its own (see below) |
| N, Shift+N | Build steps of an assembly that has them: next, back (see below) |
| K | Take an assembly apart, and put it together again |
| R | Turntable |
| O, drag-and-drop | Open a file. Opened without one, Glance lists the models opened lately: click one to reopen it |
| Ctrl+C | Copy a picture of the model |
| Ctrl+Shift+C | Copy the measurement on screen as text, or the part's size when there is none |
| Esc | Close |

Save the file again from your CAD program and the open window shows the new version, with the view, the section
cut and the shading where they were. If the file is caught half-written, the model on screen stays until it can
be read. To switch this off, add `autoReload=0` to `%LOCALAPPDATA%\Glance\settings.ini`.

### Details

Press **I** for the facts about the part. Beyond the file's size and triangle count:

| Row | What it tells you |
|---|---|
| Stock size | The smallest box the part fits in when it may be turned: what to cut it from. Glance tries the box resting on each of the part's larger flat faces and turns it to its smallest; point at the row to see the box on the model. |
| Material, Weight | Click **Material** and pick what the part is made of (twelve common metals and plastics, or type a density) to see what it weighs. The choice is remembered. The weight needs a watertight model, as the volume does. |
| Holes | Every round hole, grouped by diameter: `4 ×  Ø 6.60 mm`, with the depth where all of that size are equally deep. Point at a row and those holes are ringed on the model. A hole saved as two half-cylinders counts as one; slots and fillets are not holes. |

Click any value to copy it as text. Clicking the file name at the top copies the whole card, one line per row
with a tab between label and value, ready to paste into an email or a spreadsheet; clicking **Holes** copies the
hole list. The size at the bottom left of the window and the measurement card copy the same way.
Stock size and holes are worked out the first time the card is opened, not when the model is.

### Measuring

Press **M** (or the Measure button) and click what you care about. Glance works out what it is:

| You click | You get |
|---|---|
| A round hole, boss or circular edge | Diameter (radius for a fillet or arc) |
| A straight edge | Length |
| A flat face | Area |
| A corner | Its X, Y, Z position |
| Two holes | Center-to-center distance |
| Two parallel faces | The distance between them (thickness, gap, step height) |
| Two faces or edges at an angle | The angle |
| A hole and a face or edge | Distance from the hole's center |
| Any two corners | Straight-line distance, with the X, Y, Z parts |

Click a third feature to start again, **Esc** to clear. Dragging still orbits while you measure.
STEP faces are the exact CAD faces;
on STL files faces are found from creases, so a hole needs to be reasonably round (12 or more sides) to be
recognised as a circle.

### Comparing two revisions

Open one revision, then bring in the other: press **D** (or the **Compare** button) and pick the file, or drop it
on the window with **Ctrl** held. The two may be different formats and different units; both are read the usual
way, so an STL in inches and a STEP in millimeters compare at their true sizes.

**Space** flips between them. Nothing else moves: the camera, the shading and the section cut stay exactly where
they are, so the only thing that changes on screen is the part. A card at the top right says which revision is
showing (click a row to show that one) and gives the numbers for both with the change from the first to the
second: width, depth and height, volume, and triangle count. Everything else works on whichever revision is on
screen: measure a hole, flip, measure it again. In a window too short for the card, or so narrow that the card
would sit over the part, it becomes a bar with just **1**, **2** and **Both**.

**D** (or the **Both, overlaid** row) draws the two together, in place. Surface that only the first revision has
is blue, surface that only the second has is amber, and where the two agree the part is neutral grey. So a boss
that was added shows amber; a hole that was enlarged shows a blue ring where the first still had material, around
the new wall in amber. A section cut (**X**) works on the overlay and shows changes inside the part.

How the overlay decides, and where it can mislead:

- It compares surfaces, not triangles. From where you are looking, each pixel asks how far apart the two parts'
  nearest surfaces are along the line of sight. Two exports of the same face never share triangles, and they do
  not need to: within the tolerance they count as the same. The tolerance is the **Same within** option under the
  toolbar, about a thousandth of the part's size in round numbers (0.1 mm for a 100 mm part), with a finer and a
  coarser step.
- Only what is visible is compared. A change hidden behind or inside the part does not show until you turn the
  model or cut it with a section.
- A change smaller than the tolerance is drawn as the same. A coarsely tessellated curve that strays from the
  true surface by more than the tolerance shows as a faint speckle of colour: step the tolerance up.
- Where one part's surface stands in front of the other's, only the front one is seen, in its colour. The colour
  says "this surface is in one revision only", not how much material was added or removed behind it.
- Nothing is moved to make the two fit. If they were exported from different positions (their boxes share less
  than half of the smaller one) the card says so, with the distance between their centres, and there is no
  overlay; flipping still works. Lining parts up by their centres or corners would invent differences on any part
  that grew on one side, so Glance does not try. If one is about 25.4, 10 or 1000 times the size of the other,
  the card suggests a units mix-up: fix that file's units and compare again.

**Esc**, the card's close button or the **Compare** button ends the compare: the first revision is on screen on
its own again and the second is released from memory. Opening another file ends it too. **F5** reloads the
revision on screen (after a new export, say) and carries on comparing.

### Assemblies

A file made of named parts (the nodes of a glTF, the objects of a 3MF) gets a **Parts** button on the toolbar and
a list of its parts at the top right, in the order the file gives them. Press **A** or the button to put the list
away or bring it back; the choice is remembered. A model of one piece has neither.

- **Click a part** to step it from shown to see-through to hidden and back. A see-through part is drawn as faint
  glass, so what is inside or behind it shows; a hidden part is not drawn at all. Neither can be clicked: measuring,
  lay flat and double-click focus go through them to the parts that are shown. **Show all** puts every part back.
- **Focus** (on the row under the mouse) shows that part on its own, framed. The size read-out, the bounding box
  and Ctrl+Shift+C are then the part's. The arrows on the card step to the parts before and after it.
- **Back to the assembly** (or **Esc**) returns to the whole model exactly as it was: the same parts shown, see-through
  and hidden, and the same view, even if the part was turned or laid flat meanwhile.

**Groups.** Where a glTF puts parts under a named node that only holds others (a Blender collection exported as a
node, or an empty they are parented to), the list shows that group as one row with the number of its parts. Parts
with the same `hardware` text (see Build guides) are one row too, with a count: `M3 x 10 mm screw × 4`. A click on
such a row opens or closes it; a click on its dot steps everything in it from shown to see-through to hidden. A list
of up to twelve parts starts with its groups open, a longer one closed. In a build step the groups the step is
about are open and the others closed, and the list goes back to how it was when you leave the steps. A node around
the whole model, or around a single part, makes no group.

A part with no name in the file is numbered; parts that share a name are told apart as `pin (1)`, `pin (2)`.
Opening another file starts with every part shown; saving the same file again (or F5) keeps them as they were.
While comparing, the list is put away and both models are drawn whole in the overlay. Each part is analysed on its
own, so two parts that touch keep their own edges. STEP and IGES assemblies are shown as one part for now: the
STEP reader does not yet pass the part boundaries on.

### Build guides

A glTF can also say how its parts go together: which step each is fitted in, which way it comes apart, and which
screw or nut it is. Glance then works as the instructions for building it.

- **Take apart** (the slider at the bottom, or **K** for all the way and back) moves every part out along its own
  way, with a thin line back to its place.
- **Build steps** (or **N**) goes through the build from the first step. The parts of the step wait beside their
  places in their own colors, what is already fitted turns grey, and later parts are not there yet. The card says
  what to do, which parts it takes and how many of which hardware. **Next** and **Back** (**N** and **Shift+N**)
  move between steps, and the slider on the card fits the step's parts and takes them off again. **Done**, the
  card's close button or **Esc** shows the whole assembly.
- The mouse over a part names it, with its hardware. The parts list shows the hardware too, and in a step says
  which step brings each part that is not there yet.

The size read-out, the weight and everything measured are always those of the assembled model: **Measure** and
**Lay flat** put the parts back in their places first. Comparing shows both models whole.

**Writing one.** It is an ordinary `.glb` or `.gltf` that any viewer opens, with a few named values in the
`extras` of its nodes (Blender: an object's custom properties, with **Include > Custom Properties** on in the glTF
export). All are optional. What a node leaves out comes from the node above it, so a group can carry the step for
everything in it.

| On a node | What it says |
|---|---|
| `step` | The build step the part is fitted in: 1, 2, 3… A part with none is there from the start |
| `explode` | `[x, y, z]`: how far from its place the part goes when the assembly is taken apart, in millimeters |
| `step_explode` | The same for its own build step, when it should wait somewhere else there. Without it, `explode` |
| `hardware` | What to take from the box, as text: `"M3 x 10 mm screw"`. Parts with the same text are counted together |
| `join_step` | For a part of a piece that is put together on its own first: the later step in which the whole piece is fitted. Until then the piece is built with nothing else in view |
| `join_explode` | Where the piece waits in that step, the same on each of its parts |

The scene's `extras` can have `steps`: a list with one line of instructions for each step (or one text with a line
for each). It may be longer than the steps that have parts, for a last "Test it".

Offsets are in the file's own axes, which in glTF means **Y is up**, whatever the program that wrote it uses. The
exporter turns the model but not the custom properties, so from Blender (Z up) an offset `(x, y, z)` is written as
`[x, z, -y]`. They do not turn with a node's own rotation, and they are millimeters although the model is in meters.
`tools/make_samples.py` writes a small example, `guide.glb`.

### Recent files

Opened without a file, Glance lists the last five models you opened under its greeting; one click reopens one.
A file that has been moved or deleted is left out. With a model open the list is not on screen. Files stepped to
with the arrow keys are not added, so browsing a folder does not push out the models you chose yourself. The list
is `recent.txt` in the settings folder (`%LOCALAPPDATA%\Glance`), twelve entries at most.

Glance also tells Windows about each model it opens, so they appear under **Recent** when you right-click Glance
on the taskbar or in the Start menu. Windows shows that list only while "Show recently opened items in Start, Jump
Lists and File Explorer" is on (Settings, Personalization, Start).

### Pictures

The **Picture** button (top right) copies or saves the current view without the toolbar, readouts or cards.
Choose a size by name: **Window** (exactly what the window shows), **HD** 1280 × 720, **Full HD** 1920 × 1080,
**QHD** 2560 × 1440, **4K** 3840 × 2160 or **Square** 2048 × 2048. The named sizes have their own shape, so while
the card is open the window dims everything outside a frame: what is inside the frame is the picture. Scroll,
drag and right-drag still move the model, to place it in the frame; a click on the view closes the card. If the
graphics card cannot draw a size, the picture is made as large as it can in the same shape and the card says so.
The background is either as shown or transparent, for dropping onto a slide or a document. **Ctrl+C** copies and
**Ctrl+S** saves with the last settings, showing the frame for a moment. For presentation pictures, choose the **Studio** or **Metal** look first:
both replace the grid and working background with a plain backdrop and add soft shadows. The clipboard has no
transparency, so a copied picture always has a background.

### Mode options

Each shading mode has options of its own. While a mode is on, they appear as a second row of smaller buttons
under the toolbar; each button shows its current choice and steps to the next one when clicked. The choices are
remembered for that mode.

| Mode | Options |
|---|---|
| Shaded, Smooth | **Color**: the same colors as C. **Edges**: on or off, the same as E (edges are what tell Shaded from Smooth) |
| Studio | **Light**: Soft, Left, Right, Top. **Backdrop**: White, Grey, Dark. **Material**: Clay, White, Charcoal, Part color (the file's colors, or the color chosen with C). **Shadow**: the shadow on the ground, on or off |
| Metal | **Finish**: Aluminum, Steel, Brass, Copper, Black. **Surface**: Polished, Satin, Matte. **Backdrop**: White, Grey, Dark. **Shadow**: on or off |
| Lines | **Hidden lines**: Off, or Faint to show the edges behind the part. **Weight**: Fine, Bold. **Paper**: White, Blueprint, Dark |
| X-ray | **Opacity**: Light, Medium, Heavy. **Edges**: on or off |
| Wire | **Lines**: All triangles on the solid, or Feature edges only with nothing filled in |
| Overhangs | **Angle**: 30°, 45° or 60° past vertical before a face is marked |
| Overlay (while comparing) | **Same within**: how far apart two surfaces may be and still count as the same, in three steps |

Until a backdrop or paper is chosen it follows the light / dark theme, as before. On one that does not suit the
theme (a dark backdrop in the light theme, say) the buttons turn solid so they stay readable.

### File formats

| | What Glance reads | Units |
|---|---|---|
| STL (`.stl`) | Binary and text | None in the file: see Units |
| OBJ (`.obj`) | Faces of any number of sides, normals, material colours from the `.mtl` beside it | None in the file: see Units |
| 3MF (`.3mf`) | Mesh objects, placed by components and by the build's items with their transforms, including objects kept in other model parts of the package (as slicers write them) | The unit the model states, millimeters if it states none |
| PLY (`.ply`) | Text and binary in either byte order; positions, normals and colours per vertex; faces as triangles, polygons or triangle strips | None in the file: see Units |
| glTF (`.glb`, `.gltf`) | glTF 2.0: the scene's nodes with matrix or translation / rotation / scale transforms, triangle meshes with or without indices, normals, base colour and vertex colours; data in the file, in `.bin` files beside it or embedded in the text | Meters, and Y up: shown in millimeters, standing the right way up |
| STEP (`.step`, `.stp`), IGES (`.iges`, `.igs`) | Solids and surfaces with their colours, through OpenCascade | The unit the file states |

Not read: materials, colours, textures and slices in 3MF; textures, skins, animation and morph targets in glTF
(the model is shown as it rests); glTF 1.0; point clouds. A glTF packed with Draco or meshopt compression is
refused with a message saying so: export it without compression. A PLY that holds only points says it is a point
cloud. A file that is damaged or cut short shows a message in the window, never a crash.

### Units

STEP, IGES and 3MF files state their units, and glTF is always in meters. STL, OBJ and PLY are bare numbers, so
Glance decides in this order:
your earlier choice for that file, a unit written in the file's header (for example `Units=Inch`), or a
guess: a part whose largest dimension is under 6 is read as inches, anything else as millimeters. A guess that
changed the size rings the **Fix units** button on the toolbar. Click it (or press **Shift+U**) to see how big the
part would be in millimeters, inches, centimeters, meters and feet, and pick the one that looks right; the choice is
remembered for that file.

glTF has one exception. Some CAD exporters write millimeters into a glTF file unchanged, which makes the part a
thousand times too large. A glTF model more than 10 m across gets the **Fix units** button too, ringed, with a
short note; pick the right unit and it is remembered for that file like any other.

Lengths are shown in millimeters, decimal inches, or inch fractions: the units button (or **U**) steps through
the three. With fractions on, a length is written as a fraction only when it really is one: within 0.0005 in of
a 64th, reduced, such as 1 3/8", 5/16" or 2". Anything else stays decimal (5.8962"), so a fraction on screen
means the part is that size. This applies to the size read-out, bounding-box dimensions, measurements and the
details card; areas, volumes and angles are unchanged.

### Thumbnails in File Explorer

With **Show pictures of models in File Explorer** ticked at install (it is, unless you clear it), Explorer's icon
views show every STL, OBJ, 3MF, PLY, glTF, STEP and IGES file as a picture of the model: the view Glance opens
with, in the default material or the file's own colours, with nothing behind it. It is for the current user only
and needs no administrator rights.

What to expect:

- **STEP and IGES take a moment the first time.** They have to be converted, a file at a time, in the background
  and at low priority; Explorer shows the ordinary icon until each picture arrives. The conversion is the same one
  Glance makes and is kept in the same cache, so a file whose picture has appeared opens at once in Glance, and a
  file Glance has opened gets its picture at once. A conversion gets 15 seconds; a file that needs longer keeps its
  icon, and gets its picture once it has been opened in Glance.
- **Some files keep their icon.** A `.gltf` whose data is in a separate `.bin` (Windows hands a thumbnail handler
  the file's bytes but not its location, so the `.bin` cannot be found; a `.glb`, or a `.gltf` with everything
  inside it, is fine). Files over 192 MB (64 MB for 3MF, 40 MB for STEP and IGES). Anything damaged, and anything
  Glance itself cannot open. For the same reason an `.obj` is drawn without the colours from its `.mtl`.
- **A part that is black all over** in its file (common in IGES) is drawn in the default material, since a black
  shape would show nothing.
- **Windows keeps the pictures it has**, so a changed file gets a new one, but a new Glance does not redraw old
  ones. Disk Cleanup > Thumbnails clears them all.

Nothing of this runs inside Explorer or inside Glance. Windows loads `GlanceThumbs.dll` into its own thumbnail
process, and the DLL only passes each file on to `glance-thumb.exe`, which draws one picture and exits; it runs
with a time limit and a memory limit, so a bad file costs one picture and nothing else. To find out why a file
has no picture, create an empty file `%LOCALAPPDATA%\Glance\thumbnails.log`: from then on one line is written to
it per thumbnail, with the reason. To switch thumbnails off or on later, run the installer again with the box
as you want it.

### Command line and MCP (for assistants and scripts)

`glance-cli.exe`, in the same folder as Glance, answers the questions an engineer asks of a part with no window:
the numbers as JSON and pictures as PNG. It uses the viewer's own readers, analysis, hole finder and stock size, so
its answers are the Details card's. An AI assistant can use it directly, or through the MCP server it contains.

```powershell
$g = "$env:LOCALAPPDATA\Programs\Glance\glance-cli.exe"
& $g facts bracket.step --material aluminum          # size, units, stock, area, volume, weight, every hole
& $g picture bracket.step --sheet --background white --out views.png       # seven labelled views in one image
& $g picture plate.stl --section z@0.5 --view top --out cut.png             # a section: the cut face hatched amber
& $g compare rev-a.stl rev-b.stl --out diff.png      # the numbers side by side, holes matched, an overlay picture
& $g facts "C:\Parts" --recursive --compact          # a folder: one result per file
& $g describe                                        # every command, option, output field and error code
```

- **Every number names its unit**: lengths in millimeters along the file's own axes (`size_mm`, `diameter_mm`),
  `_mm2`, `_mm3`, grams. `units` says what one unit in the file means and how that was decided: stated by the
  file, assumed from its size (STL, OBJ, PLY), the user's choice in the viewer, or `--units` on the command line.
- **Holes**: diameter, depth and count per size, and each hole's centre, axis and two end points.
- **Pictures**: the viewer's named views (iso, front, back, left, right, top, bottom) at any size up to 2048
  pixels, transparent or on a plain background, shaded with edge lines or without, a section across X, Y or Z, and
  a contact sheet of several views. Each picture says which of the file's axes run right and up in it. They are
  drawn by the same software rasterizer as the Explorer thumbnails, so they need no graphics driver, no window and
  no desktop.
- **Compare**: size, stock, area, volume, weight, triangles and holes of two files with the change; whether they are
  in the same place, and a warning when one is the other in the wrong units; holes matched one to one (same, only
  in the first, only in the second, depth changed); and a picture of both from one camera, blue where only the
  first has a surface, amber where only the second has, grey where both do. It is the viewer's overlay rule done on
  the processor, so like the overlay it compares what is visible from that view.
- **Problems are answers too**: `{"ok": false, "error": {"code", "message", "hint"}}` and an exit code by kind (2
  usage, 3 file missing or unreadable, 4 too large, 5 out of time, 6 some of several failed).
- Several files or a folder are read one at a time, each in a child process with a time and memory limit, so a
  damaged or enormous file is one failed result and the rest still come.
- `glance-cli` only reads models. Updating Glance itself is `Glance.exe --update` (see Updates), which runs as the
  installed viewer and prints plain text with its own exit codes.

**Connecting it to Claude.** `glance-cli mcp-setup` prints the exact commands for this PC (it finds the copy of
Claude Code that the desktop app bundles, and the desktop app's settings file) and runs none of them. All of them
change only your own settings and need no administrator.

- *Claude Code, with the plugin (recommended)*: the plugin carries the MCP server and a short skill that tells the
  assistant when to use Glance and how to read its answers (units that were assumed, holes, watertightness). It
  ships inside Glance as a local marketplace, so no network is needed:

  ```powershell
  claude plugin marketplace add "$env:LOCALAPPDATA\Programs\Glance\claude" --scope user
  claude plugin install glance@glance --scope user
  ```

  After a Glance update: `claude plugin marketplace update glance`, then `claude plugin update glance@glance --scope user`.
- *Claude Code, the server only*: `claude mcp add --scope user glance -- "$env:LOCALAPPDATA\Programs\Glance\glance-cli.exe" mcp`.
- *Claude desktop app*: Settings > Developer > Edit Config, and add under `"mcpServers"`:
  `"glance": { "command": "C:\\Users\\<you>\\AppData\\Local\\Programs\\Glance\\glance-cli.exe", "args": ["mcp"] }`,
  then quit and restart the app.

The installer does not do this itself. Those settings belong to Claude's apps, which change under their own
command line; an installer that also runs silently as an update is the wrong thing to be editing them. The path
`%LOCALAPPDATA%\Programs\Glance` never changes, so a registration survives every update; an MCP server left running
during an update keeps working (the installer moves the running `glance-cli.exe` aside and the next call runs the
new one).

**The MCP server** (`glance-cli mcp`) has three tools, `model_facts`, `model_pictures` and `compare_models`, whose
descriptions are written for the assistant that reads them; pictures come back as images. It is written by hand
(there is no SDK here) and speaks both eras of the protocol, because Claude's apps use either: revision 2026-07-28
(no handshake, `server/discover`, the version in every request's `_meta`) and the `initialize` handshake of
2025-11-25 back to 2024-11-05. It is safe to leave running: every call runs in its own child process with the same
limits as above (120 s, 512 MB files, 4 GB memory; `--timeout`, `--max-mb`, `--max-memory-mb`), a cancelled call is
stopped, and it writes nothing at all unless started with `--output-dir <folder>`, when `save_as` may put pictures
there and nowhere else. `--read-root <folder>` (repeatable) limits what it may read. The one other write is
Glance's own STEP cache in `%LOCALAPPDATA%\Glance`, exactly as when the viewer opens the file. `GLANCE_MCP_LOG=<file>`
logs each request's method and protocol revision.

### Overhang pictures for scripts

`glance-thumb.exe` (in the install folder) also draws the **Overhangs** shading as a PNG, with no window, for a
script that wants to check a part or a plate before it prints:

```
glance-thumb.exe --overhang [--limit 45] [--size 768] [--transparent] [--timeout 120] MODEL OUT.png
```

It reads whatever Glance reads. The model stands as it lies in the file, z up, its lowest point on the bed, and is
seen from below and to the front so the undersides show, lit from below as well as above. A face leaning further
past vertical than `--limit` degrees (45 unless given) is an overhang, in Glance's amber turning to red as it
approaches level, unless all of it is within 0.3 mm of the bed. A level downward patch with walls coming down on
two opposite sides of it, like a nut pocket's roof, is a bridge and is blue instead.

The numbers go to standard output, one `NAME VALUE` line each: `OVERHANG_AREA_MM2`, `BRIDGE_AREA_MM2`, how many
separate spots of each (`OVERHANG_SPOTS`, `BRIDGE_SPOTS`), the 50 largest spots of each kind as `OVERHANG_SPOT
area=… x=… y=… z=… top=… w=… d=…` (z and top above the bed, all in mm), and `LIMIT_DEG`, `BED_Z_MM`, `SIZE_MM`,
`TRIANGLES`, `PNG`. It exits 0 when the picture is written; otherwise non-zero with the reason on standard error
(1 not asked properly, 2 cannot read the model or write the picture, 3 out of time, 4 out of memory, 6 a STEP or
IGES file that could not be read the last time it was tried). It is a
windowed program, so PowerShell waits for it only when its output is piped (`... | Out-String`).
Overhangs inside the part (the roof of a bore) are counted but cannot be seen in the picture.

## Install

Give people one file, `Glance-<version>-Setup.exe` from the [latest release](https://github.com/demodude4u/glance/releases/latest) (about 23 MB; built here as `dist\Glance Setup.exe`). The same installer is attached again as `Glance.Setup.exe`, the fixed name installed copies fetch for themselves, so either file works. Running it shows three boxes, all ticked:

- **Open model files with Glance**: double-clicking an STL, OBJ, 3MF, PLY, glTF (`.glb`, `.gltf`), STEP or IGES
  file opens it in Glance.
- **Add "Open in Glance" to the right-click menu**: works whichever app is set to open the file. On Windows 11
  it is under **Show more options** (or Shift+right-click); the short menu only takes signed, packaged apps.
- **Show pictures of models in File Explorer**: thumbnails, whichever app is set to open the file (see
  Thumbnails in File Explorer above).

It installs to `%LOCALAPPDATA%\Programs\Glance` for the current user only, with no administrator rights, adds a
Start menu entry, and lists Glance under Settings > Apps > Installed apps, where it can be uninstalled.
The file is not code-signed, so Windows SmartScreen may ask for confirmation the first time (More info > Run anyway).

Windows does not let any installer override a default the person has already chosen for a type. If the picker
appears for a type, choose Glance there once and click **Always**.

Unattended: `"Glance Setup.exe" --quiet [--no-associate] [--no-menu] [--no-thumbnails]`, `Glance.exe --uninstall --quiet`,
and `Glance.exe --update` (see Updates).
From this folder, `.\build.ps1` builds everything and `.\install.ps1` / `.\uninstall.ps1` run those two commands.

## Updates

An installed Glance keeps itself up to date from <https://github.com/demodude4u/glance/releases>:

1. Every time it opens, as soon as the model is on screen, it reads `version.txt` from the latest release. A slim
   bar slides in the bottom right corner while it looks, and fades away if there is nothing new.
   Nothing else is sent: it is a plain download from GitHub, with no account, identifier or usage data.
2. If that version is newer, it downloads `Glance.Setup.exe` in the background and checks its SHA-256 against the
   one in `version.txt`; the bar fills as the download goes. A file that does not match is thrown away.
3. When the update is ready the bar becomes an **Update** button. Pressing it closes Glance, installs the update
   and opens Glance again on the same file. If it is not pressed, the update goes in silently when the last
   Glance window is closed. Either way the choices made at install time are kept, and the next start shows
   "Glance was updated to version X". (A copy installed before thumbnails existed was never asked about them:
   it gets them with the update, as a new install would.)

It never runs before the first picture is on screen, never closes a window on its own, and only applies to a copy put there by
the installer (a build run from a folder leaves itself alone). To switch it off, add `autoUpdate=0` to
`%LOCALAPPDATA%\Glance\settings.ini`. What happened is logged in `%LOCALAPPDATA%\Glance\update\update.log`.

### From the command line

`Glance.exe --update` does the same check, download and SHA-256 test with no window, prints what it did and hands
over to the installer, which finishes a few seconds after the command returns (its result goes to `update.log`).
Run it as the installed copy, `%LOCALAPPDATA%\Programs\Glance\Glance.exe`. It works with `autoUpdate=0` too.

| Command | Does |
|---|---|
| `Glance.exe --update` | Installs the latest GitHub release if it is newer |
| `Glance.exe --update --local` | Installs the local pre-release (below) if there is one worth taking |
| add `--check` | Only says what there is; installs nothing |

Exit codes, for scripts: `0` updated (with `--check`: an update is available), `1` failed (nothing was changed),
`2` already up to date, `3` another Glance window is open (close it and run the command again).

### Local pre-releases

To try a build on this PC through Glance's own update, without publishing a release:

1. Commit, then run `.\build.ps1 -Local`. Besides the usual build it puts the installer and a `version.txt`
   (version, SHA-256, commit) in `%LOCALAPPDATA%\Glance\local-build`.
2. Either start Glance: when GitHub has nothing newer, the bottom-right button reads **Local pre-release**
   instead of Update, with a note naming the version and commit. Press it to install and reopen.
   Or run `Glance.exe --update --local`.

A local pre-release is offered when its version is newer than the running Glance, or the same version built from
another commit (the commit is why step 1 says to commit first). GitHub is always asked first, and a newer release
wins. Unlike a release, a local pre-release is never installed silently on close: only the button or the command
does it. Once installed, the next release with a higher number replaces it as usual. Delete the `local-build`
folder to stop the offers.

The SHA-256 check guards against a damaged or partial download. It does not replace code signing: anyone who can
publish a release in the repository can publish an update.

## Releasing

1. Set the new number in `src\Directory.Build.props` (the only place it lives) and add a section to `CHANGELOG.md`.
2. Commit, then run `.\build.ps1` so the build carries that commit's id, and run the five test suites
   (`tools\hidden_test.py`, `tools\hidden_setup.py`, `tools\hidden_update.py`, `tools\hidden_thumbs.py`,
   `tools\test_cli.py`). The Claude Code plugin takes its version from Glance's, so a release is always a new
   plugin version, which Claude Code needs in order to take up a changed plugin.
   No test can make Explorer itself show a thumbnail: after a change to the thumbnail code or its registration,
   install the build on a real desktop and look at a folder of models before publishing.
3. Tag the commit `vX.Y.Z` and push the branch and the tag.
4. Create a GitHub release for that tag and attach the three files in `dist\release`: `Glance-X.Y.Z-Setup.exe`,
   which is the one the notes tell people to download, and `Glance.Setup.exe` and `version.txt`, which are the
   two installed copies fetch from the latest release. An update goes out to everyone the moment the release is
   published; mark a release as a pre-release to hold it back.
   `Glance.Setup.exe` and `version.txt` must keep those exact names in every release, for good. Renaming either
   leaves every copy already out there asking for a file that is not there, and because a failed check is
   swallowed and retried next time, they would simply stop updating with nothing said.

The version shows in Glance's title bar, in the help card (F1) as "Version 1.5.0 (commit)", in the installer's title bar, in the file
properties of both programs and under Settings > Apps > Installed apps. Use the third number for fixes, the second
for new features.

The tests drive the real programs on a hidden desktop through a small helper package, `ctcore`, which is not part of
this repository; set `CTCORE_PATH` to its folder if it is not installed.

## Building

Needs the .NET 9 SDK, Visual Studio 2022 with the C++ workload, and Python 3 with Pillow (icon and tests).
The STEP reader links against the official OpenCascade 8.0.1 Windows release, which is not kept in this folder:

1. Download `opencascade-release-no-pch.zip` and `3rdparty-vc14-64.zip` from
   <https://github.com/Open-Cascade-SAS/OCCT/releases/tag/V8.0.1>.
2. Unpack the first so that `build\deps\occt\opencascade-8.0.1-vc14-64\inc` exists.
3. From the second, copy `jemalloc.dll` and `tbb12.dll` (the release ones) into `build\deps\runtime`.

When nothing under `src\StepNative` has changed, the STEP reader of an installed Glance of the same OpenCascade
version can be used as it is, with no OpenCascade download:
`build.ps1 -StepFrom "$env:LOCALAPPDATA\Programs\Glance\step"`. Build from the source for a release.

### What ships

Everything Glance needs is inside the installer, so nothing else has to be on the PC:

- **Typeface.** Roboto (Regular, Medium, Light) is built into `Glance.exe` and `Glance Setup.exe` and loaded for
  that process only; nothing is installed into Windows. The files in `src\Glance\fonts` are Roboto 2.137 with the
  family renamed to "Glance Roboto" (`tools\make_fonts.py`), so they never clash with an installed Roboto.
- **Runtime libraries.** The Microsoft C++ runtime, OpenCascade, TBB and jemalloc sit next to the STEP reader.
  `tools\check_deps.py` runs in every build and fails it if any shipped file needs a DLL that is neither shipped
  nor part of Windows.
- **Licence notices.** `licenses\` is copied into the install folder (`THIRD-PARTY-NOTICES.txt`, `Apache-2.0.txt`),
  beside the LGPL texts for OpenCascade in `step\`.

Not shipped: a software OpenGL fallback. Glance needs a graphics driver with OpenGL 3.3.

## How it is put together

| | |
|---|---|
| `src\Glance` | The viewer: C# compiled ahead-of-time to a 2 MB native exe. Hand-written Win32 window, OpenGL 3.3 renderer, HUD, and its own small parsers for STL, OBJ, 3MF, PLY and glTF (`Loaders*.cs`; each is only touched when a file of its type is opened). The graphics driver starts loading on its own thread the moment the process starts. |
| `src\StepNative` | `glance-step.exe`: C++ on OpenCascade. Reads STEP/IGES, tessellates in parallel, writes a packed mesh. Runs as a separate process so a bad CAD file can never take the viewer down. |
| `src\ThumbShell` | `GlanceThumbs.dll` (1 MB): the thumbnail handler Windows loads, C# compiled ahead-of-time to a native DLL with its COM objects laid out by hand. One class per file format, registered for the current user and left to run in Windows' own thumbnail process, never inside Explorer. It reads no model: it copies the stream Windows hands it into shared memory, starts the helper in a job (memory limit, time limit, dies with its parent) and turns the pixels that come back into a bitmap. |
| `src\Thumb` | `glance-thumb.exe` (2.4 MB): draws one thumbnail and exits. The viewer's own readers and edge analysis, compiled in from `src\Glance`, and a small software rasterizer that repeats the viewer's default view and lighting (`Raster.cs`). No graphics driver and no window, so it gives the same picture on every PC. With `--overhang` it draws the Overhangs shading for scripts instead (`Overhang.cs`). |
| `src\Cli` | `glance-cli.exe`: the command line and MCP server (Command line and MCP, above). A console program that links the viewer's readers, `Analysis.cs`, `Inspect.cs` and `Facts.cs` and the thumbnail rasterizer, and adds the commands, a PNG writer and the protocol. Batches and MCP calls run each file in a child copy of itself inside a job. The viewer never starts it. |
| `plugins\glance` | The Claude Code plugin: the `glance` skill and the MCP server entry. `.claude-plugin\marketplace.json` at the top makes this checkout a marketplace for development; the build copies the plugin into `dist\Glance\claude` as a marketplace of its own, stamped with Glance's version. |
| `tools\test_cli.py` | Tests of `glance-cli`: the known numbers of the samples, every format, pictures checked pixel by pixel, compare, broken, oversized, hanging, crashing and memory-hungry files, and the MCP server driven as a client in both protocol eras. No window is involved. |
| `tools\build_step.py` | Builds the reader and ships only the 25 OpenCascade DLLs it needs. The codec, font and VR libraries the official build imports but the reader never calls are replaced with tiny stand-in DLLs. |
| `tools\hidden_test.py` | End-to-end test on a hidden desktop: opens every format, then drives one window with real mouse and keyboard messages and checks the result. |
| `tools\hidden_thumbs.py` | Thumbnail test. A stand-in for Windows' thumbnail process (`tools\thumb_host.py`) loads the handler through its class factory and asks for pictures of every format at every size, of damaged and oversized files, and with a helper made to hang, crash or eat memory; saves every picture and prints the time each took. `tools\hidden_setup.py` adds the registered side: it asks the shell for the handler of a file and gets a picture through it. |
| `tools\make_samples.py` | Writes the small sample models the tests open: STL, OBJ, 3MF, PLY and glTF files of known size, and pairs of revisions for the compare tests. |
| `tools\make_cad_samples.py` | Writes the STEP and IGES samples beside them: a 10 mm cube with rounded edges (STEP) and a plain one (IGES), made with the OpenCascade SDK the build uses (`make_cad_samples.cpp`), and an assembly copied from that SDK's sample data. Run `.\build.ps1` first. Keep the samples folder somewhere lasting, such as `build\test-samples`: a temporary folder gets cleared. |

Settings and the STEP cache live in `%LOCALAPPDATA%\Glance` (cache capped at 1 GB, oldest first).
Colours and type: Cobalt, Golden Amber, Slate, Charcoal and Ivory, set in Roboto.

OpenCascade is LGPL 2.1 with the Open CASCADE exception; its licence texts ship in `step\`.
