using System.Collections.Immutable;

namespace KantanConverter.Core.Pages;

/// <summary>What a page is made from.</summary>
public abstract record PageSource(string Path)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>A whole image file as one page. <paramref name="Format"/> is a <see cref="Formats.FormatIds"/> id.</summary>
public sealed record ImagePageSource(string Path, string Format) : PageSource(Path);

/// <summary>One page of a PDF file. <paramref name="PageIndex"/> is 0-based.</summary>
public sealed record PdfPageSource(string Path, int PageIndex) : PageSource(Path);

/// <summary>A page in the list: its source and an extra clockwise rotation (0, 90, 180, 270).</summary>
public sealed record PageItem(Guid Id, PageSource Source, int Rotation = 0)
{
    public static PageItem From(PageSource source) => new(Guid.NewGuid(), source);
}

/// <summary>
/// The ordered pages for images → PDF and PDF page editing, with undo / redo.
/// Every edit replaces <see cref="Items"/> with a new immutable list and raises <see cref="Changed"/>.
/// Not thread-safe: use it from one thread (the UI thread).
/// </summary>
public sealed class PageList
{
    const int MaxHistory = 100;

    readonly Stack<ImmutableList<PageItem>> _undo = new();
    readonly Stack<ImmutableList<PageItem>> _redo = new();

    public ImmutableList<PageItem> Items { get; private set; } = [];

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public event EventHandler? Changed;

    /// <summary>Replaces everything and clears history (used for the initial load).</summary>
    public void Reset(IEnumerable<PageItem> items)
    {
        _undo.Clear();
        _redo.Clear();
        Set(items.ToImmutableList());
    }

    /// <summary>Inserts pages at <paramref name="index"/> (default: the end).</summary>
    public void Insert(IEnumerable<PageItem> items, int? index = null)
    {
        var list = items.ToList();
        if (list.Count == 0) return;
        var at = Math.Clamp(index ?? Items.Count, 0, Items.Count);
        Edit(Items.InsertRange(at, list));
    }

    public void Remove(IReadOnlyCollection<Guid> ids)
    {
        if (!Items.Any(p => ids.Contains(p.Id))) return;
        Edit(Items.RemoveAll(p => ids.Contains(p.Id)));
    }

    /// <summary>Rotates the given pages by <paramref name="degrees"/> (a multiple of 90; negative = counter-clockwise).</summary>
    public void Rotate(IReadOnlyCollection<Guid> ids, int degrees)
    {
        if (degrees % 90 != 0) throw new ArgumentException("Rotation must be a multiple of 90.", nameof(degrees));
        if (!Items.Any(p => ids.Contains(p.Id))) return;
        Edit(Items.Select(p => ids.Contains(p.Id) ? p with { Rotation = NormalizeRotation(p.Rotation + degrees) } : p).ToImmutableList());
    }

    /// <summary>
    /// Moves the given pages, keeping their relative order, so they sit before the page that is at
    /// <paramref name="insertIndex"/> now (Items.Count = the end).
    /// </summary>
    public void MoveTo(IReadOnlyCollection<Guid> ids, int insertIndex)
    {
        var moving = Items.Where(p => ids.Contains(p.Id)).ToList();
        if (moving.Count == 0) return;
        insertIndex = Math.Clamp(insertIndex, 0, Items.Count);
        var before = Items.Take(insertIndex).Count(p => ids.Contains(p.Id));
        var rest = Items.RemoveAll(p => ids.Contains(p.Id));
        var result = rest.InsertRange(insertIndex - before, moving);
        if (!result.SequenceEqual(Items)) Edit(result);
    }

    /// <summary>Moves each given page one step earlier (-1) or later (+1); blocked pages stay put.</summary>
    public void Step(IReadOnlyCollection<Guid> ids, int direction)
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        var list = Items.ToList();
        var indexes = Enumerable.Range(0, list.Count).Where(i => ids.Contains(list[i].Id));
        if (direction > 0) indexes = indexes.Reverse();
        foreach (var i in indexes.ToList())
        {
            var j = i + direction;
            if (j < 0 || j >= list.Count || ids.Contains(list[j].Id)) continue;
            (list[i], list[j]) = (list[j], list[i]);
        }
        var result = list.ToImmutableList();
        if (!result.SequenceEqual(Items)) Edit(result);
    }

    public void Undo()
    {
        if (!CanUndo) return;
        _redo.Push(Items);
        Set(_undo.Pop());
    }

    public void Redo()
    {
        if (!CanRedo) return;
        _undo.Push(Items);
        Set(_redo.Pop());
    }

    public static int NormalizeRotation(int degrees) => ((degrees % 360) + 360) % 360;

    void Edit(ImmutableList<PageItem> next)
    {
        _undo.Push(Items);
        if (_undo.Count > MaxHistory) TrimHistory();
        _redo.Clear();
        Set(next);
    }

    void TrimHistory()
    {
        var keep = _undo.Take(MaxHistory).Reverse().ToList();
        _undo.Clear();
        foreach (var s in keep) _undo.Push(s);
    }

    void Set(ImmutableList<PageItem> items)
    {
        Items = items;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
