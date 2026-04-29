using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Solution;
using Xunit;

namespace Tests;

public sealed class JwtAuthAppTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private JwtOptions _opts = null!;

    public async Task InitializeAsync()
    {
        _opts = new JwtOptions(
            Issuer: "kata-issuer",
            Audience: "kata-audience",
            SigningKey: RandomNumberGenerator.GetBytes(32),
            ClockSkew: TimeSpan.Zero);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        JwtAuthApp.Configure(builder.Services, _opts);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        JwtAuthApp.MapEndpoints(_app);

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private void SetBearer(string token) =>
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    [Fact]
    public async Task Public_endpoint_allows_anonymous()
    {
        var resp = await _client.GetAsync("/public");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Authenticated_endpoint_returns_401_without_token()
    {
        var resp = await _client.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Authenticated_endpoint_returns_200_with_valid_token()
    {
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "alice"),
        }, TimeSpan.FromMinutes(5));
        SetBearer(token);

        var resp = await _client.GetAsync("/me");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Admin_endpoint_returns_403_without_admin_role()
    {
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "bob"),
            new Claim("role", "user"),
        }, TimeSpan.FromMinutes(5));
        SetBearer(token);

        var resp = await _client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Admin_endpoint_returns_200_with_admin_role()
    {
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "carol"),
            new Claim("role", "admin"),
        }, TimeSpan.FromMinutes(5));
        SetBearer(token);

        var resp = await _client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Token_signed_with_wrong_key_returns_401()
    {
        var attackerKey = RandomNumberGenerator.GetBytes(32);
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "mallory"),
            new Claim("role", "admin"),
        }, TimeSpan.FromMinutes(5), overrideSigningKey: attackerKey);
        SetBearer(token);

        var resp = await _client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Token_with_wrong_issuer_returns_401()
    {
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "mallory"),
            new Claim("role", "admin"),
        }, TimeSpan.FromMinutes(5), overrideIssuer: "evil-issuer");
        SetBearer(token);

        var resp = await _client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Token_with_wrong_audience_returns_401()
    {
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "mallory"),
            new Claim("role", "admin"),
        }, TimeSpan.FromMinutes(5), overrideAudience: "other-app");
        SetBearer(token);

        var resp = await _client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Expired_token_is_rejected_with_zero_clock_skew()
    {
        var notBefore = DateTime.UtcNow.AddMinutes(-10);
        var token = JwtAuthApp.IssueToken(
            _opts,
            new[]
            {
                new Claim("sub", "alice"),
                new Claim("role", "admin"),
            },
            lifetime: TimeSpan.FromMinutes(-5),
            notBefore: notBefore);
        SetBearer(token);

        var resp = await _client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Payments_approve_requires_both_scope_and_verified_email()
    {
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "merchant"),
            new Claim("scope", "payments.approve"),
            new Claim("email_verified", "true"),
        }, TimeSpan.FromMinutes(5));
        SetBearer(token);

        var resp = await _client.PostAsync("/payments/approve", content: null);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Payments_approve_returns_403_when_only_scope_present()
    {
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "merchant"),
            new Claim("scope", "payments.approve"),
        }, TimeSpan.FromMinutes(5));
        SetBearer(token);

        var resp = await _client.PostAsync("/payments/approve", content: null);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Payments_approve_returns_403_when_only_email_verified_present()
    {
        var token = JwtAuthApp.IssueToken(_opts, new[]
        {
            new Claim("sub", "merchant"),
            new Claim("email_verified", "true"),
        }, TimeSpan.FromMinutes(5));
        SetBearer(token);

        var resp = await _client.PostAsync("/payments/approve", content: null);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }
}
