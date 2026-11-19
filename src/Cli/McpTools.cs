using System.Text.Json;

namespace Glance;

/// <summary>What an assistant reads to decide what to call: the server's instructions and the tools' descriptions and schemas.</summary>
internal static partial class Mcp
{
    const string Instructions =
        "Glance reads 3D model files on this PC (STL, OBJ, 3MF, PLY, glTF/GLB, STEP/STP, IGES/IGS) and answers with facts and pictures; "
        + "it never opens a window. Start with model_facts for the numbers (size, stock size, volume, weight, holes, watertight); "
        + "use model_pictures to see the part, and a contact sheet (sheet: true) when one view could hide the feature that matters. "
        + "All lengths are millimeters along the file's own axes. STL, OBJ and PLY files carry no units: check units.source and units.how_decided, "
        + "and pass units when the guess is wrong. Paths must be full paths. A STEP or IGES file takes a second or more the first time (it is converted and cached).";

    static readonly string[] ToolNames = ["model_facts", "model_pictures", "compare_models"];

    static readonly JsonDocument Tools = JsonDocument.Parse("""
    [
      {
        "name": "model_facts",
        "title": "Measure 3D models",
        "description": "Measure one or more 3D model files (STL, OBJ, 3MF, PLY, glTF, GLB, STEP, STP, IGES, IGS). Returns JSON: format; the file's unit and how it was decided (stated by the file, assumed from the size, or the user's choice); size along the file's X, Y and Z; the smallest stock box, turned if that is smaller; surface area; volume and watertightness; triangle count; weight for a material or density (or for every known material when none is given); and every round hole: diameter, depth, count per size, and each hole's centre, axis and two end points. Every length is in millimeters, areas mm2, volumes mm3, weights grams. Give one path for one model (the answer is that model's object), or several paths or a folder (the answer has a results list, one object per file; a file that fails has ok false and an error with a code and a hint).",
        "inputSchema": {
          "type": "object",
          "properties": {
            "paths": { "type": "array", "items": { "type": "string" }, "minItems": 1, "maxItems": 200, "description": "Full paths of model files or folders, e.g. [\"C:\\\\Parts\\\\bracket.step\"]. A folder means every model file in it." },
            "material": { "type": "string", "enum": ["aluminum", "steel", "stainless", "brass", "copper", "titanium", "abs", "pla", "petg", "nylon", "acetal", "polycarbonate"], "description": "Work out the weight in this material." },
            "density_g_per_cm3": { "type": "number", "exclusiveMinimum": 0, "maximum": 100, "description": "Work out the weight at this density instead of a named material." },
            "units": { "type": "string", "enum": ["mm", "in", "cm", "m", "ft"], "description": "What one unit in the file means, when Glance's reading (units.source assumed) is wrong. STL, OBJ and PLY only carry bare numbers." },
            "recursive": { "type": "boolean", "description": "With a folder: include its subfolders." },
            "max_holes": { "type": "integer", "minimum": 0, "description": "List at most this many holes one by one (default 500); the hole groups and counts stay complete." }
          },
          "required": ["paths"],
          "additionalProperties": false
        },
        "annotations": { "readOnlyHint": true, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
      },
      {
        "name": "model_pictures",
        "title": "Picture a 3D model",
        "description": "Draw a 3D model file as PNG pictures, the way the Glance viewer shows it: shaded, with its sharp edges outlined. Views: iso (isometric, the default), front, back, left, right, top, bottom, named as in CAD with Z up (a Y-up file such as OBJ or glTF is stood on its Y). Each picture's JSON says which of the file's axes run right and up in it. sheet: true puts several views in one labelled image (all seven unless views is given): use it when one view could hide the feature you are looking for. A section cuts the part with a plane across the X, Y or Z axis and shows the cut face hatched in amber; by default it keeps the side below the plane and adds the view that looks at the cut. Pictures come back as images in the answer.",
        "inputSchema": {
          "type": "object",
          "properties": {
            "path": { "type": "string", "description": "Full path of one model file." },
            "views": { "type": "array", "items": { "type": "string", "enum": ["iso", "front", "back", "left", "right", "top", "bottom"] }, "minItems": 1, "maxItems": 7, "description": "Which views. Default: iso (and, with a section, the view facing the cut). With sheet, all seven." },
            "sheet": { "type": "boolean", "description": "One contact sheet of the views, four to a row, each labelled with its name and axes." },
            "width": { "type": "integer", "minimum": 64, "maximum": 2048, "description": "Width in pixels of each picture (default 800; 400 per view on a sheet)." },
            "height": { "type": "integer", "minimum": 64, "maximum": 2048, "description": "Height in pixels of each picture (default 600; 300 per view on a sheet)." },
            "background": { "type": "string", "description": "white (default), light, dark, transparent, or a colour as #RRGGBB." },
            "style": { "type": "string", "enum": ["edges", "shaded"], "description": "edges (default): shaded with sharp edges outlined. shaded: no lines." },
            "section_axis": { "type": "string", "enum": ["x", "y", "z"], "description": "Cut the part with a plane square to this axis of the file." },
            "section_at_mm": { "type": "number", "description": "Where the cut is, as a coordinate in millimeters along section_axis (see bounding_box_mm from model_facts)." },
            "section_at_fraction": { "type": "number", "minimum": 0, "maximum": 1, "description": "Where the cut is, as a fraction of the part's extent along section_axis (default 0.5, the middle)." },
            "section_flip": { "type": "boolean", "description": "Keep the side above the plane instead of below." },
            "units": { "type": "string", "enum": ["mm", "in", "cm", "m", "ft"], "description": "What one unit in the file means, if Glance's reading is wrong; changes the millimeter numbers, not the picture." },
            "save_as": { "type": "string", "description": "Also save the PNG under this plain file name in the folder the server was started with (--output-dir). Several views add -<view> to the name." },
            "return_images": { "type": "boolean", "description": "With save_as: false returns only the paths, not the images (default true)." }
          },
          "required": ["path"],
          "additionalProperties": false
        },
        "annotations": { "readOnlyHint": false, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
      },
      {
        "name": "compare_models",
        "title": "Compare two revisions of a model",
        "description": "Compare two 3D model files, usually two revisions of one part (any mix of STL, OBJ, 3MF, PLY, glTF, GLB, STEP, IGES). Returns JSON rows of size, stock size, area, volume, weight, triangle and hole counts for the first and second file with the change (second minus first) and its percentage; whether the two are in the same place as the files stand (nothing is moved to line them up) and a warning when one looks like the other in the wrong units; and the holes matched one to one: the same, only in the first (removed or moved), only in the second (added or moved), and those whose depth changed. With picture (default true) it also returns one image of both drawn together: blue where only the first has a surface, amber where only the second has one, grey where both do. The picture compares what is visible from its view; ask for another view when a change could be hidden.",
        "inputSchema": {
          "type": "object",
          "properties": {
            "first": { "type": "string", "description": "Full path of the first (older) model file." },
            "second": { "type": "string", "description": "Full path of the second (newer) model file." },
            "picture": { "type": "boolean", "description": "Return the overlay picture (default true)." },
            "view": { "type": "string", "enum": ["iso", "front", "back", "left", "right", "top", "bottom"], "description": "The picture's view (default iso)." },
            "width": { "type": "integer", "minimum": 64, "maximum": 2048, "description": "Picture width in pixels (default 800)." },
            "height": { "type": "integer", "minimum": 64, "maximum": 2048, "description": "Picture height in pixels (default 600)." },
            "section_axis": { "type": "string", "enum": ["x", "y", "z"], "description": "Cut both with one plane square to this axis of the first file, to compare inside." },
            "section_at_mm": { "type": "number", "description": "Where the cut is, in millimeters along section_axis." },
            "section_at_fraction": { "type": "number", "minimum": 0, "maximum": 1, "description": "Where the cut is, as a fraction of the first part's extent (default 0.5)." },
            "material": { "type": "string", "enum": ["aluminum", "steel", "stainless", "brass", "copper", "titanium", "abs", "pla", "petg", "nylon", "acetal", "polycarbonate"], "description": "Add a weight row in this material." },
            "density_g_per_cm3": { "type": "number", "exclusiveMinimum": 0, "maximum": 100, "description": "Add a weight row at this density." },
            "units": { "type": "string", "enum": ["mm", "in", "cm", "m", "ft"], "description": "What one unit means in both files, when Glance's reading is wrong." },
            "save_as": { "type": "string", "description": "Also save the picture under this plain file name in the server's --output-dir folder." }
          },
          "required": ["first", "second"],
          "additionalProperties": false
        },
        "annotations": { "readOnlyHint": false, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
      }
    ]
    """);
}
