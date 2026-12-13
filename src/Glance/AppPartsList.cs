namespace Glance;

/// <summary>
/// How the parts list is organized: the groups the file puts its parts in (a glTF's nodes with children), and parts
/// that are the same hardware folded into one row with a count. A row of either kind opens and closes with a click;
/// its mark changes everything in it at once. A list with neither is a plain list of parts.
///
/// In a build step (AppGuide.cs) the groups the step is about are open and the others closed; leaving the steps puts
/// the list back as it was.
/// </summary>
internal static unsafe partial class App
{
    sealed class ListItem
    {
        public string Name = "", Key = "";      // Key: what it is remembered by while it is open, over a reload too
        public int Part = -1, Id;               // a single part's number, or -1; the item's place in _listItems
        public int[] Parts = [];                // every part in it
        public List<ListItem>? Kids;
        public bool Group;                      // a group of the file's, not folded hardware
    }

    const int ActItemRow = 3_000_000, ActItemMark = 4_000_000;      // plus the item's Id

    static Mesh? _listFor;
    static List<ListItem> _listTop = [], _listItems = [];
    static readonly HashSet<string> _listOpen = [];
    static string[]? _listOpenBefore;           // what was open before the build steps began
    static ListItem? _listShow;                 // to be scrolled into view at the next draw
    static int _listRows;                       // rows in the list as it is open now

    /// <summary>The list of the model on screen, worked out once.</summary>
    static List<ListItem> PartsTree()
    {
        if (_listFor == _mesh) return _listTop;
        _listFor = _mesh; _listTop = []; _listItems = []; _listShow = null;
        if (_mesh?.Parts is not Part[] parts) return _listTop;
        var groups = new Dictionary<int, ListItem>();
        var sizes = parts.Where(p => p.Group >= 0).GroupBy(p => p.Group).ToDictionary(g => g.Key, g => g.Count());
        for (int i = 0; i < parts.Length; i++)
        {
            var part = new ListItem { Name = parts[i].Name, Part = i, Parts = [i] };
            int g = parts[i].Group;
            if (g < 0 || sizes[g] < 2) { _listTop.Add(part); continue; }           // a group of one says nothing the part does not
            if (!groups.TryGetValue(g, out ListItem? group))
            {
                groups[g] = group = new ListItem { Name = _mesh.Groups![g], Key = $"{groups.Count}/{_mesh.Groups[g]}", Group = true, Kids = [] };
                _listTop.Add(group);
            }
            group.Kids!.Add(part);
        }
        foreach (ListItem g in groups.Values) { g.Parts = g.Kids!.Select(k => k.Part).ToArray(); g.Kids = Folded(g.Kids!, parts, g.Key, alone: false); }
        _listTop = Folded(_listTop, parts, "", alone: true);
        void Number(List<ListItem> items) { foreach (ListItem i in items) { i.Id = _listItems.Count; _listItems.Add(i); if (i.Kids != null) Number(i.Kids); } }
        Number(_listTop);
        return _listTop;
    }

    /// <summary>Parts with the same hardware text as one row, where the first of them was.</summary>
    /// <param name="alone">Whether that may leave a single row: not in a group, which would then be opened twice.</param>
    static List<ListItem> Folded(List<ListItem> items, Part[] parts, string key, bool alone)
    {
        string Hardware(ListItem i) => i.Part >= 0 ? parts[i.Part].Guide?.Hardware ?? "" : "";
        var by = items.Where(i => Hardware(i).Length > 0).GroupBy(Hardware, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var o = new List<ListItem>();
        foreach (ListItem i in items)
        {
            if (!by.TryGetValue(Hardware(i), out var same)) o.Add(i);
            else if (same[0] == i) o.Add(new ListItem { Name = Hardware(i), Key = $"{key}//{Hardware(i)}", Parts = same.Select(k => k.Part).ToArray(), Kids = same });
        }
        return o.Count > 1 || alone ? o : items;
    }

    /// <summary>The rows to show, top to bottom, each with how far it is set in.</summary>
    static List<(ListItem Item, int Depth)> ListRows()
    {
        var rows = new List<(ListItem, int)>();
        void Add(List<ListItem> items, int depth)
        {
            foreach (ListItem i in items)
            {
                rows.Add((i, depth));
                if (i.Kids != null && _listOpen.Contains(i.Key)) Add(i.Kids, depth + 1);
            }
        }
        Add(PartsTree(), 0);
        _listRows = rows.Count;
        return rows;
    }

    /// <summary>The row that a set-in row belongs to.</summary>
    static ListItem Holder(List<(ListItem Item, int Depth)> rows, int row)
    {
        int i = row;
        while (i > 0 && rows[i].Depth >= rows[row].Depth) i--;
        return rows[i].Item;
    }

    /// <summary>A new model: a short list starts with its groups open, a long one closed. A reload stays as it was.</summary>
    static void ListLoaded(bool reload)
    {
        _listFor = null;
        if (reload) return;
        _listOpen.Clear(); _listOpenBefore = null;
        if (_mesh?.Parts is { Length: <= 12 })
            foreach (ListItem i in PartsTree()) if (i.Group) _listOpen.Add(i.Key);
    }

    /// <summary>The build step changed (0: the whole assembly again).</summary>
    static void ListFollowsStep(int step)
    {
        PartsTree();
        if (step == 0)
        {
            if (_listOpenBefore == null) return;
            _listOpen.Clear(); _listOpen.UnionWith(_listOpenBefore);
            _listOpenBefore = null; _partsScroll = 0;
            return;
        }
        _listOpenBefore ??= [.. _listOpen];
        _listShow = null;
        foreach (ListItem i in _listTop)
        {
            if (!i.Group) continue;
            if (_fresh == null || !Array.Exists(i.Parts, p => _fresh[p])) { _listOpen.Remove(i.Key); continue; }
            _listOpen.Add(i.Key);
            _listShow ??= i;
        }
    }

    static void ToggleItem(int id)
    {
        PartsTree();
        if ((uint)id >= (uint)_listItems.Count) return;
        ListItem i = _listItems[id];
        if (!_listOpen.Remove(i.Key)) { _listOpen.Add(i.Key); _listShow = i; }
        Invalidate();
    }

    /// <summary>How the parts of a row are shown: 0 to 2 as for a part, or 3 when they differ.</summary>
    static int ItemState(ListItem i)
    {
        byte[]? st = _mesh!.PartState;
        if (st == null) return 0;
        int first = st[i.Parts[0]];
        return Array.TrueForAll(i.Parts, p => st[p] == first) ? first : 3;
    }

    /// <summary>The mark of a group or of folded hardware: all its parts on to the next state, or all shown when they differ.</summary>
    static void CycleItem(int id)
    {
        PartsTree();
        if (_mesh?.Parts == null || (uint)id >= (uint)_listItems.Count) return;
        ListItem i = _listItems[id];
        int next = (ItemState(i) + 1) % 3;
        if (ItemState(i) == 3) next = 0;
        byte[] st = States(_mesh);
        foreach (int p in i.Parts) st[p] = (byte)next;
        PartsChanged();
        Toast($"{i.Name}  ·  {i.Parts.Length} parts {StateNames[next]}", 1.4f);
    }

    /// <summary>The list as it stands, for the state dump TestShot writes: "&gt;" closed, "v" open, two spaces a level.</summary>
    static string ListState() => _mesh?.Parts == null ? "" : string.Join("|", ListRows().Select(r =>
        new string(' ', r.Depth * 2) + (r.Item.Kids == null ? "" : (_listOpen.Contains(r.Item.Key) ? "v " : "> ")) + r.Item.Name + (r.Item.Kids == null ? "" : $" x{r.Item.Parts.Length}") + $" [{ItemState(r.Item)}]"));
}
