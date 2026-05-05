using Solution;
using Xunit;

namespace Tests;

public class LinqLookupsTests
{
    private static User[] Sample =>
    [
        new(1, "alex@example.com", Active: true),
        new(2, "bob@example.com", Active: true),
        new(3, "alex@example.com", Active: false),  // duplicate email, different user
    ];

    [Fact]
    public void FirstOrDefault_returns_match()
    {
        var u = LinqLookups.FirstActiveByEmail(Sample, "alex@example.com");
        Assert.NotNull(u);
        Assert.Equal(1, u!.Id);
    }

    [Fact]
    public void FirstOrDefault_returns_null_when_no_match()
    {
        var u = LinqLookups.FirstActiveByEmail(Sample, "missing@example.com");
        Assert.Null(u);
    }

    [Fact]
    public void FirstOrDefault_does_NOT_throw_on_multiple_matches()
    {
        // Two active users with same email (1 and a hypothetical) — pretend.
        var users = new[]
        {
            new User(1, "x@y.com", true),
            new User(2, "x@y.com", true),
        };
        var u = LinqLookups.FirstActiveByEmail(users, "x@y.com");
        Assert.NotNull(u);
        Assert.Equal(1, u!.Id);
    }

    [Fact]
    public void SingleOrDefault_returns_match_when_exactly_one()
    {
        var u = LinqLookups.SingleActiveByEmail(Sample, "bob@example.com");
        Assert.NotNull(u);
        Assert.Equal(2, u!.Id);
    }

    [Fact]
    public void SingleOrDefault_returns_null_when_zero_matches()
    {
        var u = LinqLookups.SingleActiveByEmail(Sample, "missing@example.com");
        Assert.Null(u);
    }

    [Fact]
    public void SingleOrDefault_THROWS_on_multiple_matches()
    {
        var users = new[]
        {
            new User(1, "x@y.com", true),
            new User(2, "x@y.com", true),
        };
        Assert.Throws<InvalidOperationException>(
            () => LinqLookups.SingleActiveByEmail(users, "x@y.com"));
    }

    [Fact]
    public void First_throws_when_no_match()
    {
        Assert.Throws<InvalidOperationException>(
            () => LinqLookups.FirstByEmail(Sample, "nope@example.com"));
    }

    [Fact]
    public void Single_throws_on_zero_or_multiple()
    {
        Assert.Throws<InvalidOperationException>(
            () => LinqLookups.SingleByEmail(Sample, "nope@example.com"));
        Assert.Throws<InvalidOperationException>(
            () => LinqLookups.SingleByEmail(Sample, "alex@example.com"));   // 2 matches
    }
}
