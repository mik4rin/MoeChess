using System.Collections.Generic;

public sealed class OrderedActiveSet<T> where T : class
{
    private readonly List<T> _ordered = new();
    private readonly HashSet<T> _active = new();
    private bool _hasRemoved;

    public int Count => _active.Count;

    public bool Add(T item)
    {
        if (item == null || _active.Contains(item)) return false;
        if (_hasRemoved) Compact();
        _active.Add(item);
        _ordered.Add(item);
        return true;
    }

    public bool Remove(T item)
    {
        if (item == null || !_active.Remove(item)) return false;
        _hasRemoved = true;
        return true;
    }

    public bool Contains(T item) => item != null && _active.Contains(item);

    public void CopyTo(List<T> destination)
    {
        destination.Clear();
        if (_active.Count == 0)
        {
            _ordered.Clear();
            _hasRemoved = false;
            return;
        }
        if (_hasRemoved) Compact();
        destination.AddRange(_ordered);
    }

    public void Clear()
    {
        _ordered.Clear();
        _active.Clear();
        _hasRemoved = false;
    }

    private void Compact()
    {
        int write = 0;
        for (int read = 0; read < _ordered.Count; read++)
        {
            var item = _ordered[read];
            if (_active.Contains(item)) _ordered[write++] = item;
        }
        if (write < _ordered.Count) _ordered.RemoveRange(write, _ordered.Count - write);
        _hasRemoved = false;
    }
}
