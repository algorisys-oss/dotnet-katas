using System.Linq.Expressions;
using System.Reflection;

namespace Solution;

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime Created { get; set; }
}

public static class Accessors
{
    // Reflection — slow, allocating, late-bound. ~hundreds of ns per call.
    public static object? GetByReflection(object target, string propertyName)
    {
        var prop = target.GetType().GetProperty(propertyName,
            BindingFlags.Public | BindingFlags.Instance)
            ?? throw new ArgumentException($"Unknown property {propertyName}");
        return prop.GetValue(target);
    }

    // Expression tree compiled to a delegate — comparable to direct call after compile.
    public static Func<T, object?> CompileGetter<T>(string propertyName)
    {
        var instance = Expression.Parameter(typeof(T), "x");
        var prop = Expression.Property(instance, propertyName);
        var box = Expression.Convert(prop, typeof(object));
        return Expression.Lambda<Func<T, object?>>(box, instance).Compile();
    }

    // Cached delegate — typical real-world usage. Compile once, call many.
    public static class GetterCache<T>
    {
        private static readonly Dictionary<string, Func<T, object?>> _cache = new();
        private static readonly Lock _gate = new();

        public static Func<T, object?> Get(string propertyName)
        {
            lock (_gate)
            {
                if (!_cache.TryGetValue(propertyName, out var fn))
                {
                    fn = CompileGetter<T>(propertyName);
                    _cache[propertyName] = fn;
                }
                return fn;
            }
        }
    }

    public static object? GetCached<T>(T target, string propertyName) =>
        GetterCache<T>.Get(propertyName)(target!);

    // Strongly-typed compile-time access — what we generate dynamically should match.
    public static int GetIdDirect(Customer c) => c.Id;
}
