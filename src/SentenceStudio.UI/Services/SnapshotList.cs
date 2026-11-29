using System.Collections;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// A list that one thread writes while another reads it.
/// </summary>
/// <remarks>
/// <para>
/// Sam's workspace applies a turn's answer on whichever thread its request came back on, and the
/// page reads the same lists on its own. A plain <see cref="List{T}"/> read while it grows throws
/// ("Destination array was not long enough", "Collection was modified"), and the page loses its
/// render. Every operation here holds one lock, and enumerating gives a copy taken under it, so a
/// reader sees the list as it was before a write or after it, never half way.
/// </para>
/// <para>
/// It is deliberately not an <see cref="ICollection{T}"/>: LINQ copies one of those through
/// <c>Count</c> and <c>CopyTo</c> as two separate steps, which is the read this type exists to
/// prevent. A step made of several calls (a count, then an index) is still the caller's to keep
/// together; <see cref="Update"/> and <see cref="LastOrDefault"/> are the two the workspace
/// needs as one.
/// </para>
/// </remarks>
public sealed class SnapshotList<T> : IReadOnlyList<T>
{
    private readonly object _gate = new();
    private readonly List<T> _items = new();

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _items.Count;
            }
        }
    }

    public T this[int index]
    {
        get
        {
            lock (_gate)
            {
                return _items[index];
            }
        }
        set
        {
            lock (_gate)
            {
                _items[index] = value;
            }
        }
    }

    public void Add(T item)
    {
        lock (_gate)
        {
            _items.Add(item);
        }
    }

    public void AddRange(IEnumerable<T> items)
    {
        // One at a time, as List<T> adds a query: a query over this very list ("the ones not
        // here yet") then sees what this call has already added.
        lock (_gate)
        {
            foreach (var item in items)
            {
                _items.Add(item);
            }
        }
    }

    public void InsertRange(int index, IEnumerable<T> items)
    {
        var copy = items.ToArray();
        lock (_gate)
        {
            _items.InsertRange(index, copy);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
        }
    }

    /// <summary>
    /// Replaces the whole content with what <paramref name="rebuild"/> makes of it, as one step:
    /// no reader sees the list empty between, and nothing added on another thread while it was
    /// being rebuilt is lost. <paramref name="rebuild"/> runs under the lock, so it must not wait
    /// on anything.
    /// </summary>
    public void Update(Func<IReadOnlyList<T>, IEnumerable<T>> rebuild)
    {
        lock (_gate)
        {
            var rebuilt = rebuild(_items.ToArray()).ToArray();
            _items.Clear();
            _items.AddRange(rebuilt);
        }
    }

    public int RemoveAll(Predicate<T> match)
    {
        lock (_gate)
        {
            return _items.RemoveAll(match);
        }
    }

    public void Sort(Comparison<T> comparison)
    {
        lock (_gate)
        {
            _items.Sort(comparison);
        }
    }

    public int FindIndex(Predicate<T> match)
    {
        lock (_gate)
        {
            return _items.FindIndex(match);
        }
    }

    public int FindLastIndex(Predicate<T> match)
    {
        lock (_gate)
        {
            return _items.FindLastIndex(match);
        }
    }

    /// <summary>The newest item, or the default when there is none, read in one step.</summary>
    public T? LastOrDefault()
    {
        lock (_gate)
        {
            return _items.Count > 0 ? _items[^1] : default;
        }
    }

    public T[] ToArray()
    {
        lock (_gate)
        {
            return _items.ToArray();
        }
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)ToArray()).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
