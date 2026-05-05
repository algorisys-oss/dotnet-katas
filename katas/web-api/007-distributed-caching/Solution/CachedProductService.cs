using Microsoft.Extensions.Caching.Memory;

namespace Solution;

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
}

// Stand-in for a slow database call.
public interface IProductRepository
{
    Task<Product> GetAsync(int id, CancellationToken ct = default);
    int CallCount { get; }
}

public class FakeRepository : IProductRepository
{
    private int _calls;
    public int CallCount => _calls;
    public int DelayMs { get; set; } = 50;

    public async Task<Product> GetAsync(int id, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _calls);
        await Task.Delay(DelayMs, ct);
        return new Product { Id = id, Name = $"Product {id}", Price = 99 + id };
    }
}

// Naive caching: read-from-cache, on miss read-from-DB and write-back.
// Vulnerable to cache stampede — N concurrent requests on a cache miss
// each call the DB, then all write to the cache.
public class NaiveCachedProductService
{
    private readonly IProductRepository _repo;
    private readonly IMemoryCache _cache;
    private static readonly TimeSpan _ttl = TimeSpan.FromMinutes(5);

    public NaiveCachedProductService(IProductRepository repo, IMemoryCache cache)
    {
        _repo = repo;
        _cache = cache;
    }

    public async Task<Product> GetAsync(int id, CancellationToken ct = default)
    {
        var key = Key(id);
        if (_cache.TryGetValue(key, out Product? cached) && cached is not null) return cached;

        var fresh = await _repo.GetAsync(id, ct);
        _cache.Set(key, fresh, _ttl);
        return fresh;
    }

    private static string Key(int id) => $"product:{id}";
}

// Stampede-protected: GetOrCreateAsync with a per-key SemaphoreSlim ensures
// only one concurrent fetch per key — others wait for the first to populate.
public class CachedProductService
{
    private readonly IProductRepository _repo;
    private readonly IMemoryCache _cache;
    private static readonly TimeSpan _ttl = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, SemaphoreSlim> _locks = new();
    private readonly Lock _registry = new();

    public CachedProductService(IProductRepository repo, IMemoryCache cache)
    {
        _repo = repo;
        _cache = cache;
    }

    public async Task<Product> GetAsync(int id, CancellationToken ct = default)
    {
        var key = Key(id);
        if (_cache.TryGetValue(key, out Product? cached) && cached is not null) return cached;

        var keyLock = LockFor(key);
        await keyLock.WaitAsync(ct);
        try
        {
            // Double-check: another task may have populated while we waited.
            if (_cache.TryGetValue(key, out cached) && cached is not null) return cached;

            var fresh = await _repo.GetAsync(id, ct);
            _cache.Set(key, fresh, _ttl);
            return fresh;
        }
        finally
        {
            keyLock.Release();
        }
    }

    private SemaphoreSlim LockFor(string key)
    {
        lock (_registry)
        {
            if (!_locks.TryGetValue(key, out var sem))
            {
                sem = new SemaphoreSlim(1, 1);
                _locks[key] = sem;
            }
            return sem;
        }
    }

    private static string Key(int id) => $"product:{id}";
}
