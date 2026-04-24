using Solution;
using Xunit;

namespace Tests;

public class PointOpsTests
{
    [Fact]
    public void Struct_array_mutation_works()
    {
        var arr = new[] { new Point { X = 0, Y = 0 } };
        PointOps.SetStructArrayX(arr, 0, 42);
        Assert.Equal(42, arr[0].X);
    }

    [Fact]
    public void Class_list_mutation_works()
    {
        var list = new List<CPoint> { new CPoint { X = 0, Y = 0 } };
        PointOps.SetClassListX(list, 0, 42);
        Assert.Equal(42, list[0].X);
    }

    [Fact]
    public void Struct_list_read_mutate_writeback_works()
    {
        var list = new List<Point> { new Point { X = 0, Y = 0 } };
        PointOps.SetStructListX_ReadMutateWriteback(list, 0, 42);
        Assert.Equal(42, list[0].X);
    }

    [Fact]
    public void Struct_list_via_span_works()
    {
        var list = new List<Point> { new Point { X = 0, Y = 0 } };
        PointOps.SetStructListX_ViaSpan(list, 0, 42);
        Assert.Equal(42, list[0].X);
    }

    [Fact]
    public void Struct_copy_via_value_does_not_mutate_source()
    {
        var source = new Point { X = 0, Y = 0 };
        Mutate(source);
        Assert.Equal(0, source.X);

        static void Mutate(Point p) { p.X = 99; }
    }
}
