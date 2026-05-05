using System.Reflection;

namespace Solution;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class ColumnAttribute : Attribute
{
    public string Name { get; }
    public bool IsKey { get; init; }
    public int Order { get; init; }

    public ColumnAttribute(string name) => Name = name;
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class TableAttribute : Attribute
{
    public string Name { get; }
    public TableAttribute(string name) => Name = name;
}

[Table("orders")]
public sealed class OrderRow
{
    [Column("order_id", IsKey = true, Order = 0)]
    public int Id { get; set; }

    [Column("customer", Order = 1)]
    public string Customer { get; set; } = "";

    [Column("total_cents", Order = 2)]
    public int Total { get; set; }

    public string Internal { get; set; } = "";   // no [Column] → not exported
}

public static class AttributeReader
{
    public static string GetTableName(Type t) =>
        t.GetCustomAttribute<TableAttribute>()?.Name
        ?? throw new InvalidOperationException($"Type {t.Name} missing [Table]");

    public static IReadOnlyList<(string Column, PropertyInfo Property, bool IsKey)> GetColumns(Type t)
    {
        var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => new { Property = p, Attr = p.GetCustomAttribute<ColumnAttribute>() })
            .Where(x => x.Attr is not null)
            .OrderBy(x => x.Attr!.Order)
            .Select(x => (x.Attr!.Name, x.Property, x.Attr.IsKey))
            .ToList();
        return props;
    }

    public static string? GetKeyColumn(Type t) =>
        GetColumns(t).FirstOrDefault(c => c.IsKey).Column;
}
