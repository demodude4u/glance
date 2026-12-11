using System.Numerics;

namespace Glance;

/// <summary>What to draw and how: the camera direction, the picture's size, and the extras glance-cli offers.</summary>
internal sealed class Shot
{
    /// <summary>The camera's direction as the viewer gives it (App.cs): yaw about Z, pitch above the ground plane.</summary>
    public float Yaw = Raster.IsoYaw, Pitch = Raster.IsoPitch;

    /// <summary>The picture's size. With <see cref="Height"/> 0 the longer side is <see cref="Width"/> and the picture is cropped to the model (a thumbnail).</summary>
    public int Width = 256, Height;

    public bool Edges = true;

    /// <summary>A section plane per model, in that model's own axes: points with xyz·p + w ≥ 0 are kept. Where the camera looks into the solid through it, the cut is drawn flat and hatched.</summary>
    public Vector4?[]? Clip;

    /// <summary>Two models: each surface is coloured by whether the other model has a surface at the same place (within <see cref="Tolerance"/>, in mm).</summary>
    public bool Compare;
    public float Tolerance;

    /// <summary>False to draw every model in the plain material, ignoring the colours in the file.</summary>
    public bool FileColors = true;

    /// <summary>For a view from below: the viewer's lights and the same lights mirrored top to bottom, whichever lights a
    /// face more, so the undersides are lit rather than in shadow (glance-thumb --overhang).</summary>
    public bool LightFromBelow;

    /// <summary>
    /// The colour of triangle <paramref name="tri"/> (an index into its own model) at one sample: <paramref name="n"/> is
    /// the normal in view space (x right, y up, z towards the viewer, turned to face the viewer), <paramref name="diffuse"/>
    /// the material as the viewer's lights fall on it, before any highlight.
    /// </summary>
    public delegate Vector3 PaintFn(int tri, Vector3 n, Vector3 diffuse);

    /// <summary>Another way to colour the surface (glance-thumb --overhang); null for the viewer's own shading.</summary>
    public PaintFn? Paint;
}

/// <summary>
/// Draws a model the way the viewer shows it (the same camera, lighting and edge lines; see App.cs and the mesh shader
/// in Renderer.cs) on a transparent background, using the processor alone. No graphics driver, no window: the same
/// picture on every PC, and nothing that a session without a desktop, or an odd graphics driver, can upset. Used for
/// Explorer thumbnails (glance-thumb.exe) and for glance-cli's pictures.
///
/// The picture is drawn several times larger than asked for and averaged down, which is what keeps it clean at
/// 32 pixels as well as at 1024.
/// </summary>
internal static unsafe class Raster
{
    // The viewer's default camera (App.cs: Fov, IsoYaw, IsoPitch) and its material on a light background.
    public const float Fov = 0.61f, IsoYaw = -0.96f, IsoPitch = 0.49f;
    const float Rim = 0.05f;
    static readonly Vector3 Material = new(0x70 / 255f, 0x80 / 255f, 0x90 / 255f);          // Slate
    static readonly Vector3 EdgeColor = new(0.05f, 0.06f, 0.08f);
    const float EdgeAlpha = 0.62f;
    static readonly Vector3 L1 = Vector3.Normalize(new(0.45f, 0.65f, 0.62f)), L2 = Vector3.Normalize(new(-0.70f, 0.15f, 0.50f));

    /// <summary>The section's cut face (Golden Amber), and the overlay's colours: first only, second only, both (AppCompare.cs, light theme).</summary>
    public static readonly Vector3 CutColor = new(1.00f, 0.76f, 0.03f);
    public static readonly Vector3 FirstOnly = new(0.05f, 0.34f, 0.80f), SecondOnly = new(1.00f, 0.72f, 0.03f), Shared = new(0.80f, 0.81f, 0.83f);

    /// <summary>Samples along each side of a pixel.</summary>
    public static int Oversampling(int px) => px <= 64 ? 8 : px <= 256 ? 4 : px <= 512 ? 3 : 2;

    /// <summary>
    /// A thumbnail: BGRA bytes, top row first, colour already multiplied by alpha (what Explorer expects). Its longer
    /// side is <paramref name="px"/>; the shorter one is as long as the model needs, no padding.
    /// </summary>
    public static byte[] Draw(Mesh m, int px, out int width, out int height) => Draw([m], new Shot { Width = px }, out width, out height, out _);

    /// <summary>One layer per model: where its vertices fall in the picture, and which of its triangles is nearest at every sample.</summary>
    sealed class Layer
    {
        public Mesh M = null!;
        public Vector3 Rm, Um, Dm;              // the camera's right, up and back directions in this model's own axes
        public float[] Vs = [];                 // per vertex: x, y in samples, 1 / depth
        public float[]? Pc;                     // per vertex: the section plane's value times 1 / depth (it interpolates linearly on screen)
        public Vector4? Clip;
        public float[] Zb = [];                 // per sample: 1 / depth of the nearest surface; 0 where there is none
        public int[] Tb = [];                   // per sample: that triangle, or -1
        public float[]? Nrm;
        public uint[]? Col;
    }

    /// <summary>
    /// The general picture: one model, or two to compare. Returns premultiplied BGRA, top row first.
    /// <paramref name="rightAxis"/> and <paramref name="upAxis"/> are the picture's right and up directions in the first model's axes.
    /// </summary>
    public static byte[] Draw(Mesh[] meshes, Shot shot, out int width, out int height, out (Vector3 Right, Vector3 Up) axes)
    {
        bool crop = shot.Height <= 0;
        int px = crop ? shot.Width : Math.Max(shot.Width, shot.Height);
        int ss = Oversampling(px);

        // ── The camera. View space: x to the right, y up, z towards the viewer. World: Z up, as the viewer shows it. ──
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        for (int l = 0; l < meshes.Length; l++)
        {
            Mesh m = meshes[l];
            Vector3 a = m.Min, b = m.Max;
            if (shot.Clip?[l] is Vector4 cl) Kept(cl, ref a, ref b);                // framed on what the section leaves
            if (m.YUp) (a, b) = (new Vector3(a.X, -b.Z, a.Y), new Vector3(b.X, -a.Z, b.Y));     // world = (x, -z, y)
            min = Vector3.Min(min, a); max = Vector3.Max(max, b);
        }
        Vector3 center = (min + max) / 2, half = (max - min) / 2;
        float radius = half.Length();
        if (!(radius > 0) || float.IsInfinity(radius)) throw new InvalidDataException();

        float cp = MathF.Cos(shot.Pitch), sp = MathF.Sin(shot.Pitch), cy = MathF.Cos(shot.Yaw), sy = MathF.Sin(shot.Yaw);
        Vector3 dir = new(cp * cy, cp * sy, sp), right = new(-sy, cy, 0), up = Vector3.Cross(dir, right);
        float t = MathF.Tan(Fov / 2), dist = 0;
        for (int i = 0; i < 8; i++)
        {
            var rel = new Vector3((i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y, (i & 4) == 0 ? -half.Z : half.Z);
            float z = Vector3.Dot(rel, dir);
            dist = MathF.Max(dist, z + MathF.Max(MathF.Abs(Vector3.Dot(rel, right)), MathF.Abs(Vector3.Dot(rel, up))) / t);
        }
        dist = MathF.Max(dist * 1.22f, radius * 0.01f);
        Vector3 eye = center + dir * dist;
        float er = Vector3.Dot(eye, right), eu = Vector3.Dot(eye, up), ed = Vector3.Dot(eye, dir);
        float near = dist * 1e-4f;
        axes = (Model(right, meshes[0].YUp), Model(up, meshes[0].YUp));

        // ── Every vertex of every model: where it falls in the view, and how far away. ──
        var layers = new Layer[meshes.Length];
        float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
        for (int l = 0; l < meshes.Length; l++)
        {
            Mesh m = meshes[l];
            var L = layers[l] = new Layer { M = m, Rm = Model(right, m.YUp), Um = Model(up, m.YUp), Dm = Model(dir, m.YUp), Clip = shot.Clip?[l] };
            float[] pos = m.Pos;
            int V = m.VertexCount;
            float[] vs = L.Vs = new float[(long)V * 3];
            float[]? pc = L.Pc = L.Clip.HasValue ? new float[V] : null;
            Vector4 cl = L.Clip ?? default;
            for (int i = 0; i < V; i++)
            {
                var p = new Vector3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                float depth = ed - Vector3.Dot(p, L.Dm);
                if (!(depth > near)) depth = near;
                float k = 1 / (depth * t), nx = (Vector3.Dot(p, L.Rm) - er) * k, ny = (Vector3.Dot(p, L.Um) - eu) * k;
                vs[i * 3] = nx; vs[i * 3 + 1] = ny; vs[i * 3 + 2] = 1 / depth;
                if (pc != null)
                {
                    float side = cl.X * p.X + cl.Y * p.Y + cl.Z * p.Z + cl.W;
                    pc[i] = side / depth;
                    if (side < 0) continue;                                          // cut away: not part of the frame
                }
                if (nx < x0) x0 = nx; if (nx > x1) x1 = nx; if (ny < y0) y0 = ny; if (ny > y1) y1 = ny;
            }
            if (pc == null) continue;
            // Where the section plane crosses the triangles: the outline of the cut face belongs in the frame too.
            for (int tri = 0; tri < m.TriCount; tri++)
            {
                Corners(m, tri, out int a, out int b, out int c);
                foreach (var (u, v) in (ReadOnlySpan<(int, int)>)[(a, b), (b, c), (c, a)])
                {
                    if ((pc[u] < 0) == (pc[v] < 0)) continue;
                    var pu = new Vector3(pos[u * 3], pos[u * 3 + 1], pos[u * 3 + 2]); var pv = new Vector3(pos[v * 3], pos[v * 3 + 1], pos[v * 3 + 2]);
                    float su = Vector3.Dot(new Vector3(cl.X, cl.Y, cl.Z), pu) + cl.W, sv = Vector3.Dot(new Vector3(cl.X, cl.Y, cl.Z), pv) + cl.W;
                    Vector3 p = pu + (pv - pu) * (su / (su - sv));
                    float depth = MathF.Max(ed - Vector3.Dot(p, L.Dm), near);
                    float k = 1 / (depth * t), nx = (Vector3.Dot(p, L.Rm) - er) * k, ny = (Vector3.Dot(p, L.Um) - eu) * k;
                    if (nx < x0) x0 = nx; if (nx > x1) x1 = nx; if (ny < y0) y0 = ny; if (ny > y1) y1 = ny;
                }
            }
        }
        float bw = x1 - x0, bh = y1 - y0, big = MathF.Max(bw, bh);
        if (!(big > 0) || float.IsInfinity(big)) throw new InvalidDataException();

        // ── The frame: a thumbnail is the model's own outline, as large as the picture allows, with room for an edge
        //    line around it; a picture of a given size has the model centred in it with a margin. ──
        float pad, scale;
        if (crop)
        {
            pad = ss * 1.25f; scale = (px * ss - 2 * pad) / big;
            width = Math.Clamp((int)MathF.Ceiling((bw * scale + 2 * pad) / ss), 1, px);
            height = Math.Clamp((int)MathF.Ceiling((bh * scale + 2 * pad) / ss), 1, px);
        }
        else
        {
            width = shot.Width; height = shot.Height;
            pad = MathF.Max(ss * 1.25f, MathF.Min(width, height) * ss * 0.05f);
            scale = MathF.Min((width * ss - 2 * pad) / MathF.Max(bw, 1e-12f), (height * ss - 2 * pad) / MathF.Max(bh, 1e-12f));
        }
        int W = width * ss, H = height * ss;
        float mx = (x0 + x1) / 2, my = (y0 + y1) / 2, ox = W / 2f, oy = H / 2f;
        foreach (Layer L in layers)
        {
            float[] vs = L.Vs;
            for (int i = 0; i < L.M.VertexCount; i++)
            {
                vs[i * 3] = (vs[i * 3] - mx) * scale + ox;
                vs[i * 3 + 1] = oy - (vs[i * 3 + 1] - my) * scale;
            }
            Fill(L, W, H);
            L.Nrm = L.M.Nrm ?? L.M.SmoothNrm;
            L.Col = shot.Compare || !shot.FileColors ? null : Legible(L.M.Col);
        }

        // ── What is nearest at every sample, over all the models. One model: its own buffers. ──
        float[] zb = layers[0].Zb; int[] tb = layers[0].Tb;
        byte[]? owner = null;
        if (layers.Length > 1)
        {
            zb = (float[])zb.Clone(); tb = (int[])tb.Clone(); owner = new byte[zb.Length];
            for (int l = 1; l < layers.Length; l++)
            {
                float[] z2 = layers[l].Zb; int[] t2 = layers[l].Tb;
                for (long s = 0; s < zb.Length; s++)
                    if (z2[s] > zb[s]) { zb[s] = z2[s]; tb[s] = t2[s]; owner[s] = (byte)l; }
            }
        }

        // ── Edge lines, where the mesh analysis found any: over the surface they belong to, hidden behind nearer ones. ──
        byte[]? cov = null;
        if (shot.Edges && px >= 40)
            foreach (Layer L in layers)
                if (L.M.EdgeLines is { Length: >= 6 })
                {
                    cov ??= new byte[(long)W * H];
                    Lines(L);
                }

        // ── Light every sample that shows something and average the samples of each pixel. ──
        // Within one pixel a triangle is lit once, at the first of its samples, and the result reused for the others
        // (what a graphics card's multisampling does): the outline stays as smooth, at a fraction of the work.
        byte[] image = new byte[(long)width * height * 4];
        float per = 255f / (ss * ss);
        int flatTri = -1; Layer? flatLayer = null; Vector3 flatN = default;
        int* seenTri = stackalloc int[4];
        Vector3* seenLit = stackalloc Vector3[4];
        float hatch = MathF.Max(6, px / 80f) * ss;                          // the hatching's period: the viewer's 10 pixels at 800
        for (int Y = 0; Y < height; Y++)
        for (int X = 0; X < width; X++)
        {
            float r = 0, g = 0, b = 0, alpha = 0;
            int seen = 0, next = 0;
            for (int j = Y * ss; j < Y * ss + ss; j++)
            for (int i = X * ss; i < X * ss + ss; i++)
            {
                long at = (long)j * W + i;
                int tri = tb[at];
                bool line = cov != null && cov[at] != 0;
                if (tri < 0)
                {
                    if (line) { r += EdgeColor.X * EdgeAlpha; g += EdgeColor.Y * EdgeAlpha; b += EdgeColor.Z * EdgeAlpha; alpha += EdgeAlpha; }
                    continue;
                }
                int l = owner != null ? owner[at] : 0;
                int key = tri * 2 + l;
                int hit = 0;
                while (hit < seen && seenTri[hit] != key) hit++;
                if (hit == seen)
                {
                    if (seen < 4) seen++; else { hit = next; next = (next + 1) & 3; }
                    seenTri[hit] = key; seenLit[hit] = Shade(layers[l], tri, i + 0.5f, j + 0.5f, owner != null ? Agreement(l, at) : (Vector3?)null);
                }
                Vector3 c = seenLit[hit];
                if (c.X < 0)                                                 // the cut face: flat and hatched, as in the viewer
                    c = CutColor * ((i + j) % hatch < hatch / 2 ? 0.86f : 1f);
                if (line) c += (EdgeColor - c) * EdgeAlpha;
                r += c.X; g += c.Y; b += c.Z; alpha += 1;
            }
            if (alpha <= 0) continue;
            long o = ((long)Y * width + X) * 4;
            image[o] = (byte)(b * per + 0.5f); image[o + 1] = (byte)(g * per + 0.5f); image[o + 2] = (byte)(r * per + 0.5f);
            image[o + 3] = (byte)(alpha * per + 0.5f);
        }
        return image;

        // ───────────────────────── helpers ─────────────────────────

        // Comparing: the colour of a surface of model l at this sample. The other model agrees when one of its surfaces
        // is as near as the tolerance at this sample or one beside it (the two are rarely cut into triangles alike).
        Vector3 Agreement(int l, long at)
        {
            // On a steep surface neighbouring samples differ in depth by more than the tolerance; when the other model's
            // surface around this sample lies both in front of and behind this one, the two cross here: the same surface.
            Layer other = layers[1 - l];
            float mine = 1 / zb[at], lo = float.MaxValue, hi = float.MinValue;
            long row = at / W, col = at % W;
            for (long dj = -1; dj <= 1; dj++)
            for (long di = -1; di <= 1; di++)
            {
                long r2 = row + dj, c2 = col + di;
                if (r2 < 0 || r2 >= H || c2 < 0 || c2 >= W) continue;
                float z = other.Zb[r2 * W + c2];
                if (!(z > 0)) continue;
                float d = 1 / z;
                if (MathF.Abs(d - mine) <= shot.Tolerance) return Shared;
                lo = MathF.Min(lo, d); hi = MathF.Max(hi, d);
            }
            if (lo < mine && hi > mine && hi - lo < shot.Tolerance * 20) return Shared;
            return l == 0 ? FirstOnly : SecondOnly;
        }

        void Lines(Layer L)
        {
            float[] el = L.M.EdgeLines!;
            float lineHalf = Math.Clamp(px / 256f, 0.55f, 1.5f) * 1.1f * ss / 2;
            float flat = radius * 0.004f, steepest = radius * 0.06f, steep = 0;
            int steepTri = -1; int steepLayer = -1;
            Vector4 cl = L.Clip ?? default;
            for (int s = 0; s + 5 < el.Length; s += 6)
            {
                if (!Project(L, el, s, out float ax, out float ay, out float az) || !Project(L, el, s + 3, out float bx, out float by, out float bz)) continue;
                float ca = 0, cb = 0;
                if (L.Clip.HasValue)
                {
                    ca = cl.X * el[s] + cl.Y * el[s + 1] + cl.Z * el[s + 2] + cl.W;
                    cb = cl.X * el[s + 3] + cl.Y * el[s + 4] + cl.Z * el[s + 5] + cl.W;
                    if (ca < 0 && cb < 0) continue;
                }
                float dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
                bool wide = MathF.Abs(dx) >= MathF.Abs(dy);
                float along = wide ? dx : dy, across = wide ? dy : dx;
                float slope = MathF.Abs(along) > 1e-6f ? across / along : 0;
                float reach = lineHalf * MathF.Sqrt(1 + slope * slope) + 1;
                float a0 = wide ? ax : ay, a1 = wide ? bx : by, c0 = wide ? ay : ax;
                int from = Math.Max(0, (int)MathF.Floor(MathF.Min(a0, a1) - lineHalf)), to = Math.Min((wide ? W : H) - 1, (int)MathF.Ceiling(MathF.Max(a0, a1) + lineHalf));
                for (int u = from; u <= to; u++)
                {
                    float mid = c0 + (Math.Clamp(u + 0.5f, MathF.Min(a0, a1), MathF.Max(a0, a1)) - a0) * slope;
                    int lo = Math.Max(0, (int)MathF.Floor(mid - reach)), hi = Math.Min((wide ? H : W) - 1, (int)MathF.Ceiling(mid + reach));
                    for (int v = lo; v <= hi; v++)
                    {
                        int x = wide ? u : v, y = wide ? v : u;
                        float qx = x + 0.5f - ax, qy = y + 0.5f - ay;
                        float f = len2 > 0 ? Math.Clamp((qx * dx + qy * dy) / len2, 0, 1) : 0;
                        float rx = qx - f * dx, ry = qy - f * dy;
                        if (rx * rx + ry * ry > lineHalf * lineHalf) continue;
                        if (L.Clip.HasValue && ca + f * (cb - ca) < 0) continue;            // on the side the section cut away
                        long at = (long)y * W + x;
                        if (cov![at] != 0) continue;
                        float surface = zb[at];
                        if (surface > 0 && L.Clip.HasValue && Inside(layers[owner != null ? owner[at] : 0], tb[at], x + 0.5f, y + 0.5f))
                            continue;                                                // behind the cut face, which hides everything
                        if (surface > 0)
                        {
                            // As far behind the surface as the surface itself recedes across the width of the line, and no further.
                            float lineDepth = 1 / (az + f * (bz - az)), depth = 1 / surface;
                            if (lineDepth > depth + flat)
                            {
                                int tri = tb[at], sl = owner != null ? owner[at] : 0;
                                if (tri != steepTri || sl != steepLayer) { steepTri = tri; steepLayer = sl; steep = Steepness(layers[sl], tri); }
                                if (lineDepth > depth + flat + MathF.Min(steepest, steep * depth * depth * (lineHalf + 1))) continue;
                            }
                        }
                        cov[at] = 1;
                    }
                }
            }
        }

        bool Project(Layer L, float[] line, int o, out float x, out float y, out float iz)
        {
            var p = new Vector3(line[o], line[o + 1], line[o + 2]);
            float depth = ed - Vector3.Dot(p, L.Dm);
            x = y = iz = 0;
            if (!(depth > near)) return false;
            float k = 1 / (depth * t);
            x = ((Vector3.Dot(p, L.Rm) - er) * k - mx) * scale + ox;
            y = oy - ((Vector3.Dot(p, L.Um) - eu) * k - my) * scale;
            iz = 1 / depth;
            return !float.IsNaN(x + y);
        }

        // The direction from a sample towards the viewer, in view space.
        Vector3 ViewAt(float sxp, float syp) => Vector3.Normalize(new Vector3(-((sxp - ox) / scale + mx) * t, -((oy - syp) / scale + my) * t, 1));

        // A triangle seen from behind (its winding says so) is seen from inside the solid: through the section cut.
        bool Inside(Layer L, int tri, float sxp, float syp)
        {
            Corners(L.M, tri, out int a, out int b, out int c);
            float[] pos = L.M.Pos;
            var pa = new Vector3(pos[a * 3], pos[a * 3 + 1], pos[a * 3 + 2]);
            var fn = Vector3.Cross(new Vector3(pos[b * 3], pos[b * 3 + 1], pos[b * 3 + 2]) - pa, new Vector3(pos[c * 3], pos[c * 3 + 1], pos[c * 3 + 2]) - pa);
            return Vector3.Dot(new Vector3(Vector3.Dot(fn, L.Rm), Vector3.Dot(fn, L.Um), Vector3.Dot(fn, L.Dm)), ViewAt(sxp, syp)) < 0;
        }

        // How fast 1/depth changes across a triangle, per sample.
        static float Steepness(Layer L, int tri)
        {
            Corners(L.M, tri, out int a, out int b, out int c);
            float[] vs = L.Vs;
            float ux = vs[b * 3] - vs[a * 3], uy = vs[b * 3 + 1] - vs[a * 3 + 1], uz = vs[b * 3 + 2] - vs[a * 3 + 2];
            float wx = vs[c * 3] - vs[a * 3], wy = vs[c * 3 + 1] - vs[a * 3 + 1], wz = vs[c * 3 + 2] - vs[a * 3 + 2];
            float nz = ux * wy - uy * wx;
            if (MathF.Abs(nz) < 1e-12f) return float.MaxValue;
            float gx = (uy * wz - uz * wy) / nz, gy = (uz * wx - ux * wz) / nz;
            return MathF.Sqrt(gx * gx + gy * gy);
        }

        // The viewer's mesh shader (Renderer.cs, the plain shaded style), one sample at a time. A sample that looks into
        // the solid through the section cut comes back as -1 (drawn as the cut face).
        Vector3 Shade(Layer L, int tri, float sxp, float syp, Vector3? tint)
        {
            Corners(L.M, tri, out int a, out int b, out int c);
            float[] vs = L.Vs, pos = L.M.Pos;
            float ax = vs[a * 3], ay = vs[a * 3 + 1], bx = vs[b * 3], by = vs[b * 3 + 1], cx = vs[c * 3], cyy = vs[c * 3 + 1];
            float area = (bx - ax) * (cyy - ay) - (cx - ax) * (by - ay);
            float wa = 1f / 3, wb = 1f / 3, wc = 1f / 3;
            if (MathF.Abs(area) > 1e-12f)
            {
                wa = ((bx - sxp) * (cyy - syp) - (cx - sxp) * (by - syp)) / area;
                wb = ((cx - sxp) * (ay - syp) - (ax - sxp) * (cyy - syp)) / area;
                wc = 1 - wa - wb;
                // Weights measured on the screen, corrected for perspective.
                wa *= vs[a * 3 + 2]; wb *= vs[b * 3 + 2]; wc *= vs[c * 3 + 2];
                float sum = wa + wb + wc;
                if (MathF.Abs(sum) > 1e-20f) { wa /= sum; wb /= sum; wc /= sum; } else wa = wb = wc = 1f / 3;
            }
            var view = ViewAt(sxp, syp);
            if (L.Clip.HasValue && Inside(L, tri, sxp, syp)) return new Vector3(-1);

            Vector3 n = default;
            float[]? nrm = L.Nrm;
            if (nrm != null)
            {
                var mn = new Vector3(nrm[a * 3], nrm[a * 3 + 1], nrm[a * 3 + 2]) * wa + new Vector3(nrm[b * 3], nrm[b * 3 + 1], nrm[b * 3 + 2]) * wb
                    + new Vector3(nrm[c * 3], nrm[c * 3 + 1], nrm[c * 3 + 2]) * wc;
                n = new Vector3(Vector3.Dot(mn, L.Rm), Vector3.Dot(mn, L.Um), Vector3.Dot(mn, L.Dm));
            }
            if (!(n.LengthSquared() > 1e-12f))
            {
                if (tri != flatTri || L != flatLayer)
                {
                    var pa = new Vector3(pos[a * 3], pos[a * 3 + 1], pos[a * 3 + 2]);
                    var fn = Vector3.Cross(new Vector3(pos[b * 3], pos[b * 3 + 1], pos[b * 3 + 2]) - pa, new Vector3(pos[c * 3], pos[c * 3 + 1], pos[c * 3 + 2]) - pa);
                    flatN = new Vector3(Vector3.Dot(fn, L.Rm), Vector3.Dot(fn, L.Um), Vector3.Dot(fn, L.Dm));
                    flatTri = tri; flatLayer = L;
                }
                n = flatN;
                if (!(n.LengthSquared() > 0)) n = Vector3.UnitZ;
            }
            n = Vector3.Normalize(n);
            if (Vector3.Dot(n, view) < 0) n = -n;

            Vector3 basis = tint ?? Material;
            if (L.Col is uint[] col)
            {
                Vector4 k = Rgba(col[a]) * wa + Rgba(col[b]) * wb + Rgba(col[c]) * wc;
                basis += (new Vector3(k.X, k.Y, k.Z) - basis) * Math.Clamp(k.W, 0, 1);
            }
            float key = MathF.Max(Vector3.Dot(n, L1), 0), fill = MathF.Max(Vector3.Dot(n, L2), 0), sky = n.Y * 0.5f + 0.5f;
            float light = 0.40f + 0.16f * sky + 0.52f * key + 0.14f * fill;
            if (shot.LightFromBelow)
            {
                // The same lights mirrored top to bottom as well: a face pointing down gets what one pointing up would.
                var mn = new Vector3(n.X, -n.Y, n.Z);
                light = MathF.Max(light, 0.40f + 0.16f * (mn.Y * 0.5f + 0.5f) + 0.52f * MathF.Max(Vector3.Dot(mn, L1), 0) + 0.14f * MathF.Max(Vector3.Dot(mn, L2), 0));
            }
            Vector3 diffuse = basis * light;
            if (shot.Paint != null) return Vector3.Clamp(shot.Paint(tri, n, diffuse), Vector3.Zero, Vector3.One);
            float s = MathF.Max(Vector3.Dot(n, Vector3.Normalize(L1 + view)), 0);
            float s8 = s * s; s8 *= s8; s8 *= s8;                       // s^8
            float s16 = s8 * s8, s32 = s16 * s16;
            float spec = s32 * s16 * s8 * 0.16f;                         // s^56
            float f = 1 - MathF.Max(Vector3.Dot(n, view), 0);
            float fres = f * f * f * f * Rim;
            Vector3 lit = diffuse + new Vector3(spec + fres);
            return Vector3.Clamp(lit, Vector3.Zero, Vector3.One);
        }
    }

    static void Corners(Mesh m, int tri, out int a, out int b, out int c)
    {
        uint[]? idx = m.Idx;
        if (idx != null) { a = (int)idx[tri * 3]; b = (int)idx[tri * 3 + 1]; c = (int)idx[tri * 3 + 2]; }
        else { a = tri * 3; b = a + 1; c = a + 2; }
    }

    /// <summary>Which triangle is nearest at every sample. Whole-number arithmetic, so neighbours never leave a gap.</summary>
    static void Fill(Layer L, int W, int H)
    {
        float[] zb = L.Zb = new float[(long)W * H];
        int[] tb = L.Tb = new int[(long)W * H];
        Array.Fill(tb, -1);
        int T = L.M.TriCount;
        bool clipped = L.Pc != null;
        fixed (float* pv = L.Vs, pz = zb, pp = L.Pc)
        fixed (int* pt = tb)
        fixed (uint* pi = L.M.Idx)
        {
            for (int tri = 0; tri < T; tri++)
            {
                int a, b, c;
                if (pi != null) { a = (int)pi[tri * 3]; b = (int)pi[tri * 3 + 1]; c = (int)pi[tri * 3 + 2]; }
                else { a = tri * 3; b = a + 1; c = a + 2; }
                float* A = pv + (long)a * 3, B = pv + (long)b * 3, C = pv + (long)c * 3;
                int ax = Fix(A[0]), ay = Fix(A[1]), bx = Fix(B[0]), by = Fix(B[1]), cx = Fix(C[0]), cyy = Fix(C[1]);
                float az = A[2], bz = B[2], cz = C[2];
                float pa = 0, pb = 0, pcc = 0;
                if (clipped)
                {
                    pa = pp[a]; pb = pp[b]; pcc = pp[c];
                    if (pa < 0 && pb < 0 && pcc < 0) continue;                      // wholly on the side the section cut away
                }
                long area = (long)(bx - ax) * (cyy - ay) - (long)(by - ay) * (cx - ax);
                if (area == 0) continue;
                // With a section, a triangle seen from behind is the inside of the solid (drawn as the cut face). Where it
                // lies on another body's front face (two parts that touch), the front face has to win, not flicker with it.
                if (clipped && area > 0) { az *= 1 - 2e-5f; bz *= 1 - 2e-5f; cz *= 1 - 2e-5f; }
                if (area < 0) { (bx, cx) = (cx, bx); (by, cyy) = (cyy, by); (bz, cz) = (cz, bz); (pb, pcc) = (pcc, pb); area = -area; }
                bool cut = clipped && (pa < 0 || pb < 0 || pcc < 0);

                int minX = Math.Min(ax, Math.Min(bx, cx)), maxX = Math.Max(ax, Math.Max(bx, cx));
                int minY = Math.Min(ay, Math.Min(by, cyy)), maxY = Math.Max(ay, Math.Max(by, cyy));
                int i0 = Math.Max(0, (minX + 7) >> 4), i1 = Math.Min(W - 1, (maxX - 8) >> 4);
                int j0 = Math.Max(0, (minY + 7) >> 4), j1 = Math.Min(H - 1, (maxY - 8) >> 4);
                if (i0 > i1 || j0 > j1) continue;

                // Edge functions at the first sample centre; a sample exactly on an edge belongs to one side only.
                long sx = i0 * 16 + 8, syy = j0 * 16 + 8;
                long dxAB = bx - ax, dyAB = by - ay, dxBC = cx - bx, dyBC = cyy - by, dxCA = ax - cx, dyCA = ay - cyy;
                long eAB = dxAB * (syy - ay) - dyAB * (sx - ax) - (Inclusive(dxAB, dyAB) ? 0 : 1);
                long eBC = dxBC * (syy - by) - dyBC * (sx - bx) - (Inclusive(dxBC, dyBC) ? 0 : 1);
                long eCA = dxCA * (syy - cyy) - dyCA * (sx - cx) - (Inclusive(dxCA, dyCA) ? 0 : 1);
                // Row by row, only the run of samples that lies inside all three edges is visited: a long thin triangle
                // (CAD files are full of them) costs what it covers, not what its bounding box covers.
                double inv = 1.0 / area;
                long stepAB = -dyAB * 16, stepBC = -dyBC * 16, stepCA = -dyCA * 16;       // one sample to the right
                double zStep = (stepBC * (double)az + stepCA * (double)bz + stepAB * (double)cz) * inv;
                if (i1 - i0 < 6 || cut)
                {
                    // Narrow (most triangles of a dense mesh, and upright slivers): quicker to try each sample than to work
                    // out the run. Also every triangle the section plane crosses, which is tested sample by sample.
                    for (int j = j0; j <= j1; j++, eAB += dxAB * 16, eBC += dxBC * 16, eCA += dxCA * 16)
                    {
                        long wAB = eAB, wBC = eBC, wCA = eCA;
                        long row = (long)j * W;
                        for (int i = i0; i <= i1; i++, wAB += stepAB, wBC += stepBC, wCA += stepCA)
                        {
                            if ((wAB | wBC | wCA) < 0) continue;
                            float z = (float)((wBC * (double)az + wCA * (double)bz + wAB * (double)cz) * inv);
                            if (z > pz[row + i])
                            {
                                if (cut && wBC * (double)pa + wCA * (double)pb + wAB * (double)pcc < 0) continue;
                                pz[row + i] = z; pt[row + i] = tri;
                            }
                        }
                    }
                    continue;
                }
                for (int j = j0; j <= j1; j++, eAB += dxAB * 16, eBC += dxBC * 16, eCA += dxCA * 16)
                {
                    int lo = 0, hi = i1 - i0;
                    Clip(eAB, stepAB, ref lo, ref hi); Clip(eBC, stepBC, ref lo, ref hi); Clip(eCA, stepCA, ref lo, ref hi);
                    if (lo > hi) continue;
                    double z = ((eBC + stepBC * lo) * (double)az + (eCA + stepCA * lo) * (double)bz + (eAB + stepAB * lo) * (double)cz) * inv;
                    float* zr = pz + (long)j * W + i0 + lo;
                    int* tr = pt + (long)j * W + i0 + lo;
                    for (int n = hi - lo; n >= 0; n--, z += zStep, zr++, tr++)
                        if ((float)z > *zr) { *zr = (float)z; *tr = tri; }
                }
            }
        }
    }

    /// <summary>
    /// The file's own colours, unless every one of them is black or nearly so. Some files (IGES above all) carry
    /// "no colour" as black; the viewer shows that as it is and lets the user switch to a material, but a thumbnail
    /// cannot be switched, and a black shape shows nothing of the part. Such a model gets the default material.
    /// </summary>
    static uint[]? Legible(uint[]? col)
    {
        if (col == null) return null;
        foreach (uint c in col)
            if (c >> 24 != 0 && ((c & 255) > 44 || ((c >> 8) & 255) > 44 || ((c >> 16) & 255) > 44)) return col;
        return null;
    }

    /// <summary>Narrows a model's box to the side of an axis-aligned section plane that is kept.</summary>
    static void Kept(Vector4 cl, ref Vector3 a, ref Vector3 b)
    {
        if (cl.X < -0.5f) b.X = MathF.Min(b.X, cl.W); else if (cl.X > 0.5f) a.X = MathF.Max(a.X, -cl.W);
        if (cl.Y < -0.5f) b.Y = MathF.Min(b.Y, cl.W); else if (cl.Y > 0.5f) a.Y = MathF.Max(a.Y, -cl.W);
        if (cl.Z < -0.5f) b.Z = MathF.Min(b.Z, cl.W); else if (cl.Z > 0.5f) a.Z = MathF.Max(a.Z, -cl.W);
    }

    static Vector3 Model(Vector3 world, bool yUp) => yUp ? new Vector3(world.X, world.Z, -world.Y) : world;

    static Vector4 Rgba(uint c) => new Vector4(c & 255, (c >> 8) & 255, (c >> 16) & 255, c >> 24) * (1f / 255);

    /// <summary>Sample coordinates in sixteenths, the grid the triangle edges are measured on.</summary>
    static int Fix(float v) => (int)MathF.Round(Math.Clamp(v, -1e6f, 1e6f) * 16);

    static bool Inclusive(long dx, long dy) => dy > 0 || (dy == 0 && dx < 0);

    /// <summary>
    /// Narrows lo..hi to the steps k for which an edge function stays at or above zero: it is <paramref name="e"/> at k = 0
    /// and grows by <paramref name="step"/> with each k. Leaves lo above hi when there are none.
    /// </summary>
    static void Clip(long e, long step, ref int lo, ref int hi)
    {
        if (step > 0)
        {
            if (e < 0) { long first = (-e + step - 1) / step; if (first > lo) lo = first > int.MaxValue ? int.MaxValue : (int)first; }
        }
        else if (e < 0) lo = int.MaxValue;
        else if (step < 0) { long last = e / -step; if (last < hi) hi = (int)last; }
    }
}
