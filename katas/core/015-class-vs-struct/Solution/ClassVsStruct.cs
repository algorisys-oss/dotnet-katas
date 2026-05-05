namespace Solution;

// Class — reference type. Allocated on the heap. Variables hold a reference.
public class PointClass
{
    public int X { get; set; }
    public int Y { get; set; }
}

// Struct — value type. Lives on the stack (or inline in the parent object).
// Each assignment is a COPY of the bytes.
public struct PointStruct
{
    public int X;
    public int Y;
    public PointStruct(int x, int y) { X = x; Y = y; }
}

// Readonly struct — copy-on-pass without defensive copies. Best for tiny value types.
public readonly struct ReadonlyPoint
{
    public int X { get; }
    public int Y { get; }
    public ReadonlyPoint(int x, int y) { X = x; Y = y; }
}

public static class CopySemantics
{
    // Class is reference-shared: mutating `a` is visible through `b`.
    public static (int Ax, int Ay, int Bx, int By) ClassAlias()
    {
        var a = new PointClass { X = 1, Y = 2 };
        var b = a;
        b.X = 99;
        return (a.X, a.Y, b.X, b.Y);
    }

    // Struct is value-copied: mutating `a` is independent of `b`.
    public static (int Ax, int Ay, int Bx, int By) StructCopy()
    {
        var a = new PointStruct(1, 2);
        var b = a;
        b.X = 99;
        return (a.X, a.Y, b.X, b.Y);
    }

    // Passing a struct to a method copies it. Caller's value is untouched.
    public static PointStruct PassByValue(PointStruct p)
    {
        p.X = 999;
        return p;
    }

    // Use `ref` to mutate the caller's struct.
    public static void PassByRef(ref PointStruct p)
    {
        p.X = 999;
    }
}
