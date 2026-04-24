using Solution;
using Xunit;

namespace Tests;

public class SingletonTests
{
    [Fact]
    public void V1_all_threads_see_same_instance_once()
    {
        var instances = Enumerable.Range(0, 100).AsParallel().Select(_ => V1_Static.Instance).ToList();
        Assert.All(instances, i => Assert.Same(V1_Static.Instance, i));
        Assert.Equal(1, V1_Static.CtorCalls);
    }

    [Fact]
    public void V3_Lazy_ctor_runs_exactly_once_under_concurrency()
    {
        var instances = Enumerable.Range(0, 500).AsParallel().Select(_ => V3_Lazy.Instance).ToList();
        Assert.All(instances, i => Assert.Same(V3_Lazy.Instance, i));
        Assert.Equal(1, V3_Lazy.CtorCalls);
    }

    [Fact]
    public void V4_DoubleCheck_ctor_runs_exactly_once_under_concurrency()
    {
        var instances = Enumerable.Range(0, 500).AsParallel().Select(_ => V4_DoubleCheck.Instance).ToList();
        Assert.All(instances, i => Assert.Same(V4_DoubleCheck.Instance, i));
        Assert.Equal(1, V4_DoubleCheck.CtorCalls);
    }

    [Fact]
    public void V5_NestedHolder_same_guarantees()
    {
        var instances = Enumerable.Range(0, 500).AsParallel().Select(_ => V5_NestedHolder.Instance).ToList();
        Assert.All(instances, i => Assert.Same(V5_NestedHolder.Instance, i));
        Assert.Equal(1, V5_NestedHolder.CtorCalls);
    }
}
