using Solution;
using Xunit;

namespace Tests;

public class CustomAttributesTests
{
    [Fact]
    public void Table_attribute_provides_table_name()
    {
        Assert.Equal("orders", AttributeReader.GetTableName(typeof(OrderRow)));
    }

    [Fact]
    public void Type_without_table_attribute_throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AttributeReader.GetTableName(typeof(string)));
    }

    [Fact]
    public void Columns_returned_only_for_attributed_properties()
    {
        var cols = AttributeReader.GetColumns(typeof(OrderRow));
        var names = cols.Select(c => c.Column).ToArray();
        Assert.Equal(new[] { "order_id", "customer", "total_cents" }, names);
        Assert.DoesNotContain("Internal", names);
    }

    [Fact]
    public void Columns_are_sorted_by_Order_property()
    {
        var cols = AttributeReader.GetColumns(typeof(OrderRow));
        Assert.Equal(new[] { "order_id", "customer", "total_cents" }, cols.Select(c => c.Column));
    }

    [Fact]
    public void Key_column_is_identified()
    {
        Assert.Equal("order_id", AttributeReader.GetKeyColumn(typeof(OrderRow)));
    }

    [Fact]
    public void Property_info_is_usable_to_read_values()
    {
        var row = new OrderRow { Id = 7, Customer = "alex", Total = 1500, Internal = "secret" };
        var cols = AttributeReader.GetColumns(typeof(OrderRow));
        var customer = cols.First(c => c.Column == "customer").Property.GetValue(row);
        Assert.Equal("alex", customer);
    }
}
