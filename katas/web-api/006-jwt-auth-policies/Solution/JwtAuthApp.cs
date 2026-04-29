using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Solution;

public sealed record JwtOptions(
    string Issuer,
    string Audience,
    byte[] SigningKey,
    TimeSpan ClockSkew);

public static class JwtAuthApp
{
    public const string AdminPolicy = "RequireAdmin";
    public const string PaymentsApproverPolicy = "PaymentsApprover";

    public static void Configure(IServiceCollection services, JwtOptions options)
    {
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = options.Issuer,
                    ValidateAudience = true,
                    ValidAudience = options.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(options.SigningKey),
                    ValidateLifetime = true,
                    ClockSkew = options.ClockSkew,
                    NameClaimType = "sub",
                    RoleClaimType = "role",
                };
            });

        services.AddAuthorization(o =>
        {
            o.AddPolicy(AdminPolicy, p => p.RequireRole("admin"));
            o.AddPolicy(PaymentsApproverPolicy, p => p
                .RequireClaim("scope", "payments.approve")
                .RequireClaim("email_verified", "true"));
        });
    }

    public static void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/public", () => Results.Ok("ok"))
            .AllowAnonymous();

        app.MapGet("/me", (ClaimsPrincipal user) =>
                Results.Ok(user.Identity?.Name ?? "anonymous"))
            .RequireAuthorization();

        app.MapGet("/admin", () => Results.Ok("admin-area"))
            .RequireAuthorization(AdminPolicy);

        app.MapPost("/payments/approve", () => Results.Ok("approved"))
            .RequireAuthorization(PaymentsApproverPolicy);
    }

    public static string IssueToken(
        JwtOptions options,
        IEnumerable<Claim> claims,
        TimeSpan lifetime,
        DateTime? notBefore = null,
        byte[]? overrideSigningKey = null,
        string? overrideIssuer = null,
        string? overrideAudience = null)
    {
        var key = new SymmetricSecurityKey(overrideSigningKey ?? options.SigningKey);
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: overrideIssuer ?? options.Issuer,
            audience: overrideAudience ?? options.Audience,
            claims: claims,
            notBefore: notBefore ?? now,
            expires: now.Add(lifetime),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
