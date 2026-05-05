namespace Solution;

// Zero Trust kernel: every call is authenticated AND authorised AND audited,
// regardless of network position. No "internal = trusted" shortcut.

public sealed record Principal(string UserId, IReadOnlySet<string> Roles, string Issuer, DateTimeOffset ExpiresAt);

public class TokenInvalidException : Exception
{
    public TokenInvalidException(string reason) : base(reason) { }
}

public interface ITokenValidator
{
    Principal Validate(string token);
}

// Toy validator. Real systems use JWT signature + issuer + audience + expiry checks.
public class JwtLikeValidator : ITokenValidator
{
    private readonly string _expectedIssuer;
    public JwtLikeValidator(string expectedIssuer) => _expectedIssuer = expectedIssuer;

    public Principal Validate(string token)
    {
        // token format for the kata: "userId|role1,role2|issuer|expiresUnixSeconds|signature"
        var parts = token.Split('|');
        if (parts.Length != 5) throw new TokenInvalidException("malformed");

        var (userId, rolesCsv, issuer, expiryStr, signature) = (parts[0], parts[1], parts[2], parts[3], parts[4]);

        if (issuer != _expectedIssuer) throw new TokenInvalidException("issuer mismatch");
        if (signature != "valid") throw new TokenInvalidException("signature invalid");

        if (!long.TryParse(expiryStr, out var expiryUnix))
            throw new TokenInvalidException("expiry malformed");
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiryUnix);
        if (expiresAt < DateTimeOffset.UtcNow) throw new TokenInvalidException("expired");

        var roles = rolesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        return new Principal(userId, roles, issuer, expiresAt);
    }
}

public sealed record AuditEntry(DateTimeOffset At, string UserId, string Resource, bool Allowed, string? Reason = null);

public interface IAuditLog
{
    void Record(AuditEntry entry);
    IReadOnlyList<AuditEntry> Entries { get; }
}

public class InMemoryAuditLog : IAuditLog
{
    private readonly List<AuditEntry> _entries = new();
    public void Record(AuditEntry entry) => _entries.Add(entry);
    public IReadOnlyList<AuditEntry> Entries => _entries.AsReadOnly();
}

// The zero-trust gateway: every call goes through here.
// 1. Authenticate (validate token).
// 2. Authorize (check policy for the requested resource + action).
// 3. Audit (record the decision, allowed or denied).
public class ZeroTrustGateway
{
    private readonly ITokenValidator _validator;
    private readonly IAuditLog _audit;

    public ZeroTrustGateway(ITokenValidator validator, IAuditLog audit)
    {
        _validator = validator;
        _audit = audit;
    }

    public T Execute<T>(string token, string resource, IReadOnlySet<string> requiredRoles, Func<Principal, T> work)
    {
        Principal principal;
        try { principal = _validator.Validate(token); }
        catch (TokenInvalidException ex)
        {
            _audit.Record(new AuditEntry(DateTimeOffset.UtcNow, "<unauthenticated>", resource, false, ex.Message));
            throw;
        }

        if (!requiredRoles.Overlaps(principal.Roles))
        {
            _audit.Record(new AuditEntry(DateTimeOffset.UtcNow, principal.UserId, resource, false, "missing roles"));
            throw new UnauthorizedAccessException($"required roles: {string.Join(",", requiredRoles)}");
        }

        _audit.Record(new AuditEntry(DateTimeOffset.UtcNow, principal.UserId, resource, true));
        return work(principal);
    }
}
