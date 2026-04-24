namespace Solution;

public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map;
    private readonly LinkedList<Entry> _order = new();

    private record struct Entry(TKey Key, TValue Value);

    public LruCache(int capacity, IEqualityComparer<TKey>? comparer = null)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
        _map = new Dictionary<TKey, LinkedListNode<Entry>>(capacity, comparer);
    }

    public int Count => _map.Count;
    public int Capacity => _capacity;

    public bool TryGet(TKey key, out TValue value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            value = node.Value.Value;
            return true;
        }
        value = default!;
        return false;
    }

    public void Put(TKey key, TValue value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            node.Value = new Entry(key, value);
            _order.AddFirst(node);
            return;
        }

        if (_map.Count == _capacity)
        {
            var lru = _order.Last!;
            _order.RemoveLast();
            _map.Remove(lru.Value.Key);
            OnEvicted?.Invoke(lru.Value.Key, lru.Value.Value);
        }

        var newNode = new LinkedListNode<Entry>(new Entry(key, value));
        _order.AddFirst(newNode);
        _map.Add(key, newNode);
    }

    public Action<TKey, TValue>? OnEvicted { get; set; }

    public IEnumerable<TKey> KeysMostRecentFirst() => _order.Select(e => e.Key);
}
