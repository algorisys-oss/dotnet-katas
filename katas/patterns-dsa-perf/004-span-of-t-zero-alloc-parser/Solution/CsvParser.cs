namespace Solution;

public static class CsvParser
{
    public static (int A, int B, int C) ParseBroken(string line)
    {
        var parts = line.Split(',');
        return (int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]));
    }

    public static (int A, int B, int C) Parse(ReadOnlySpan<char> line)
    {
        var first = line.IndexOf(',');
        if (first < 0) throw new FormatException("missing first ','");

        var rest = line[(first + 1)..];
        var second = rest.IndexOf(',');
        if (second < 0) throw new FormatException("missing second ','");

        return (
            int.Parse(line[..first]),
            int.Parse(rest[..second]),
            int.Parse(rest[(second + 1)..])
        );
    }

    public static bool TryParse(ReadOnlySpan<char> line, out (int A, int B, int C) result)
    {
        result = default;

        var first = line.IndexOf(',');
        if (first < 0) return false;
        var rest = line[(first + 1)..];
        var second = rest.IndexOf(',');
        if (second < 0) return false;

        if (!int.TryParse(line[..first], out var a)) return false;
        if (!int.TryParse(rest[..second], out var b)) return false;
        if (!int.TryParse(rest[(second + 1)..], out var c)) return false;

        result = (a, b, c);
        return true;
    }

    public static (int A, int B, int C) Parse(string line) => Parse(line.AsSpan());
}
