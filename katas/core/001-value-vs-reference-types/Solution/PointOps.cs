using System.Runtime.InteropServices;

namespace Solution;

public struct Point
{
    public int X;
    public int Y;
}

public sealed class CPoint
{
    public int X;
    public int Y;
}

public static class PointOps
{
    public static void SetStructArrayX(Point[] arr, int index, int x) =>
        arr[index].X = x;

    public static void SetClassListX(List<CPoint> list, int index, int x) =>
        list[index].X = x;

    public static void SetStructListX_ReadMutateWriteback(List<Point> list, int index, int x)
    {
        var p = list[index];
        p.X = x;
        list[index] = p;
    }

    public static void SetStructListX_ViaSpan(List<Point> list, int index, int x)
    {
        var span = CollectionsMarshal.AsSpan(list);
        span[index].X = x;
    }
}
