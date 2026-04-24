using Microsoft.Extensions.DependencyInjection;
using Solution;
using Xunit;

namespace Tests;

public class CaptiveTests
{
    [Fact]
    public void Broken_singleton_captures_one_scoped_instance_forever()
    {
        using var sp = Composition.BuildBroken();
        int id1;
        int id2;

        using (var scope1 = sp.CreateScope())
        {
            id1 = scope1.ServiceProvider.GetRequiredService<ISingletonConsumer>().CapturedId;
        }
        using (var scope2 = sp.CreateScope())
        {
            id2 = scope2.ServiceProvider.GetRequiredService<ISingletonConsumer>().CapturedId;
        }

        Assert.Equal(id1, id2); // captured once at first resolution — scope never refreshed it.
    }

    [Fact]
    public void ValidateOnBuild_catches_captive_dependency_at_build_time()
    {
        // ValidateScopes + ValidateOnBuild walks every singleton at build time
        // and rejects captive scoped deps before the app even starts.
        var ex = Assert.ThrowsAny<Exception>(() => Composition.BuildWithScopeValidation());
        Assert.Contains("scoped service", ex.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("singleton", ex.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FactoryFix_creates_fresh_scoped_instance_per_call()
    {
        using var sp = Composition.BuildFactoryFix();
        var consumer = sp.GetRequiredService<ISingletonConsumer>();
        Assert.NotEqual(consumer.CapturedId, consumer.CapturedId);
    }
}
