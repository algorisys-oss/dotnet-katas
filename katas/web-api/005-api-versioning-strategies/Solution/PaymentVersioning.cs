namespace Solution;

public sealed record PaymentV1(decimal Amount, string Currency);
public sealed record Money(long Minor, string Currency);
public sealed record PaymentV2(Money Amount);

public sealed record PaymentRecord(int Id, decimal Amount, string Currency);

public sealed class PaymentMapper
{
    public static PaymentV1 ToV1(PaymentRecord r) =>
        new PaymentV1(r.Amount, r.Currency);

    public static PaymentV2 ToV2(PaymentRecord r)
    {
        var minorUnits = CurrencyDecimals(r.Currency);
        var minor = (long)Math.Round(r.Amount * (decimal)Math.Pow(10, minorUnits));
        return new PaymentV2(new Money(minor, r.Currency));
    }

    private static int CurrencyDecimals(string currency) => currency switch
    {
        "JPY" => 0,
        "BHD" or "KWD" or "OMR" => 3,
        _ => 2
    };
}

public enum ApiSource { UrlSegment, Query, Header, MediaType }

public static class ApiVersionResolver
{
    public static int Resolve(
        string path,
        IReadOnlyDictionary<string, string> query,
        IReadOnlyDictionary<string, string> headers,
        out ApiSource source)
    {
        // URL segment — first wins, most authoritative in public APIs
        if (path.StartsWith("/v", StringComparison.Ordinal))
        {
            var end = path.IndexOf('/', 2);
            var segment = end < 0 ? path.AsSpan(2) : path.AsSpan(2, end - 2);
            if (int.TryParse(segment, out var v)) { source = ApiSource.UrlSegment; return v; }
        }

        if (query.TryGetValue("api-version", out var qv) && int.TryParse(qv.Split('.')[0], out var qVer))
            { source = ApiSource.Query; return qVer; }

        if (headers.TryGetValue("Api-Version", out var hv) && int.TryParse(hv.Split('.')[0], out var hVer))
            { source = ApiSource.Header; return hVer; }

        if (headers.TryGetValue("Accept", out var accept))
        {
            const string prefix = "application/vnd.acme.v";
            var idx = accept.IndexOf(prefix, StringComparison.Ordinal);
            if (idx >= 0)
            {
                var after = accept.AsSpan(idx + prefix.Length);
                var plus = after.IndexOf('+');
                if (plus > 0 && int.TryParse(after[..plus], out var mVer))
                    { source = ApiSource.MediaType; return mVer; }
            }
        }

        source = ApiSource.UrlSegment;
        return 1; // default
    }
}
