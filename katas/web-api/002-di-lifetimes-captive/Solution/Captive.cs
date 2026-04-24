using Microsoft.Extensions.DependencyInjection;

namespace Solution;

public interface IScopedWork { int Id { get; } }
public sealed class ScopedWork : IScopedWork
{
    private static int _counter;
    public int Id { get; } = Interlocked.Increment(ref _counter);
}

public interface ISingletonConsumer { int CapturedId { get; } }
public sealed class SingletonConsumer : ISingletonConsumer
{
    private readonly IScopedWork _work;
    public SingletonConsumer(IScopedWork work) => _work = work;
    public int CapturedId => _work.Id;
}

public sealed class FactoryConsumer : ISingletonConsumer
{
    private readonly IServiceScopeFactory _scopes;
    public FactoryConsumer(IServiceScopeFactory scopes) => _scopes = scopes;

    public int CapturedId
    {
        get
        {
            using var scope = _scopes.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IScopedWork>().Id;
        }
    }
}

public static class Composition
{
    public static ServiceProvider BuildBroken()
    {
        var services = new ServiceCollection();
        services.AddScoped<IScopedWork, ScopedWork>();
        services.AddSingleton<ISingletonConsumer, SingletonConsumer>();
        // Validation OFF — lets us observe the captive dependency at runtime.
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = false,
            ValidateOnBuild = false
        });
    }

    public static ServiceProvider BuildWithScopeValidation()
    {
        var services = new ServiceCollection();
        services.AddScoped<IScopedWork, ScopedWork>();
        services.AddSingleton<ISingletonConsumer, SingletonConsumer>();
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
    }

    public static ServiceProvider BuildFactoryFix()
    {
        var services = new ServiceCollection();
        services.AddScoped<IScopedWork, ScopedWork>();
        services.AddSingleton<ISingletonConsumer, FactoryConsumer>();
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
    }
}
