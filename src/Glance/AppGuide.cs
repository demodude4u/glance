using System.Numerics;

namespace Glance;

/// <summary>
/// Build guides: an assembly whose file says how it goes together (glTF "extras": see README, "Build guides").
/// Take apart moves every part out along the way the file gives it, as far as the slider says. Build steps shows the
/// assembly as it is being built: what is already fitted turned grey, the parts of this step waiting beside their
/// place in their own colours, the rest not there yet, and a card that says what to do and which hardware it takes.
///
/// The mesh itself never moves: each part is only drawn (and clicked) away from its place, by
/// <see cref="Mesh.PartShift"/>. So sizes, weights and measurements are always those of the assembled model; measuring
/// and lay flat put the parts back in place first.
/// </summary>
internal static unsafe partial class App
{
    static int _step;                       // the build step on screen, or 0 for the whole assembly
    static float _apart;                    // how far apart: 0 in place, 1 all the way out
    static Mesh? _guideFor;                 // the model the next two are about
    static int _stepCount;
    static bool _canExplode;
    static Vector3[]? _shiftGoal;           // where each part is on its way to
    static float[]? _quiet;                 // per part: how grey, in a step
    static bool[]? _fresh;                  // per part: it is what this step is about
    static int _tipPart = -1;
    static (float X, float Y, float W, float H) _guideCard, _apartTrack;

    const int ActStepNext = 70, ActStepBack = 71, ActStepsOff = 72, ActGuideCard = 79;
    const int DragApartMode = 4;

    static void ReadGuide()
    {
        if (_guideFor == _mesh) return;
        _guideFor = _mesh; _stepCount = 0; _canExplode = false;
        if (_mesh?.Parts == null) return;
        foreach (Part p in _mesh.Parts)
        {
            if (p.Guide == null) continue;
            _stepCount = Math.Max(_stepCount, Math.Max(p.Guide.Step, p.Guide.JoinStep));
            _canExplode |= p.Guide.Explode != default;
        }
        if (_stepCount > 0) _stepCount = Math.Max(_stepCount, _mesh.StepText?.Length ?? 0);       // a last step may be only words: "Test it"
    }

    static bool HasGuide { get { ReadGuide(); return _stepCount > 0 || _canExplode; } }
    static bool GuideActive => _mesh?.Parts != null && (_step > 0 || _apart > 0);

    // ───────────────────────── What is shown, and where ─────────────────────────

    /// <summary>
    /// Is this step about a piece that is built on its own (parts with a join_step still to come)? Then the bench
    /// holds that piece only, and the main assembly is put aside.
    /// </summary>
    static bool PieceStep(Part[] parts, int step)
    {
        bool any = false;
        foreach (Part p in parts)
        {
            if (p.Guide == null) continue;
            if (p.Guide.JoinStep == step) return false;
            if (p.Guide.Step != step) continue;
            if (p.Guide.JoinStep == 0) return false;
            any = true;
        }
        return any;
    }

    /// <summary>Works out, for the step and the slider, which parts are there, where each belongs now, and which are new.</summary>
    static void PlaceParts(bool snap)
    {
        Mesh? m = _mesh;
        if (m?.Parts == null) return;
        int n = m.Parts.Length;
        bool[]? wasAway = m.PartAway;
        var goal = new Vector3[n]; var away = new bool[n]; var fresh = new bool[n];
        bool bench = _step > 0 && PieceStep(m.Parts, _step), anyFresh = false;
        for (int i = 0; i < n; i++)
        {
            PartGuide? g = m.Parts[i].Guide;
            if (_step == 0) { goal[i] = (g?.Explode ?? default) * _apart; continue; }
            int step = g?.Step ?? 0, join = g?.JoinStep ?? 0;
            if (join > _step)                   // in a piece that is not fitted yet: there only while that piece is on the bench
            {
                bool here = Array.Exists(m.Parts, q => q.Guide?.JoinStep == join && q.Guide.Step == _step);
                away[i] = !here || step > _step;
                fresh[i] = step == _step;
                if (fresh[i]) goal[i] = g!.Waiting * _apart;
            }
            else if (join == _step && join > 0) { fresh[i] = true; goal[i] = g!.JoinExplode * _apart; }
            else
            {
                away[i] = step > _step || bench;
                fresh[i] = step == _step && step > 0;
                if (fresh[i]) goal[i] = g!.Waiting * _apart;
            }
            anyFresh |= fresh[i] && !away[i];
        }
        Vector3[] now = m.PartShift ?? new Vector3[n];
        bool still = snap || _snapshot != null;
        for (int i = 0; i < n; i++)
            if (still || (wasAway != null && wasAway[i] && !away[i])) now[i] = goal[i];       // a part that arrives starts where it waits
        _shiftGoal = goal; _fresh = fresh;
        _quiet = new float[n];
        for (int i = 0; i < n; i++) _quiet[i] = anyFresh && !fresh[i] ? 0.82f : 0;
        m.PartAway = _step > 0 ? away : null;
        m.PartShift = Array.TrueForAll(now, v => v == default) && Array.TrueForAll(goal, v => v == default) ? null : now;
        if (m.PartShift == null) _shiftGoal = null;
    }

    static void GuideChanged(bool snap, bool frame)
    {
        if (_mesh == null) return;
        PlaceParts(snap);
        UpdateBounds();
        if (frame) { _spin = false; _velYaw = _velPitch = 0; _goal = FitCam(_goal.Yaw, _goal.Pitch); }
        PartsChanged();
    }

    /// <summary>Moves the parts a little further towards where they belong now. True while any is on its way.</summary>
    static bool GuideTick(float dt)
    {
        if (Comparing && GuideActive) { _step = 0; _apart = 0; GuideChanged(snap: true, frame: false); }        // a compare is about whole models
        bool moving = false, home = true;
        GuideFree(out _, out Vector2 lens);
        if (_lens != lens)
        {
            _lens = _snapshot != null || (_lens - lens).Length() < 0.001f ? lens : _lens + (lens - _lens) * (1 - MathF.Exp(-dt * 14f));
            moving = true;
        }
        if (_shiftGoal == null || _mesh?.PartShift is not Vector3[] now || now.Length != _shiftGoal.Length) return moving;
        float k = 1 - MathF.Exp(-dt * 8f), close = _radius * 2e-4f;
        bool away = false;
        for (int i = 0; i < now.Length; i++)
        {
            Vector3 left = _shiftGoal[i] - now[i];
            if (left != default) { if (left.Length() <= close) now[i] = _shiftGoal[i]; else { now[i] += left * k; away = true; } }
            home &= now[i] == default;
        }
        if (!away && home) { _mesh.PartShift = null; _shiftGoal = null; }
        return moving || away;
    }

    /// <summary>
    /// The box around what is on screen, taken apart as it is: in a step with its new parts both waiting and in place,
    /// so that the view holds still while the slider moves them. World axes for <paramref name="orient"/>.
    /// </summary>
    static bool GuideBox(Matrix4x4 orient, out Vector3 lo, out Vector3 hi)
    {
        lo = new Vector3(float.MaxValue); hi = new Vector3(float.MinValue);
        Mesh? m = _mesh;
        if (!GuideActive || m?.Parts == null || Comparing) return false;
        for (int i = 0; i < m.Parts.Length; i++)
        {
            if (m.PartAway != null && m.PartAway[i]) continue;
            PartWorldBox(m, i, orient, out Vector3 a, out Vector3 b);
            PartGuide? g = m.Parts[i].Guide;
            Vector3 at = _step == 0 ? (g?.Explode ?? default) * _apart : _fresh != null && _fresh[i] ? g!.JoinStep == _step ? g.JoinExplode : g.Waiting : default;
            at = Vector3.TransformNormal(at, orient);
            lo = Vector3.Min(lo, a + at); hi = Vector3.Max(hi, b + at);
            if (_step > 0) { lo = Vector3.Min(lo, a); hi = Vector3.Max(hi, b); }
        }
        return lo.X <= hi.X;
    }

    static Vector2 _lens;                   // where the middle of the view is: (0, 0) the window's, (1, 1) its top right corner

    /// <summary>
    /// The part of the window the guide's cards leave free: its share of the width and height, and where its middle is.
    /// Everything there is, for any other model.
    /// </summary>
    static void GuideFree(out Vector2 share, out Vector2 middle)
    {
        share = Vector2.One; middle = default;
        if (_mesh?.Parts == null || !HasGuide || Comparing || _picture || Focused || _measure || _layFlat || _w <= 0 || _h <= 0) return;
        float s = _scale, m = 16 * s, top = m + 68 * s, right = _w, w = _step > 0 ? StepWidth(s, m) : ApartWidth(s, m, out _), h = _step > 0 ? StepHeight(s, m) : 38 * s;
        float bottom = GuidePlace(w, h, s, m).Y - 8 * s;
        if (PartsListOpen) right = _w - m - PartsWidth(s, m) - 8 * s;
        if (right < _w * 0.5f) right = _w;                      // too little left beside the list, or between the cards: use it all
        if (bottom - top < _h * 0.4f) { top = 0; bottom = _h; }
        share = new Vector2(right / _w, (bottom - top) / _h);
        middle = new Vector2(right / _w - 1, 1 - (top + bottom) / _h);
    }

    /// <summary>What the camera looks straight at, so that its target is seen in the middle of the free part of the view.</summary>
    static Vector3 Aim(Cam c, Vector3 right, Vector3 up)
    {
        if (_lens == default) return c.Target;
        float t = MathF.Tan(Fov / 2) * c.Dist;
        return c.Target - right * (_lens.X * t * _w / _h) - up * (_lens.Y * t);
    }

    // ───────────────────────── Changing it ─────────────────────────

    static void GoToStep(int step)
    {
        if (!HasGuide || Comparing) return;
        if (_stepCount == 0) { Toast("This assembly has no build steps"); return; }
        step = step > _stepCount ? 0 : Math.Max(step, 0);
        if (Focused) EndFocus(say: false);
        _measure = _layFlat = false;
        bool finished = step == 0 && _step > 0;
        _step = step; _apart = step > 0 ? 1 : 0;
        GuideChanged(snap: false, frame: true);
        ListFollowsStep(_step);                                 // its group open in the parts list (AppPartsList.cs)
        if (finished) Toast("The whole assembly", 1.4f);
    }

    /// <summary>The slider, or K: how far apart the parts are.</summary>
    static void SetApart(float apart, bool snap)
    {
        if (!HasGuide || Comparing) return;
        if (Focused) EndFocus(say: false);
        if (apart > 0) _measure = _layFlat = false;
        _apart = Math.Clamp(apart, 0, 1);
        GuideChanged(snap, frame: _step == 0);
    }

    /// <summary>Before measuring or laying flat: everything back in its place, at once.</summary>
    static void PutTogether()
    {
        if (!GuideActive || (_apart == 0 && _mesh!.PartShift == null)) return;
        _apart = 0;
        GuideChanged(snap: true, frame: _step == 0);
    }

    static void GuideKey(int vk)
    {
        if (_mesh == null) return;
        if (!HasGuide) { Toast(HasParts ? "This assembly doesn't say how it goes together" : "This model is a single part"); return; }
        if (Comparing) return;
        if (vk == 'K') { if (_step > 0 || _canExplode) SetApart(_apart > 0 ? 0 : 1, snap: false); }
        else if (Win32.KeyDown(Win32.VK_SHIFT)) { if (_step > 0) GoToStep(_step - 1); }
        else GoToStep(_step + 1);
    }

    /// <summary>A new model is on screen. A reload of the same file stays at the step and as far apart as it was.</summary>
    static void GuideLoaded(bool reload)
    {
        ReadGuide();
        _shiftGoal = null; _fresh = null; _quiet = null; _tipPart = -1;
        if (!reload || !HasGuide) { _step = 0; _apart = 0; return; }
        _step = Math.Min(_step, _stepCount);
        if (GuideActive) PlaceParts(snap: true);
    }

    static void GuideAction(int action)
    {
        switch (action)
        {
            case ActStepNext: GoToStep(_step + 1); break;
            case ActStepBack: if (_step > 1) GoToStep(_step - 1); break;
            case ActStepsOff: GoToStep(0); break;
        }
    }

    /// <summary>A press on the slider takes hold of it. Checked before the buttons, since it sits on the card.</summary>
    static bool GuideGrab(int mx, int my)
    {
        var t = _apartTrack;
        if (t.W <= 0 || mx < t.X - 12 * _scale || mx > t.X + t.W + 12 * _scale || my < t.Y - 8 * _scale || my > t.Y + t.H + 8 * _scale) return false;
        _drag = DragApartMode; Win32.SetCapture(_hwnd);
        DragApart(mx);
        return true;
    }

    static void DragApart(int mx)
    {
        if (_apartTrack.W > 0) SetApart((mx - _apartTrack.X) / _apartTrack.W, snap: true);
    }

    // ───────────────────────── What a step takes ─────────────────────────

    /// <summary>"leg 2" and "screw (3)" without their number, to count the ones that are alike.</summary>
    static string BaseName(string name)
    {
        string s = name;
        if (s.EndsWith(')'))
        {
            int open = s.LastIndexOf('(');
            if (open > 0 && open < s.Length - 2 && s.AsSpan(open + 1, s.Length - open - 2).IndexOfAnyExceptInRange('0', '9') < 0) return s[..open].TrimEnd();
        }
        int end = s.Length;
        while (end > 0 && char.IsAsciiDigit(s[end - 1])) end--;
        return end > 1 && end < s.Length && s[end - 1] is ' ' or '_' or '-' ? s[..(end - 1)].TrimEnd() : s;
    }

    /// <summary>The same things counted together, in the order they first come: "3 × leg", "base".</summary>
    static List<string> Counted(IEnumerable<string> names, bool alike)
    {
        var order = new List<(string Key, string First, int Count)>();
        foreach (string name in names)
        {
            string key = alike ? BaseName(name) : name;
            int at = order.FindIndex(o => string.Equals(o.Key, key, StringComparison.OrdinalIgnoreCase));
            if (at < 0) order.Add((key, name, 1)); else order[at] = (order[at].Key, order[at].First, order[at].Count + 1);
        }
        return order.ConvertAll(o => o.Count > 1 || !alike ? $"{o.Count} × {o.Key}" : o.First);
    }

    static (string Parts, string Hardware) StepNeeds()
    {
        Part[] all = _mesh!.Parts!;
        var names = Counted(all.Where(p => p.Guide is { } g && g.Step == _step && g.Hardware.Length == 0).Select(p => p.Name), alike: true);
        var hardware = Counted(all.Where(p => p.Guide is { } g && g.Step == _step && g.Hardware.Length > 0).Select(p => p.Guide!.Hardware), alike: false);
        var made = all.Where(p => p.Guide is { } g && g.JoinStep == _step && g.Step > 0).Select(p => p.Guide!.Step).Distinct().Order().ToArray();
        if (made.Length > 0) names.Insert(0, made.Length == 1 ? $"the piece from step {made[0]}" : $"the piece from steps {made[0]}–{made[^1]}");
        return (string.Join(", ", names), string.Join(", ", hardware));
    }

    // ───────────────────────── Drawing ─────────────────────────

    /// <summary>Called from DrawHud, before the parts list: the step card, or the slider for the whole assembly.</summary>
    static void GuideHud(float s, float m)
    {
        _guideCard = default; _apartTrack = default;
        if (!HasGuide || Comparing || _picture || Focused || _measure || _layFlat) return;
        if (_mesh!.PartShift != null) GuideLines(s);
        if (_step > 0) StepCard(s, m); else ApartBar(s, m);
    }

    /// <summary>
    /// A thin line from each part that waits beside its place to that place, as in a printed exploded view. In a step
    /// only for its new parts, with one line for a piece that is fitted as a whole.
    /// </summary>
    static void GuideLines(float s)
    {
        Mesh m = _mesh!;
        Vector4 ink = Fade(_theme.Accent, _step > 0 ? 0.75f : 0.35f);
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue), shift = default;
        int drawn = 0;
        void Line(Vector3 a, Vector3 b, Vector3 by)
        {
            // From the end of the part that faces its place, so that the line is not drawn across the part itself.
            Vector3 c = (a + b) * 0.5f, d = Vector3.Normalize(by), half = (b - a) * 0.5f;
            float reach = MathF.Min(Across(half.X, d.X), MathF.Min(Across(half.Y, d.Y), Across(half.Z, d.Z)));
            if (by.Length() <= reach * 0.1f) return;
            if (OnScreen(c + by - d * reach, out Vector2 p) && OnScreen(c - d * reach, out Vector2 q)) U.Line(p, q, 0.6f * s, ink);
            if (_step > 0 && OnScreen(c - d * reach, out Vector2 e)) U.Rect(e.X - 2.5f * s, e.Y - 2.5f * s, 5 * s, 5 * s, 2.5f * s, ink);
        }
        static float Across(float half, float d) => MathF.Abs(d) < 1e-5f ? float.MaxValue : half / MathF.Abs(d);
        for (int i = 0; i < m.Parts!.Length; i++)
        {
            Vector3 by = m.ShiftOf(i);
            if (by == default || !m.PartSolid(i) || (_step > 0 && (_fresh == null || !_fresh[i]))) continue;
            m.PartBounds(i, out Vector3 a, out Vector3 b);
            if (_step > 0 && m.Parts[i].Guide?.JoinStep == _step) { lo = Vector3.Min(lo, a); hi = Vector3.Max(hi, b); shift = by; continue; }
            if (++drawn > 150) break;
            Line(a, b, by);
        }
        if (shift != default) Line(lo, hi, shift);
    }

    static void ApartSlider(float x, float y, float w, float s)
    {
        float ty = y - 2 * s, kx = x + w * _apart;
        U.Rect(x, ty, w, 4 * s, 2 * s, Fade(_theme.Dim, 0.35f));
        U.Rect(x, ty, w * _apart, 4 * s, 2 * s, _theme.Accent);
        U.Rect(kx - 8 * s, y - 8 * s, 16 * s, 16 * s, 8 * s, _theme.Accent);
        U.Rect(kx - 3 * s, y - 3 * s, 6 * s, 6 * s, 3 * s, AccentInk);
        _apartTrack = (x, y - 8 * s, w, 16 * s);
    }

    static float GuideButton(string label, float x, float y, float h, float s, int action, bool main, bool on = true)
    {
        float w = U.Measure(U.Medium, label) + 26 * s;
        bool hot = on && Over(x, y, w, h);
        if (main) U.Rect(x, y, w, h, h / 2, hot ? _theme.Accent : Fade(_theme.Accent, 0.88f));
        else { U.Rect(x, y, w, h, h / 2, hot ? HotFill : _theme.Panel); U.Rect(x, y, w, h, h / 2, _theme.PanelBorder, 1); }
        U.Text(U.Medium, label, x + 13 * s, y + (h - U.Medium.Height) / 2, main ? AccentInk : on ? _theme.Text : Fade(_theme.Dim, 0.5f));
        if (on) _buttons.Add((x, y, w, h, action));
        return w;
    }

    /// <summary>Bottom centre, clear of the size read-out: where the card goes, for its width and height.</summary>
    static (float X, float Y) GuidePlace(float w, float h, float s, float m)
    {
        float x = (_w - w) / 2, y = _h - m - h;
        if (x < _pillRight + 12 * s || x + w > MathF.Min(_updLeft - 12 * s, _w - m - 76 * s)) y -= 44 * s;
        return (x, y);
    }

    const string ApartLabel = "Take apart", StepsLabel = "Build steps";

    static float ApartWidth(float s, float m, out float track)
    {
        float lw = U.Measure(U.Medium, ApartLabel), bw = U.Measure(U.Medium, StepsLabel) + 26 * s;
        track = _canExplode ? MathF.Max(60 * s, MathF.Min(200 * s, _w - 2 * m - lw - bw - 64 * s)) : 0;
        return (_canExplode ? lw + track + 48 * s : 6 * s) + (_stepCount > 0 ? bw + 6 * s : 0);
    }

    static void ApartBar(float s, float m)
    {
        float pad = 16 * s, h = 38 * s, bh = 26 * s, gap = 16 * s, lw = U.Measure(U.Medium, ApartLabel), w = ApartWidth(s, m, out float track);
        var (x, y) = GuidePlace(w, h, s, m);
        U.Rect(x, y + 2 * s, w, h, h / 2, new Vector4(0, 0, 0, _theme.Dark ? 0.22f : 0.08f));
        U.Rect(x, y, w, h, h / 2, _theme.Card);
        U.Rect(x, y, w, h, h / 2, _theme.PanelBorder, 1);
        _guideCard = (x, y, w, h);
        float tx = x + 6 * s;
        if (_canExplode)
        {
            tx = x + pad;
            U.Text(U.Medium, ApartLabel, tx, y + (h - U.Medium.Height) / 2, _theme.Text);
            ApartSlider(tx + lw + gap, y + h / 2, track, s);
            tx += lw + gap + track + gap;
        }
        if (_stepCount > 0) GuideButton(StepsLabel, tx, y + (h - bh) / 2, bh, s, ActStepNext, main: true);
        _buttons.Add((x, y, w, h, ActGuideCard));
    }

    static float StepWidth(float s, float m) => MathF.Min(580 * s, _w - 2 * m);

    static (Mesh? Mesh, int Step, float Width, float Scale) _stepFor;       // what the laid out lines below are for
    static List<string> _sayLines = [], _partLines = [], _hardLines = [];

    /// <summary>Lays out the step's text for this width, once, and says how tall the card is.</summary>
    static float StepHeight(float s, float m)
    {
        float pad = 18 * s, w = StepWidth(s, m), inner = w - pad * 2, rowH = 30 * s, label = U.Measure(U.Body, "Hardware") + 12 * s, line = U.Body.Height + 3 * s;
        if (_stepFor != (_mesh, _step, w, s))
        {
            _stepFor = (_mesh, _step, w, s);
            var (parts, hardware) = StepNeeds();
            string say = _mesh!.StepText is { } text && _step <= text.Length ? text[_step - 1] : "";
            List<string> Lines(Face f, string t, float width, int most)
            {
                if (t.Length == 0) return [];
                var l = Wrap(f, t, width);
                if (l.Count > most) { l.RemoveRange(most, l.Count - most); l[^1] += "…"; }
                return l.ConvertAll(x => Fit(f, x, width));
            }
            _sayLines = Lines(U.Medium, say, inner, 4);
            _partLines = Lines(U.Body, parts, inner - label, 2);
            _hardLines = Lines(U.Body, hardware, inner - label, 3);
        }
        return pad * 0.8f + U.Medium.Height + 10 * s + _sayLines.Count * (U.Medium.Height + 3 * s) + (_sayLines.Count > 0 ? 6 * s : 0)
            + (_partLines.Count + _hardLines.Count) * line + (_partLines.Count + _hardLines.Count > 0 ? 8 * s : 0) + rowH + pad * 0.7f;
    }

    static void StepCard(float s, float m)
    {
        float pad = 18 * s, w = StepWidth(s, m), h = StepHeight(s, m), rowH = 30 * s, label = U.Measure(U.Body, "Hardware") + 12 * s, line = U.Body.Height + 3 * s;
        List<string> sayLines = _sayLines, partLines = _partLines, hardLines = _hardLines;
        var (x, y) = GuidePlace(w, h, s, m);
        Card(x, y, w, h, s);
        _guideCard = (x, y, w, h);

        float ty = y + pad * 0.8f, lx = x + pad;
        U.Text(U.Medium, $"Step {_step}", lx, ty, _theme.Text);
        U.Text(U.Body, $"of {_stepCount}", lx + U.Measure(U.Medium, $"Step {_step}") + 7 * s, ty + (U.Medium.Height - U.Body.Height) / 2 + s, _theme.Dim);
        U.Rect(lx, ty + U.Medium.Height + 3 * s, 22 * s, 2 * s, s, _theme.Accent);
        CloseButton(x + w - pad - 19 * s, ty + (U.Medium.Height - 24 * s) / 2, 24 * s, s, ActStepsOff);
        ty += U.Medium.Height + 10 * s;
        foreach (string l in sayLines) { U.Text(U.Medium, l, lx, ty, _theme.Text); ty += U.Medium.Height + 3 * s; }
        if (sayLines.Count > 0) ty += 6 * s;
        void List(string name, List<string> lines)
        {
            if (lines.Count > 0) U.Text(U.Body, name, lx, ty, _theme.Dim);
            foreach (string l in lines) { U.Text(U.Body, l, lx + label, ty, _theme.Text); ty += line; }
        }
        List("Parts", partLines); List("Hardware", hardLines);
        if (partLines.Count + hardLines.Count > 0) ty += 8 * s;

        string next = _step < _stepCount ? "Next" : "Done";
        float bw = GuideButton("Back", lx, ty, rowH, s, ActStepBack, main: false, on: _step > 1);
        float nw = U.Measure(U.Medium, next) + 26 * s;
        GuideButton(next, x + w - pad - nw, ty, rowH, s, ActStepNext, main: true);
        if (StepMoves())
        {
            // Between the two: the new parts, from in place to waiting beside it.
            string inPlace = "Fitted", out_ = "Apart";
            float from = lx + bw + 18 * s, to = x + w - pad - nw - 18 * s, iw = U.Measure(U.Body, inPlace) + 14 * s, ow = U.Measure(U.Body, out_) + 14 * s;
            if (to - from - iw - ow > 60 * s)
            {
                float by = ty + (rowH - U.Body.Height) / 2;
                U.Text(U.Body, inPlace, from, by, _theme.Dim);
                U.Text(U.Body, out_, to - ow + 14 * s, by, _theme.Dim);
                from += iw; to -= ow;
            }
            if (to - from > 30 * s) ApartSlider(from, ty + rowH / 2, to - from, s);
        }
        _buttons.Add((x, y, w, h, ActGuideCard));           // a click on the card itself does nothing, rather than turning the model
    }

    /// <summary>Is there anything for the slider to move in this step? Not for a part that simply lies there.</summary>
    static bool StepMoves()
    {
        Part[] parts = _mesh!.Parts!;
        for (int i = 0; i < parts.Length; i++)
            if (_fresh != null && _fresh[i] && parts[i].Guide is { } g && (g.JoinStep == _step ? g.JoinExplode : g.Waiting) != default) return true;
        return false;
    }

    /// <summary>The part under the mouse, by name, with its hardware. Called after the rest of the HUD, to keep clear of it.</summary>
    static void PartTip(float s)
    {
        _tipPart = -1;
        if (_mesh is not { Parts: not null } m || !HasGuide || Comparing || _picture || Focused || _measure || _layFlat) return;
        int mx = _mouseX, my = _mouseY;
        if (_drag != 0 || mx <= 0 || my <= _toolbarBottom || mx >= _w || my >= _h || m.TriCount > 1_500_000 || _fixUnits || _weightPick || _help || _spin) return;
        if (In(_guideCard, mx, my) || In(_partsCard, mx, my) || _buttons.Exists(b => mx >= b.X && mx <= b.X + b.W && my >= b.Y && my <= b.Y + b.H)) return;
        Ray(mx, my, out Vector3 o, out Vector3 d);
        if (!Analysis.Raycast(m, o, d, ClipPlane(), out _, out int tri, out _)) return;
        int p = _tipPart = m.PartOf(tri);
        string name = m.Parts![p].Name, hw = m.Parts[p].Guide?.Hardware ?? "";
        if (hw.Length > 0 && string.Equals(BaseName(name), hw, StringComparison.OrdinalIgnoreCase)) hw = "";
        float pad = 11 * s, w = MathF.Max(U.Measure(U.Medium, name), U.Measure(U.Body, hw)) + pad * 2, h = U.Medium.Height + (hw.Length > 0 ? U.Body.Height + 2 * s : 0) + 12 * s;
        float x = MathF.Min(mx + 16 * s, _w - w - 6 * s), y = my + 20 * s + h > _h ? my - h - 10 * s : my + 20 * s;
        Card(x, y, w, h, s);
        U.Text(U.Medium, name, x + pad, y + 6 * s, _theme.Text);
        if (hw.Length > 0) U.Text(U.Body, hw, x + pad, y + 6 * s + U.Medium.Height + 2 * s, _theme.Dim);
    }

    /// <summary>More lines for the state dump TestShot writes.</summary>
    static string GuideState()
    {
        Mesh? m = _mesh;
        bool guide = m != null && HasGuide;
        var needs = guide && _step > 0 ? StepNeeds() : ("", "");
        return string.Join('\n',
            $"guide={guide}", $"steps={_stepCount}", $"step={_step}", $"apart={_apart:0.00}", $"stepText={(guide && _step > 0 && m!.StepText is { } t && _step <= t.Length ? t[_step - 1] : "")}",
            $"stepParts={needs.Item1}", $"stepHardware={needs.Item2}", $"partAway={(m?.PartAway != null ? string.Join("", m.PartAway.Select(a => a ? 1 : 0)) : "")}",
            $"partFresh={(_fresh != null && _step > 0 ? string.Join("", _fresh.Select(a => a ? 1 : 0)) : "")}",
            $"partShift={(m?.PartShift != null ? string.Join(";", m.PartShift.Select(v => $"{v.X:0.##},{v.Y:0.##},{v.Z:0.##}")) : "")}",
            $"guideCard={_guideCard.X:0},{_guideCard.Y:0},{_guideCard.W:0},{_guideCard.H:0}", $"apartTrack={_apartTrack.X:0},{_apartTrack.Y:0},{_apartTrack.W:0},{_apartTrack.H:0}",
            $"probe={(_mesh != null && OnScreen(new Vector3(10, 60, 20), out Vector2 probe) ? $"{probe.X:0},{probe.Y:0}" : "")}",
            $"tip={(_tipPart >= 0 ? m!.Parts![_tipPart].Name : "")}");
    }
}
