using System.Numerics;

namespace Glance;

internal sealed class Mesh
{
    public float[] Pos = [];
    public float[]? Nrm;      // per-vertex normals; null means flat shading from screen-space derivatives
    public uint[]? Col;       // per-vertex RGBA (alpha 0 = use the viewer material)
    public uint[]? Idx;       // null means every three vertices form a triangle
    public uint[]? FaceId;    // per triangle: the CAD face it came from (STEP / IGES only)

    public Vector3 Min, Max;
    public string Format = "", Units = "";
    public string FileUnit = "mm";      // what one unit in the file means: mm, cm, m, in or ft. Positions are stored in mm.
    public int UnitSource;              // 0 = stated by the file, 1 = assumed, 2 = chosen by the user
    public bool UnitChoice;             // STL, OBJ and PLY carry no reliable units, so the user may override them; so may a glTF in doubt
    public bool UnitDoubt;              // glTF only: read as meters, as the standard says, but far too large for that to be right
    public bool YUp, FromCache;
    public long FileSize;

    // Filled in by Analysis on a background thread.
    public float[]? EdgeLines;
    public float[]? SmoothNrm;   // crease-aware normals for meshes that arrived without any (STL)
    public double ParseMs;

    // Topology for measuring (also from Analysis). A "feature segment" is a mesh edge on a crease or a CAD face
    // boundary; segments are strung into chains (one chain = one edge the user can click).
    public int[]? Weld;                 // per vertex: the first vertex at the same position
    public int[]? TriAdj;               // per triangle corner: the triangle across that edge, or -1 at a feature edge
    public int[]? SegVerts;             // 2 welded vertex ids per feature segment (same order as EdgeLines)
    public int[]? SegChain;             // per segment: its chain
    public int[]? ChainStart;           // CSR offsets into ChainVerts (length = chains + 1)
    public int[]? ChainVerts;           // ordered vertex ids along each chain
    public bool[]? ChainClosed;
    public int OpenEdges;
    public int[]? TriRegion;            // lazily assigned by Inspect: which face region a triangle belongs to
    public readonly List<Entity> Regions = new();
    public double Area, Volume;
    public bool Closed, Analyzed;

    // An assembly: the named pieces of a multi-part file (glTF nodes, 3MF objects), in the order the file gives them.
    // Null for a model of one piece. How each is shown is the viewer's choice, kept here so that it stays with the
    // model (a compare flip and back keeps it); a new file starts with every part shown.
    public Part[]? Parts;
    public byte[]? PartState;           // per part: 0 shown, 1 see-through, 2 hidden
    public int PartFocus = -1;          // the part shown alone, or -1 for the whole assembly
    public string[]? Groups;            // the groups the file puts its parts in, by name (Part.Group)
    public string[]? StepText;          // what to do in each build step, when the file says (step 1 first)
    public bool[]? PartAway;            // per part: not fitted yet in the build step on screen (AppGuide.cs), so not there at all
    public Vector3[]? PartShift;        // per part: how far from its place it is drawn now, in file axes and mm; null when nothing is moved
    public int[]? PartEdges;            // per part: its first feature segment (Analysis sorts the segments by part); one more at the end

    public int VertexCount => Pos.Length / 3;
    public int TriCount => Idx != null ? Idx.Length / 3 : Pos.Length / 9;

    /// <summary>Is this part drawn solid now, so that clicks and the measuring tools can land on it?</summary>
    public bool PartSolid(int p) => PartFocus >= 0 ? p == PartFocus : (PartAway == null || !PartAway[p]) && (PartState == null || PartState[p] == 0);

    /// <summary>How far from its place a part is drawn now. A part in focus is shown on its own, where it belongs.</summary>
    public Vector3 ShiftOf(int p) => PartShift == null || PartFocus >= 0 ? Vector3.Zero : PartShift[p];

    /// <summary>
    /// The runs of triangles (or, with <paramref name="segments"/>, of feature segments) that can be clicked: those of
    /// the parts drawn solid. The whole mesh as one run when it has no parts.
    /// </summary>
    public List<(int From, int To)> SolidRuns(bool segments = false)
    {
        var runs = new List<(int, int)>();
        int total = segments ? (SegVerts?.Length ?? 0) / 2 : TriCount;
        if (Parts == null || (segments && PartEdges == null)) { runs.Add((0, total)); return runs; }
        for (int p = 0; p < Parts.Length; p++)
        {
            if (!PartSolid(p)) continue;
            int from = segments ? PartEdges![p] : Parts[p].FirstTri, to = segments ? PartEdges![p + 1] : Parts[p].FirstTri + Parts[p].TriCount;
            from = Math.Min(from, total); to = Math.Min(to, total);
            if (to <= from) continue;
            if (runs.Count > 0 && runs[^1].Item2 == from) runs[^1] = (runs[^1].Item1, to);       // neighbours join up
            else runs.Add((from, to));
        }
        return runs;
    }

    /// <summary>The part a triangle belongs to, or -1 when the model has no parts.</summary>
    public int PartOf(int tri)
    {
        if (Parts == null) return -1;
        int lo = 0, hi = Parts.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Parts[mid].FirstTri <= tri) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    Vector3[]? _partBoxes;              // each part's two corners, measured once

    /// <summary>A part's box in the file's own axes, measured from its triangles, where the part belongs.</summary>
    public void PartBounds(int p, out Vector3 min, out Vector3 max)
    {
        if (_partBoxes == null)
        {
            var boxes = new Vector3[Parts!.Length * 2];
            for (int i = 0; i < Parts.Length; i++) MeasurePart(i, out boxes[i * 2], out boxes[i * 2 + 1]);
            _partBoxes = boxes;
        }
        min = _partBoxes[p * 2]; max = _partBoxes[p * 2 + 1];
    }

    void MeasurePart(int p, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue); max = new Vector3(float.MinValue);
        Part part = Parts![p];
        for (int t = part.FirstTri; t < part.FirstTri + part.TriCount; t++)
            for (int k = 0; k < 3; k++) { Vector3 v = P(Corner(t, k)); min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        if (min.X > max.X) { min = Min; max = Max; }
    }

    public int Corner(int tri, int k) => Idx != null ? (int)Idx[tri * 3 + k] : tri * 3 + k;
    public System.Numerics.Vector3 P(int v) => new(Pos[v * 3], Pos[v * 3 + 1], Pos[v * 3 + 2]);

    public void ComputeBounds()
    {
        var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
        float[] p = Pos;
        for (int i = 0; i + 2 < p.Length; i += 3)
        {
            var v = new Vector3(p[i], p[i + 1], p[i + 2]);
            if (float.IsNaN(v.X + v.Y + v.Z) || float.IsInfinity(v.X + v.Y + v.Z)) { p[i] = p[i + 1] = p[i + 2] = 0; continue; }
            min = Vector3.Min(min, v); max = Vector3.Max(max, v);
        }
        if (min.X > max.X) { min = Vector3.Zero; max = Vector3.Zero; }
        Min = min; Max = max;
    }
}

/// <summary>One named piece of an assembly. Its triangles and its vertices are each one unbroken run in the mesh.</summary>
internal sealed class Part
{
    public string Name = "";
    public int FirstTri, TriCount, FirstVert, VertCount;
    public PartGuide? Guide;
    public int Group = -1;              // which of Mesh.Groups it is in, or -1
}

/// <summary>
/// What a file says about putting a part together with the others (glTF "extras"; see README, "Build guides").
/// Distances are in millimeters along the file's own axes.
/// </summary>
internal sealed class PartGuide
{
    public int Step;                    // the build step it is fitted in, or 0
    public Vector3 Explode;             // where it goes when the whole assembly is taken apart
    public Vector3? StepExplode;        // where it waits in its own step, when that is not the same
    public string Hardware = "";        // what to take from the box: "M3 x 10 mm screw"
    public int JoinStep;                // a part of a piece that is built on its own first: the step that piece is fitted in
    public Vector3 JoinExplode;         // where the piece waits in that step

    public Vector3 Waiting => StepExplode ?? Explode;
}

/// <summary>Growable buffers without List&lt;T&gt; overhead.</summary>
internal struct Buf<T> where T : unmanaged
{
    public T[] A; public int N;
    public Buf(int cap) { A = new T[Math.Max(cap, 16)]; N = 0; }
    public void Add(T v)
    {
        if (N == A.Length) Array.Resize(ref A, A.Length * 2);
        A[N++] = v;
    }
    public T[] ToArray() { if (N != A.Length) Array.Resize(ref A, N); return A; }

    /// <summary>Makes sure there is room for <paramref name="extra"/> more items.</summary>
    public void Reserve(int extra)
    {
        long need = (long)N + extra;
        if (need > Array.MaxLength) throw new OutOfMemoryException();
        if (need > A.Length) Array.Resize(ref A, (int)Math.Min(Array.MaxLength, Math.Max(need, (long)A.Length * 2)));
    }
}

/// <summary>
/// Puts the parts of a multi-part file (3MF, PLY, glTF) together into one mesh. Each part arrives as its own
/// vertices and triangle indices with the transform that places it; only the vertices its triangles use are kept.
/// </summary>
internal sealed class MeshBuilder
{
    const int MaxTris = 50_000_000;

    Buf<float> _pos = new(1024), _nrm = new(16);
    Buf<uint> _col = new(16), _idx = new(1024);
    bool _noNormals, _colors;
    readonly List<(string Name, int Tri, int Vert, PartGuide? Guide, int Group)> _parts = new();

    public int TriCount => _idx.N / 3;

    /// <summary>What is added from here on is one named part of an assembly, until the next part begins.</summary>
    public void BeginPart(string name, PartGuide? guide = null, int group = -1)
    {
        if (_parts.Count == 0 && _idx.N > 0) _parts.Add(("", 0, 0, null, -1));          // something came before the first named part
        _parts.Add((name, TriCount, _pos.N / 3, guide, group));
    }

    /// <summary>The parts that hold triangles, named; null when there are fewer than two.</summary>
    Part[]? FinishParts(bool perTriangle)
    {
        var list = new List<Part>();
        for (int i = 0; i < _parts.Count; i++)
        {
            int t0 = _parts[i].Tri, t1 = i + 1 < _parts.Count ? _parts[i + 1].Tri : TriCount;
            int v0 = _parts[i].Vert, v1 = i + 1 < _parts.Count ? _parts[i + 1].Vert : _pos.N / 3;
            if (t1 <= t0) continue;
            list.Add(new Part
            {
                Name = _parts[i].Name.Trim(), FirstTri = t0, TriCount = t1 - t0, Guide = _parts[i].Guide, Group = _parts[i].Group,
                FirstVert = perTriangle ? t0 * 3 : v0, VertCount = perTriangle ? (t1 - t0) * 3 : v1 - v0,
            });
        }
        if (list.Count < 2) return null;
        // Every part gets a name it can be told apart by: unnamed ones are numbered, repeated names counted.
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Name.Length == 0) list[i].Name = $"Part {i + 1}";
            seen[list[i].Name] = seen.GetValueOrDefault(list[i].Name) + 1;
        }
        var count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Part p in list)
            if (seen[p.Name] > 1) { int n = count[p.Name] = count.GetValueOrDefault(p.Name) + 1; p.Name += $" ({n})"; }
        return list.ToArray();
    }

    /// <param name="nrm">Per-vertex normals, or null. One part without them and the whole mesh is shaded like an STL.</param>
    /// <param name="col">Per-vertex colours, or null to give the whole part <paramref name="flat"/> (0 = no colour).</param>
    public void Add(float[] pos, int vcount, float[]? nrm, uint[]? col, uint flat, uint[] idx, int icount, Matrix4x4 m)
    {
        icount -= icount % 3;
        if ((long)TriCount + icount / 3 > MaxTris) throw new InvalidDataException("This model has too many triangles to show.");
        bool move = !m.IsIdentity, flip = move && m.GetDeterminant() < 0;
        Matrix4x4 nm = default;
        if (nrm == null || (move && !(Matrix4x4.Invert(m, out nm)))) _noNormals = true;
        nm = Matrix4x4.Transpose(nm);
        bool normals = !_noNormals, colored = col != null || flat != 0;
        if (colored && !_colors)
        {
            _colors = true;                                  // the parts before this one had none
            _col.Reserve(_pos.N / 3); _col.N = _pos.N / 3;
        }

        int[] map = new int[vcount];
        Array.Fill(map, -1);
        int used = Math.Min(vcount, icount);
        _pos.Reserve(used * 3); _idx.Reserve(icount);
        if (normals) _nrm.Reserve(used * 3);
        if (_colors) _col.Reserve(used);

        for (int k = 0; k + 2 < icount; k += 3)
        {
            uint a = idx[k], b = idx[k + 1], c = idx[k + 2];
            if (a >= (uint)vcount || b >= (uint)vcount || c >= (uint)vcount) continue;      // a triangle that points nowhere
            if (flip) (b, c) = (c, b);                                                      // a mirrored part: keep the outside out
            _idx.Add((uint)Vertex((int)a)); _idx.Add((uint)Vertex((int)b)); _idx.Add((uint)Vertex((int)c));
        }

        int Vertex(int i)
        {
            int j = map[i];
            if (j >= 0) return j;
            j = map[i] = _pos.N / 3;
            var p = new Vector3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
            if (move) p = Vector3.Transform(p, m);
            _pos.Add(p.X); _pos.Add(p.Y); _pos.Add(p.Z);
            if (normals)
            {
                var n = new Vector3(nrm![i * 3], nrm[i * 3 + 1], nrm[i * 3 + 2]);
                if (move) n = Vector3.TransformNormal(n, nm);
                float len = n.Length();
                if (len > 0) n /= len;
                _nrm.Add(n.X); _nrm.Add(n.Y); _nrm.Add(n.Z);
            }
            if (_colors) _col.Add(col != null ? col[i] : flat);
            return j;
        }
    }

    /// <summary>The finished mesh, with every position multiplied by <paramref name="scale"/> (file units to millimeters).</summary>
    public Mesh Finish(float scale)
    {
        float[] p = _pos.A; uint[] ix = _idx.A;
        int n = _idx.N;
        if (scale != 1f) for (int i = 0; i < _pos.N; i++) p[i] *= scale;

        bool normals = !_noNormals && _nrm.N == _pos.N && n > 0;
        for (int i = 0; normals && i < _nrm.N; i += 3)
        {
            float l = _nrm.A[i] * _nrm.A[i] + _nrm.A[i + 1] * _nrm.A[i + 1] + _nrm.A[i + 2] * _nrm.A[i + 2];
            if (!(l > 0.25f)) normals = false;               // blank or broken normals: better none than a black part
        }
        if (normals)
            return new Mesh { Pos = _pos.ToArray(), Nrm = _nrm.ToArray(), Col = _colors ? _col.ToArray() : null, Idx = _idx.ToArray(), Parts = FinishParts(false) };

        // No normals to trust: three vertices of its own for every triangle, exactly like an STL.
        float[] pos = new float[(long)n * 3];
        uint[]? col = _colors ? new uint[n] : null;
        for (int k = 0; k < n; k++)
        {
            int a = (int)ix[k] * 3;
            pos[k * 3] = p[a]; pos[k * 3 + 1] = p[a + 1]; pos[k * 3 + 2] = p[a + 2];
            if (col != null) col[k] = _col.A[ix[k]];
        }
        return new Mesh { Pos = pos, Col = col, Parts = FinishParts(true) };       // the triangles keep their order, so the parts keep their runs
    }
}
