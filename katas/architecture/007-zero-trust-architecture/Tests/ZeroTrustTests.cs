using Solution;
using Xunit;

namespace Tests;

public class ZeroTrustTests
{
    private static string Token(string userId, string roles, string issuer = "kata-issuer", long? expiresIn = null)
    {
        var expiry = DateTimeOffset.UtcNow.AddSeconds(expiresIn ?? 60).ToUnixTimeSeconds();
        return $"{userId}|{roles}|{issuer}|{expiry}|valid";
    }

    [Fact]
    public void Valid_token_with_required_role_proceeds_and_audits_allow()
    {
        var audit = new InMemoryAuditLog();
        var gw = new ZeroTrustGateway(new JwtLikeValidator("kata-issuer"), audit);

        var result = gw.Execute(
            Token("alex", "admin"),
            "/orders",
            new HashSet<string> { "admin" },
            p => $"hello {p.UserId}");

        Assert.Equal("hello alex", result);
        var entry = audit.Entries.Single();
        Assert.True(entry.Allowed);
        Assert.Equal("alex", entry.UserId);
    }

    [Fact]
    public void Missing_role_is_denied_and_audited()
    {
        var audit = new InMemoryAuditLog();
        var gw = new ZeroTrustGateway(new JwtLikeValidator("kata-issuer"), audit);

        Assert.Throws<UnauthorizedAccessException>(() =>
            gw.Execute(
                Token("alex", "viewer"),
                "/admin",
                new HashSet<string> { "admin" },
                _ => "never"));

        var entry = audit.Entries.Single();
        Assert.False(entry.Allowed);
        Assert.Equal("missing roles", entry.Reason);
    }

    [Fact]
    public void Expired_token_is_denied_and_audited_as_unauthenticated()
    {
        var audit = new InMemoryAuditLog();
        var gw = new ZeroTrustGateway(new JwtLikeValidator("kata-issuer"), audit);

        Assert.Throws<TokenInvalidException>(() =>
            gw.Execute(
                Token("alex", "admin", expiresIn: -10),
                "/orders",
                new HashSet<string> { "admin" },
                _ => "never"));

        var entry = audit.Entries.Single();
        Assert.False(entry.Allowed);
        Assert.Equal("<unauthenticated>", entry.UserId);
        Assert.Equal("expired", entry.Reason);
    }

    [Fact]
    public void Wrong_issuer_is_rejected()
    {
        var audit = new InMemoryAuditLog();
        var gw = new ZeroTrustGateway(new JwtLikeValidator("kata-issuer"), audit);

        Assert.Throws<TokenInvalidException>(() =>
            gw.Execute(
                Token("alex", "admin", issuer: "evil-issuer"),
                "/orders",
                new HashSet<string> { "admin" },
                _ => "never"));

        Assert.Equal("issuer mismatch", audit.Entries.Single().Reason);
    }

    [Fact]
    public void Every_call_is_audited_regardless_of_outcome()
    {
        var audit = new InMemoryAuditLog();
        var gw = new ZeroTrustGateway(new JwtLikeValidator("kata-issuer"), audit);

        // Mix of allows + denies.
        try { gw.Execute(Token("alex", "admin"), "/orders", new HashSet<string> { "admin" }, _ => "ok"); } catch { }
        try { gw.Execute(Token("alex", "viewer"), "/admin", new HashSet<string> { "admin" }, _ => "no"); } catch { }
        try { gw.Execute("bad-token", "/orders", new HashSet<string> { "admin" }, _ => "no"); } catch { }

        Assert.Equal(3, audit.Entries.Count);
        Assert.Equal(1, audit.Entries.Count(e => e.Allowed));
        Assert.Equal(2, audit.Entries.Count(e => !e.Allowed));
    }
}
