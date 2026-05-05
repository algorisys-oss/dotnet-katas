namespace Solution;

public static class RefOut
{
    // ref — caller passes an INITIALISED variable; method may read AND write it.
    public static void Increment(ref int counter)
    {
        counter++;
    }

    // out — method MUST assign before returning; caller's variable starts uninitialised.
    public static void DivMod(int dividend, int divisor, out int quotient, out int remainder)
    {
        quotient = dividend / divisor;
        remainder = dividend % divisor;
    }

    // The TryParse pattern — out + bool return is canonical for "may fail" parsing.
    public static bool TryParseTemperature(string input, out double celsius)
    {
        if (double.TryParse(input, out var v))
        {
            celsius = v;
            return true;
        }
        celsius = 0;
        return false;
    }

    // Modern alternative: tuple return. No out parameter; cleaner at the call site.
    public static (int Quotient, int Remainder) DivModTuple(int dividend, int divisor) =>
        (dividend / divisor, dividend % divisor);

    // Even more modern: pattern-friendly Result-style return.
    public static (bool Ok, double Value) TryParseAsTuple(string input) =>
        double.TryParse(input, out var v) ? (true, v) : (false, 0);

    // Reference-type ref — rare. Lets the method REASSIGN the caller's variable to a different object.
    // Without ref, the method can mutate the object's fields but can't replace the object itself.
    public static void ReplaceWithUpper(ref string s)
    {
        s = s.ToUpperInvariant();   // assigns a new string back to the caller's variable
    }

    // For comparison — without ref, this assigns to the local copy and the caller sees no change.
    public static void TryReplaceWithUpperWithoutRef(string s)
    {
        s = s.ToUpperInvariant();   // local re-binding; caller's variable untouched
    }

    // in — pass-by-reference but read-only. Avoids defensive copies for large structs without
    // letting the method mutate. Niche but useful for perf.
    public static double Distance(in Point a, in Point b) =>
        Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}

public readonly struct Point
{
    public double X { get; }
    public double Y { get; }
    public Point(double x, double y) { X = x; Y = y; }
}
