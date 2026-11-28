using Trayce.Core;

namespace Trayce.Linux.Tray;

/// <summary>Estado publicado no barramento. Lido pelas threads do D-Bus e escrito pela thread do amostrador.</summary>
internal sealed class TrayState
{
    private readonly object _gate = new();
    private IReadOnlyList<Pixmap> _pixmaps = [];
    private string _label = "", _title = "Trayce Monitor";
    private IReadOnlyList<MenuEntry> _menu = [];
    private string _status = "Active";
    public uint MenuRevision { get; private set; } = 1;

    public IReadOnlyList<Pixmap> Pixmaps { get { lock (_gate) return _pixmaps; } }
    public string Label { get { lock (_gate) return _label; } }
    public string Title { get { lock (_gate) return _title; } }
    public string Status { get { lock (_gate) return _status; } }
    public IReadOnlyList<MenuEntry> Menu { get { lock (_gate) return _menu; } }

    public MenuEntry? Find(int id) { lock (_gate) return _menu.FirstOrDefault(e => e.Id == id); }

    /// <summary>O que mudou desde a ultima aplicacao, para emitir so os sinais necessarios.</summary>
    public readonly record struct Change(bool Icon, bool Label, bool Title, bool Layout, IReadOnlyList<MenuEntry> ChangedItems);

    public Change Apply(IReadOnlyList<Pixmap>? pixmaps, string label, string title, IReadOnlyList<MenuEntry> menu)
    {
        lock (_gate)
        {
            bool icon = pixmaps is not null, lab = label != _label, tit = title != _title;
            if (pixmaps is not null) _pixmaps = pixmaps;
            _label = label; _title = title;
            bool layout = menu.Count != _menu.Count || !menu.Select(m => (m.Id, m.Kind)).SequenceEqual(_menu.Select(m => (m.Id, m.Kind)));
            var changed = layout ? [] : menu.Where((m, i) => m != _menu[i]).ToList();
            _menu = menu;
            if (layout) MenuRevision++;
            return new Change(icon, lab, tit, layout, changed);
        }
    }
}
