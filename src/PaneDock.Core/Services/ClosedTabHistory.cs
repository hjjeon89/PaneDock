using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

public sealed record ClosedTabEntry(string Path, TabViewState State, int OriginalIndex);

/// <summary>
/// Bounded per-pane LIFO history of closed tabs for Ctrl+Shift+T restoration.
/// </summary>
public sealed class ClosedTabHistory
{
    private readonly int _maxEntries;
    private readonly List<ClosedTabEntry> _entries = [];

    public ClosedTabHistory(int maxEntries = 20)
    {
        if (maxEntries < 1)
            throw new ArgumentOutOfRangeException(nameof(maxEntries));
        _maxEntries = maxEntries;
    }

    public int Count => _entries.Count;

    public void Push(string path, TabViewState state, int originalIndex)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(path))
            return;

        _entries.Add(new ClosedTabEntry(path, state, Math.Max(0, originalIndex)));
        if (_entries.Count > _maxEntries)
            _entries.RemoveAt(0);
    }

    public bool TryPop(out ClosedTabEntry? entry)
    {
        if (_entries.Count == 0)
        {
            entry = null;
            return false;
        }

        var lastIndex = _entries.Count - 1;
        entry = _entries[lastIndex];
        _entries.RemoveAt(lastIndex);
        return true;
    }
}
