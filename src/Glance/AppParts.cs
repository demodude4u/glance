using System.Numerics;

namespace Glance;

/// <summary>
/// Assemblies: a model whose file names its pieces (the nodes of a glTF, the objects of a 3MF) gets a list of them,
/// top right. A click on a part steps it from shown to see-through to hidden and back; Focus shows one part on its
/// own, framed, and Back (or Esc) returns to the assembly exactly as it was, with the same parts showing and the same
/// view. A model of one piece has no list and no Parts button.
///
/// How each part is shown lives on the mesh (<see cref="Mesh.PartState"/>, <see cref="Mesh.PartFocus"/>), so the
/// renderer, the picking and the measuring tools all read the same thing: hidden and see-through parts are not drawn
/// solid and cannot be clicked. A new file starts with every part shown; a reload of the same file keeps the parts
/// as they were, matched by name.
/// </summary>
internal static unsafe partial class App
{
    static int _partsScroll;                // the first row of the list that is on screen
    static bool _partsOver;                 // the mouse was over the card when it last moved
    static (float X, float Y, float W, float H) _partsCard;
    static Cam _focusBack;                  // the view of the assembly before a part was focused
    static Matrix4x4 _focusOrient;

    const int ActParts = 60, ActPartsClose = 61, ActShowAll = 62, ActFocusBack = 63, ActFocusPrev = 64, ActFocusNext = 65, ActPartsCard = 69;
    const int ActPartRow = 1_000_000, ActPartFocus = 2_000_000;        // plus the part's number

    static bool HasParts => _mesh?.Parts != null;
    static bool Focused => _mesh is { PartFocus: >= 0, Parts: not null };
    static bool PartsListOpen => Settings.Option("parts.list", 1) == 1;

    // ───────────────────────── Changing what is shown ─────────────────────────

    static byte[] States(Mesh m) => m.PartState ??= new byte[m.Parts!.Length];

    static readonly string[] StateNames = ["shown", "see-through", "hidden"];

    static void CyclePart(int p)
    {
        Mesh? m = _mesh;
        if (m?.Parts == null || (uint)p >= (uint)m.Parts.Length) return;
        byte[] st = States(m);
        st[p] = (byte)((st[p] + 1) % 3);
        PartsChanged();
        Toast($"{m.Parts[p].Name}  ·  {StateNames[st[p]]}{(m.PartAway != null && m.PartAway[p] ? $", from step {m.Parts[p].Guide?.Step}" : "")}", 1.4f);
    }

    static void ShowAllParts()
    {
        if (_mesh?.PartState == null) return;
        Array.Clear(_mesh.PartState);
        PartsChanged();
        Toast("Every part shown", 1.4f);
    }

    /// <summary>What can be clicked has changed: a measurement on a part that went away goes with it.</summary>
    static void PartsChanged()
    {
        ClearMeasure();
        _hoverDirty = _measure || _layFlat;
        Invalidate();
    }

    static void TogglePartsList()
    {
        if (_mesh == null) return;
        if (!HasParts) { Toast("This model is a single part"); return; }
        if (Focused) { EndFocus(); return; }
        Settings.SetOption("parts.list", PartsListOpen ? 0 : 1);
        if (Comparing && PartsListOpen) Toast("The parts list comes back when the compare is closed", 2.4f);
    }

    // ───────────────────────── Focus ─────────────────────────

    /// <summary>Shows one part on its own, framed. The view of the assembly is kept to come back to.</summary>
    static void FocusPart(int p)
    {
        Mesh? m = _mesh;
        if (m?.Parts == null || (uint)p >= (uint)m.Parts.Length || Comparing) return;
        if (m.PartFocus < 0) { _focusBack = _goal; _focusOrient = _orient; }
        m.PartFocus = p;
        _spin = false; _velYaw = _velPitch = 0; _layFlat = false;
        _goal = FitCam(_goal.Yaw, _goal.Pitch);
        PartsChanged();
        Toast($"{m.Parts[p].Name}  ·  Esc goes back to the assembly", 2.2f);
    }

    static void StepFocus(int dir)
    {
        Mesh? m = _mesh;
        if (m?.Parts == null || m.PartFocus < 0) return;
        FocusPart(((m.PartFocus + dir) % m.Parts.Length + m.Parts.Length) % m.Parts.Length);
    }

    /// <summary>Back to the whole assembly: the parts as they were set, and the view it had before the focus.</summary>
    static void EndFocus(bool say = true)
    {
        Mesh? m = _mesh;
        if (m == null || m.PartFocus < 0) return;
        m.PartFocus = -1;
        _layFlat = false;
        if (_orient != _focusOrient) SetOrientation(_focusOrient);       // a part laid flat or turned: the assembly stands as it did
        _goal = _focusBack; _spin = false; _velYaw = _velPitch = 0;
        PartsChanged();
        if (say) Toast("The whole assembly", 1.4f);
    }

    /// <summary>The box the camera frames: the focused part's, or the whole model's (world axes).</summary>
    static void FramedBox(out Vector3 lo, out Vector3 hi)
    {
        if (Focused && !Comparing) { PartWorldBox(_mesh!, _mesh!.PartFocus, _orient, out lo, out hi); return; }
        lo = _wMin; hi = _wMax;
    }

    static void PartWorldBox(Mesh m, int p, Matrix4x4 orient, out Vector3 lo, out Vector3 hi)
    {
        m.PartBounds(p, out Vector3 a, out Vector3 b);
        lo = new Vector3(float.MaxValue); hi = new Vector3(float.MinValue);
        for (int i = 0; i < 8; i++)
        {
            var v = Vector3.Transform(new Vector3((i & 1) == 0 ? a.X : b.X, (i & 2) == 0 ? a.Y : b.Y, (i & 4) == 0 ? a.Z : b.Z), orient);
            lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v);
        }
    }

    /// <summary>
    /// In focus, the size read-out, the bounding box and the copied size are the part's: in the file's own axes, or as
    /// it stands when the model has been turned. False outside focus.
    /// </summary>
    static bool FocusBox(out Vector3 lo, out Vector3 hi, out bool world)
    {
        world = _customOrient; lo = hi = default;
        if (!Focused || Comparing) return false;
        if (world) PartWorldBox(_mesh!, _mesh!.PartFocus, _orient, out lo, out hi);
        else _mesh!.PartBounds(_mesh.PartFocus, out lo, out hi);
        return true;
    }

    /// <summary>A new model is on screen. A reload of the same file keeps its parts as they were, matched by name.</summary>
    static void PartsLoaded(Mesh? old, Mesh m, bool reload)
    {
        _partsScroll = reload ? _partsScroll : 0;
        ListLoaded(reload);                     // its groups (AppPartsList.cs)
        GuideLoaded(reload);
        if (!reload || old?.Parts == null || m.Parts == null) return;
        var byName = new Dictionary<string, int>();
        for (int i = 0; i < m.Parts.Length; i++) byName.TryAdd(m.Parts[i].Name, i);
        if (old.PartState != null)
            for (int i = 0; i < old.Parts.Length; i++)
                if (old.PartState[i] != 0 && byName.TryGetValue(old.Parts[i].Name, out int j)) States(m)[j] = old.PartState[i];
        if (old.PartFocus >= 0)
        {
            if (byName.TryGetValue(old.Parts[old.PartFocus].Name, out int f)) m.PartFocus = f;
            else _goal = _focusBack;                                     // the focused part is gone: back to the assembly
        }
    }

    // ───────────────────────── Drawing ─────────────────────────

    /// <summary>Called by Render before the model is drawn: which runs of triangles and edges are solid, which glass.</summary>
    static void SetPartRuns(bool whole)
    {
        Mesh? m = _mesh;
        bool plain = whole || m?.Parts == null || (m.PartFocus < 0 && m.PartAway == null && m.PartShift == null && (m.PartState == null || Array.TrueForAll(m.PartState, s => s == 0)));
        if (plain) { R.Parts(null, null, null, null); return; }
        PartRun[] Runs(Func<int, bool> take, bool segments)
        {
            var o = new List<PartRun>();
            if (segments && m!.PartEdges == null) return [];
            for (int p = 0; p < m!.Parts!.Length; p++)
            {
                if (!take(p)) continue;
                int from = segments ? m.PartEdges![p] : m.Parts[p].FirstTri, to = segments ? m.PartEdges![p + 1] : m.Parts[p].FirstTri + m.Parts[p].TriCount;
                if (to <= from) continue;
                var run = new PartRun(from, to, m.ShiftOf(p), m.PartFocus < 0 && _step > 0 && _quiet?.Length == m.Parts.Length ? _quiet[p] : 0);
                if (o.Count > 0 && o[^1].To == from && o[^1].Shift == run.Shift && o[^1].Quiet == run.Quiet) o[^1] = o[^1] with { To = to };      // neighbours join up
                else o.Add(run);
            }
            return o.ToArray();
        }
        bool Ghost(int p) => m!.PartFocus < 0 && m.PartState != null && m.PartState[p] == 1 && (m.PartAway == null || !m.PartAway[p]);
        R.Parts(Runs(m!.PartSolid, false), Runs(Ghost, false), Runs(m.PartSolid, true), Runs(Ghost, true));
    }

    /// <summary>Called from DrawHud: the list, or in focus the card that leads back.</summary>
    static void PartsHud(float s, float m)
    {
        _partsCard = default;
        if (!HasParts || Comparing || _picture) return;
        if (Focused) FocusCard(s, m);
        else if (PartsListOpen) PartsCard(s, m);
    }

    static Vector4 HotFill => new(_theme.Panel.X, _theme.Panel.Y, _theme.Panel.Z, _theme.Panel.W * 2.2f);
    static bool Over(float bx, float by, float bw, float bh) => _drag == 0 && _mouseX >= bx && _mouseX <= bx + bw && _mouseY >= by && _mouseY <= by + bh;

    static void CloseButton(float cx, float cy, float cs, float s, int action)
    {
        bool hot = Over(cx, cy, cs, cs);
        if (hot) U.Rect(cx, cy, cs, cs, cs / 2, HotFill);
        float k = 4.2f * s; var cc = new Vector2(cx + cs / 2, cy + cs / 2);
        Vector4 ink = hot ? _theme.Text : _theme.Dim;
        U.Line(cc - new Vector2(k, k), cc + new Vector2(k, k), 0.8f * s, ink);
        U.Line(cc + new Vector2(-k, k), cc + new Vector2(k, -k), 0.8f * s, ink);
        _buttons.Add((cx, cy, cs, cs, action));
    }

    /// <summary>How a part is shown, as a small mark: a full dot, a ring over a faint fill, or an empty dashed ring.</summary>
    static void StateMark(float cx, float cy, float s, int state)
    {
        float r = 5.5f * s;
        Vector4 ink = _theme.Text;
        if (state == 0) U.Rect(cx - r, cy - r, r * 2, r * 2, r, ink);
        else if (state == 1)
        {
            U.Rect(cx - r, cy - r, r * 2, r * 2, r, Fade(ink, 0.25f));
            U.Rect(cx - r, cy - r, r * 2, r * 2, r, ink, 1.2f * s);
        }
        else if (state == 3)                    // a group whose parts differ: a ring with a small dot
        {
            U.Rect(cx - r, cy - r, r * 2, r * 2, r, ink, 1.2f * s);
            U.Rect(cx - r * 0.42f, cy - r * 0.42f, r * 0.84f, r * 0.84f, r * 0.42f, ink);
        }
        else
        {
            U.Rect(cx - r, cy - r, r * 2, r * 2, r, Fade(_theme.Dim, 0.55f), 1);
            U.Line(new Vector2(cx - r * 0.7f, cy + r * 0.7f), new Vector2(cx + r * 0.7f, cy - r * 0.7f), 0.6f * s, Fade(_theme.Dim, 0.8f));
        }
    }

    /// <summary>Why a part is not there in the build step on screen: when it comes, or that it is put aside for now.</summary>
    static string AwayTag(PartGuide? g) => g == null ? "put aside" : g.Step > _step ? $"step {g.Step}" : g.JoinStep > _step ? $"step {g.JoinStep}" : "put aside";

    static float PartsWidth(float s, float m) => MathF.Min(280 * s, _w - 2 * m);

    /// <summary>The list of parts, top right. Rows that do not fit scroll with the wheel.</summary>
    static void PartsCard(float s, float m)
    {
        Mesh mesh = _mesh!;
        Part[] parts = mesh.Parts!;
        byte[]? st = mesh.PartState;
        var (x, y, w) = CardPlace(s, m);
        w = MathF.Min(w, PartsWidth(s, m)); x = _w - m - w;
        if (x < 8 * s) x = 8 * s;
        float pad = 14 * s, rowH = 28 * s, head = pad + U.Medium.Height + 12 * s, foot = 10 * s + U.Body.Height + pad * 0.9f;
        float bottom = _h - m - 32 * s - 12 * s;                            // stops above the size read-out, and the build guide's card
        if (_guideCard.W > 0 && _guideCard.X + _guideCard.W > x - 8 * s) bottom = MathF.Min(bottom, _guideCard.Y - 10 * s);
        float room = bottom - y - head - foot;
        int fit = Math.Max(1, (int)(room / rowH));
        var list = ListRows();                                              // its groups and counted hardware (AppPartsList.cs)
        int rows = Math.Min(list.Count, fit);
        if (_listShow != null)                                              // just opened: all of it in view, or at least its first rows
        {
            int at = list.FindIndex(r => r.Item == _listShow), end = at + 1;
            while (end < list.Count && list[end].Depth > list[at].Depth) end++;
            if (at >= 0) _partsScroll = Math.Min(Math.Max(_partsScroll, end - rows), at);
            _listShow = null;
        }
        _partsScroll = Math.Clamp(_partsScroll, 0, list.Count - rows);
        float h = head + rows * rowH + foot;
        Card(x, y, w, h, s);
        _partsCard = (x, y, w, h);

        string count = parts.Length.ToString();
        U.Text(U.Medium, "Parts", x + pad, y + pad, _theme.Text);
        U.Text(U.Body, count, x + pad + U.Measure(U.Medium, "Parts") + 8 * s, y + pad + (U.Medium.Height - U.Body.Height) / 2 + s, _theme.Dim);
        U.Rect(x + pad, y + pad + U.Medium.Height + 4 * s, 22 * s, 2 * s, s, _theme.Accent);
        CloseButton(x + w - pad - 19 * s, y + pad + (U.Medium.Height - 24 * s) / 2, 24 * s, s, ActPartsClose);

        float ty = y + head, inner = w - pad * 2 + 12 * s, rx = x + pad - 6 * s;
        bool scrolls = rows < list.Count, opens = list.Exists(r => r.Item.Kids != null);
        if (scrolls) inner -= 8 * s;
        for (int r = 0; r < rows; r++)
        {
            var (item, depth) = list[_partsScroll + r];
            float into = (opens ? 14 * s : 0) + depth * 16 * s;
            if (item.Kids != null) { ItemRow(item, rx, into, ty, inner, rowH, s); ty += rowH; continue; }
            int p = item.Part;
            bool folded = depth > 0 && !Holder(list, _partsScroll + r).Group;      // its hardware is what the row above says
            int state = st?[p] ?? 0;
            bool away = mesh.PartAway != null && mesh.PartAway[p];              // not there yet in this build step
            bool hot = Over(rx, ty, inner, rowH);
            if (hot) U.Rect(rx, ty + 1 * s, inner, rowH - 2 * s, 7 * s, HotFill);
            StateMark(rx + into + 14 * s, ty + rowH / 2, s, away ? 2 : state);

            // On the right: Focus under the mouse, otherwise the state when it is not plainly shown.
            float fw = U.Measure(U.Body, "Focus") + 16 * s, fh = 20 * s, fx = rx + inner - 5 * s - fw, fy = ty + (rowH - fh) / 2;
            string tag = hot ? "" : away ? AwayTag(parts[p].Guide) : state == 0 ? "" : StateNames[state];
            float tagW = hot ? fw + 8 * s : tag.Length > 0 ? U.Measure(U.Body, tag) + 14 * s : 0;
            Vector4 ink = away ? Fade(_theme.Dim, 0.7f) : state == 0 ? _theme.Text : state == 1 ? Fade(_theme.Text, 0.75f) : Fade(_theme.Dim, 0.7f);
            string name = Fit(U.Body, parts[p].Name, inner - into - 30 * s - tagW);
            float nameW = U.Measure(U.Body, name), left = inner - into - 30 * s - tagW - nameW - 14 * s;
            U.Text(U.Body, name, rx + into + 28 * s, ty + (rowH - U.Body.Height) / 2, ink);
            if (!folded && parts[p].Guide is { Hardware.Length: > 0 } guide && left > 50 * s)
                U.Text(U.Body, Fit(U.Body, guide.Hardware, left), rx + into + 28 * s + nameW + 10 * s, ty + (rowH - U.Body.Height) / 2, Fade(_theme.Dim, away ? 0.5f : 0.85f));
            if (tag.Length > 0) U.Text(U.Body, tag, rx + inner - 8 * s - U.Measure(U.Body, tag), ty + (rowH - U.Body.Height) / 2, Fade(_theme.Dim, 0.8f));
            if (hot)
            {
                bool fhot = Over(fx, fy, fw, fh);
                U.Rect(fx, fy, fw, fh, fh / 2, fhot ? _theme.Accent : _theme.Panel);
                U.Rect(fx, fy, fw, fh, fh / 2, fhot ? _theme.Accent : _theme.PanelBorder, 1);
                U.Text(U.Body, "Focus", fx + 8 * s, fy + (fh - U.Body.Height) / 2, fhot ? AccentInk : _theme.Text);
                _buttons.Add((fx, fy, fw, fh, ActPartFocus + p));        // ahead of the row, so it is found first
            }
            _buttons.Add((rx, ty, inner, rowH, ActPartRow + p));
            ty += rowH;
        }
        if (scrolls)
        {
            // A thin bar beside the rows: how much of the list is on screen, and where.
            float track = rows * rowH - 8 * s, tx = x + w - 9 * s, top = y + head + 4 * s;
            float knob = MathF.Max(track * rows / list.Count, 14 * s), at = top + (track - knob) * _partsScroll / MathF.Max(1, list.Count - rows);
            U.Rect(tx, top, 3 * s, track, 1.5f * s, Fade(_theme.Dim, 0.18f));
            U.Rect(tx, at, 3 * s, knob, 1.5f * s, Fade(_theme.Dim, 0.6f));
        }

        // Last line: what a click does, and Show all once anything is see-through or hidden.
        ty += 10 * s;
        bool any = st != null && Array.Exists(st, v => v != 0);
        float sw = 0;
        if (any)
        {
            string label = "Show all";
            sw = U.Measure(U.Body, label) + 18 * s;
            float sh = 22 * s, sx = x + w - pad - sw, sy = ty + (U.Body.Height - sh) / 2;
            bool shot = Over(sx, sy, sw, sh);
            U.Rect(sx, sy, sw, sh, sh / 2, shot ? HotFill : _theme.Panel);
            U.Rect(sx, sy, sw, sh, sh / 2, _theme.PanelBorder, 1);
            U.Text(U.Body, label, sx + 9 * s, sy + (sh - U.Body.Height) / 2, _theme.Text);
            _buttons.Add((sx, sy, sw, sh, ActShowAll));
        }
        float hintW = w - pad * 2 - (any ? sw + 8 * s : 0);
        string full = opens ? "Dot: show, see through, hide" : "Click: shown, see-through, hidden";
        string hint = U.Measure(U.Body, full) <= hintW ? full : opens ? "Click a dot to change it" : "Click a part to change it";
        U.Text(U.Body, Fit(U.Body, hint, hintW), x + pad, ty, Fade(_theme.Dim, 0.8f));
        _buttons.Add((x, y, w, h, ActPartsCard));          // a click on the card itself does nothing, rather than turning the model
    }

    /// <summary>A group, or hardware that is there more than once: opens with a click, and its mark changes all of it.</summary>
    static void ItemRow(ListItem item, float rx, float into, float ty, float inner, float rowH, float s)
    {
        Mesh mesh = _mesh!;
        int state = ItemState(item);
        bool open = _listOpen.Contains(item.Key), away = mesh.PartAway != null && Array.TrueForAll(item.Parts, p => mesh.PartAway[p]);
        float markX = rx + into + 14 * s, markW = 26 * s;
        bool onMark = Over(markX - markW / 2, ty, markW, rowH);
        if (Over(rx, ty, inner, rowH)) U.Rect(rx, ty + 1 * s, inner, rowH - 2 * s, 7 * s, HotFill);
        if (onMark) U.Rect(markX - 10 * s, ty + rowH / 2 - 10 * s, 20 * s, 20 * s, 10 * s, HotFill);

        var c = new Vector2(rx + into - 4 * s, ty + rowH / 2); float k = 3.4f * s;
        Vector4 ink = away ? Fade(_theme.Dim, 0.7f) : state == 2 ? Fade(_theme.Dim, 0.7f) : state == 1 ? Fade(_theme.Text, 0.75f) : _theme.Text;
        Vector2 a = open ? new(-k, -k / 2) : new(-k / 2, -k), b = open ? new(0, k / 2) : new(k / 2, 0), d = open ? new(k, -k / 2) : new(-k / 2, k);
        U.Line(c + a, c + b, 0.8f * s, _theme.Dim); U.Line(c + b, c + d, 0.8f * s, _theme.Dim);
        StateMark(markX, ty + rowH / 2, s, away ? 2 : state);

        Face face = item.Group ? U.Medium : U.Body;
        string tag = away ? AwayTag(mesh.Parts![item.Parts[0]].Guide) : state is 1 or 2 ? StateNames[state] : "", count = item.Group ? $"{item.Parts.Length}" : $"× {item.Parts.Length}";
        float tagW = tag.Length > 0 ? U.Measure(U.Body, tag) + 14 * s : 0, countW = U.Measure(U.Body, count) + 8 * s;
        string name = Fit(face, item.Name, inner - into - 34 * s - tagW - countW);
        float x = rx + into + 28 * s, text = ty + (rowH - U.Body.Height) / 2;
        U.Text(face, name, x, ty + (rowH - face.Height) / 2, ink);
        U.Text(U.Body, count, x + U.Measure(face, name) + 8 * s, text, Fade(_theme.Dim, away ? 0.6f : 1));
        if (tag.Length > 0) U.Text(U.Body, tag, rx + inner - 8 * s - U.Measure(U.Body, tag), text, Fade(_theme.Dim, 0.8f));
        _buttons.Add((markX - markW / 2, ty, markW, rowH, ActItemMark + item.Id));      // ahead of the row, so it is found first
        _buttons.Add((rx, ty, inner, rowH, ActItemRow + item.Id));
    }

    /// <summary>In focus: which part this is, steps to the parts either side, and the way back to the assembly.</summary>
    static void FocusCard(float s, float m)
    {
        Mesh mesh = _mesh!;
        Part[] parts = mesh.Parts!;
        int p = mesh.PartFocus;
        var (x, y, w) = CardPlace(s, m);
        w = MathF.Min(w, 280 * s); x = MathF.Max(8 * s, _w - m - w);
        float pad = 14 * s, rowH = 30 * s, gap = 8 * s;
        string hw = parts[p].Guide?.Hardware ?? "";
        float h = pad + U.Medium.Height + 12 * s + rowH + gap + (hw.Length > 0 ? U.Body.Height + gap : 0) + rowH + pad;
        Card(x, y, w, h, s);
        _partsCard = (x, y, w, h);

        U.Text(U.Medium, "Focus", x + pad, y + pad, _theme.Text);
        string of = $"{p + 1} of {parts.Length}";
        U.Text(U.Body, of, x + pad + U.Measure(U.Medium, "Focus") + 8 * s, y + pad + (U.Medium.Height - U.Body.Height) / 2 + s, _theme.Dim);
        U.Rect(x + pad, y + pad + U.Medium.Height + 4 * s, 22 * s, 2 * s, s, _theme.Accent);
        CloseButton(x + w - pad - 19 * s, y + pad + (U.Medium.Height - 24 * s) / 2, 24 * s, s, ActFocusBack);

        // The part's name between a step back and a step on.
        float ty = y + pad + U.Medium.Height + 12 * s, aw = 28 * s, inner = w - pad * 2;
        void Arrow(float ax, bool left, int action)
        {
            bool hot = Over(ax, ty, aw, rowH);
            U.Rect(ax, ty, aw, rowH, 9 * s, hot ? HotFill : _theme.Panel);
            U.Rect(ax, ty, aw, rowH, 9 * s, _theme.PanelBorder, 1);
            var c = new Vector2(ax + aw / 2, ty + rowH / 2); float k = 4 * s, d = left ? 1 : -1;
            U.Line(c + new Vector2(d * k * 0.5f, -k), c + new Vector2(-d * k * 0.5f, 0), 0.8f * s, _theme.Text);
            U.Line(c + new Vector2(-d * k * 0.5f, 0), c + new Vector2(d * k * 0.5f, k), 0.8f * s, _theme.Text);
            _buttons.Add((ax, ty, aw, rowH, action));
        }
        Arrow(x + pad, true, ActFocusPrev);
        Arrow(x + w - pad - aw, false, ActFocusNext);
        string name = Fit(U.Medium, parts[p].Name, inner - aw * 2 - 16 * s);
        U.Text(U.Medium, name, x + w / 2 - U.Measure(U.Medium, name) / 2, ty + (rowH - U.Medium.Height) / 2, _theme.Text);
        ty += rowH + gap;
        if (hw.Length > 0) { U.TextCentered(U.Body, Fit(U.Body, hw, inner), x + w / 2, ty - 3 * s, _theme.Dim); ty += U.Body.Height + gap; }

        // The way back.
        bool bhot = Over(x + pad, ty, inner, rowH);
        U.Rect(x + pad, ty, inner, rowH, 9 * s, bhot ? _theme.Accent : new Vector4(_theme.Accent.X, _theme.Accent.Y, _theme.Accent.Z, _theme.Dark ? 0.22f : 0.10f));
        U.Rect(x + pad, ty, inner, rowH, 9 * s, _theme.Accent, 1.5f * s);
        string back = "Back to the assembly";
        U.Text(U.Medium, back, x + pad + 12 * s, ty + (rowH - U.Medium.Height) / 2, bhot ? AccentInk : _theme.Text);
        U.Text(U.Body, "Esc", x + pad + inner - 12 * s - U.Measure(U.Body, "Esc"), ty + (rowH - U.Body.Height) / 2, bhot ? AccentInk : Fade(_theme.Dim, 0.9f));
        _buttons.Add((x + pad, ty, inner, rowH, ActFocusBack));
        _buttons.Add((x, y, w, h, ActPartsCard));
    }

    // ───────────────────────── Mouse ─────────────────────────

    static void PartsAction(int action)
    {
        switch (action)
        {
            case ActParts: TogglePartsList(); break;
            case ActPartsClose: Settings.SetOption("parts.list", 0); break;
            case ActShowAll: ShowAllParts(); break;
            case ActFocusBack: EndFocus(); break;
            case ActFocusPrev: StepFocus(-1); break;
            case ActFocusNext: StepFocus(+1); break;
            case >= ActItemMark: CycleItem(action - ActItemMark); break;
            case >= ActItemRow: ToggleItem(action - ActItemRow); break;
            case >= ActPartFocus: FocusPart(action - ActPartFocus); break;
            case >= ActPartRow: CyclePart(action - ActPartRow); break;
        }
    }

    /// <summary>The mouse moved over the card (or off it): true when it should be drawn again.</summary>
    static bool PartsHover(int mx, int my)
    {
        bool inside = In(_partsCard, mx, my), changed = inside || _partsOver;      // anything in the card may light up under it
        _partsOver = inside;
        return changed;
    }

    /// <summary>The wheel over the list scrolls it instead of zooming.</summary>
    static bool PartsWheel(int mx, int my, float notches)
    {
        if (!In(_partsCard, mx, my) || Focused || _mesh?.Parts == null) return false;
        _partsScroll -= Math.Sign(notches) * Math.Max(1, (int)MathF.Round(MathF.Abs(notches) * 3));
        _partsScroll = Math.Clamp(_partsScroll, 0, Math.Max(0, _listRows - 1));      // PartsCard trims it to what fits
        Invalidate();
        return true;
    }

    /// <summary>More lines for the state dump TestShot writes.</summary>
    static string PartsState()
    {
        Mesh? m = _mesh;
        string rows = string.Join(";", _buttons.Where(b => b.Action >= ActPartRow && b.Action < ActPartFocus)
            .Select(b => $"{b.Action - ActPartRow}:{b.X + b.W / 2:0},{b.Y + b.H / 2:0}"));
        string items = string.Join(";", _buttons.Where(b => b.Action >= ActItemRow).Select(b => $"{b.Action}:{b.X + b.W / 2:0},{b.Y + b.H / 2:0}"));
        return string.Join('\n',
            $"parts={m?.Parts?.Length ?? 0}", $"partNames={(m?.Parts != null ? string.Join("|", m.Parts.Select(p => p.Name)) : "")}",
            $"partStates={(m?.PartState != null ? string.Join("", m.PartState) : "")}", $"partFocus={m?.PartFocus ?? -1}",
            $"partsCard={_partsCard.X:0},{_partsCard.Y:0},{_partsCard.W:0},{_partsCard.H:0}", $"partsList={PartsListOpen}",
            $"partRows={rows}", $"partList={ListState()}", $"partItems={items}", $"noGlyph={new string((m?.Parts ?? []).SelectMany(p => p.Name + p.Guide?.Hardware).Concat((m?.Groups ?? []).SelectMany(g => g)).Where(c => !U.Body.Glyphs.ContainsKey(c)).Distinct().ToArray())}", $"partsScroll={_partsScroll}", $"partEdgeRuns={(m?.PartEdges != null ? m.PartEdges.Length - 1 : 0)}");
    }
}
