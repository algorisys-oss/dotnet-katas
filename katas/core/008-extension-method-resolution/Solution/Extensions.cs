namespace Solution;

public class Greeter
{
    public string Name { get; init; } = "world";
    public string Hello() => $"hello from instance, {Name}";
}

public static class GreeterExtensions
{
    // Same name as instance method. Compiler must pick one.
    public static string Hello(this Greeter g) => $"hello from extension, {g.Name}";

    public static int LengthOrZero(this string? s) => s?.Length ?? 0;

    public static string Tagged<T>(this T value, string tag) => $"[{tag}]{value}";
}

public static class CallSites
{
    public static string CallHelloOnInstance() => new Greeter().Hello();

    public static string CallHelloAsExtensionExplicitly() =>
        GreeterExtensions.Hello(new Greeter());

    public static int LengthOrZeroOnNull()
    {
        string? s = null;
        return s.LengthOrZero();
    }

    public static string TaggedInt() => 42.Tagged("answer");
}
