using System.Collections;
using System.Linq.Expressions;

namespace Solution;

public sealed record Product(int Id, string Name, decimal Price);

// A fake source that counts how many items were pulled via the IEnumerable path.
// When the caller uses IQueryable, the expression tree is composed and passed to the
// provider (EnumerableQuery here) which evaluates server-side (in-memory) — the counter
// stays at 0 for items that would be excluded by the translated predicate.
public sealed class CountingProducts : IQueryable<Product>
{
    private readonly Product[] _items;
    private readonly EnumerableQuery<Product> _queryable;
    public int ItemsEnumerated;

    public CountingProducts(IEnumerable<Product> items)
    {
        _items = items.ToArray();
        _queryable = new EnumerableQuery<Product>(_items);
    }

    public Type ElementType => ((IQueryable)_queryable).ElementType;
    public Expression Expression => ((IQueryable)_queryable).Expression;
    public IQueryProvider Provider => ((IQueryable)_queryable).Provider;

    public IEnumerator<Product> GetEnumerator()
    {
        foreach (var p in _items)
        {
            ItemsEnumerated++;
            yield return p;
        }
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class Repo
{
    public static List<Product> GetCheap_A_Enumerable(CountingProducts src, decimal max)
    {
        IEnumerable<Product> q = src;   // widened — Where/Take resolve to Enumerable
        return q.Where(p => p.Price <= max).Take(10).ToList();
    }

    public static List<Product> GetCheap_B_Queryable(CountingProducts src, decimal max)
    {
        IQueryable<Product> q = src;    // stays IQueryable — Where/Take resolve to Queryable
        return q.Where(p => p.Price <= max).Take(10).ToList();
    }
}
