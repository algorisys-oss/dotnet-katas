using Solution;
using Xunit;

namespace Tests;

public class QueryEngineTests
{
    [Fact]
    public void EvensOver_filters_correctly()
    {
        var result = QueryEngine.EvensOver(new[] { 1, 2, 3, 4, 5, 6 }, 3).ToList();
        Assert.Equal(new[] { 4, 6 }, result);
    }

    [Fact]
    public void Where_re_evaluates_against_the_underlying_source_each_time()
    {
        var list = new List<int> { 1, 2 };
        var query = QueryEngine.EvensOver(list, 0);

        Assert.Single(query);

        list.Add(4);
        list.Add(6);

        Assert.Equal(3, query.Count());
    }

    [Fact]
    public void Where_does_not_run_the_predicate_until_enumerated()
    {
        var counter = new Counter();
        var source = new[] { 1, 2, 3 };

        var query = source.Where(x => { counter.Bump(); return true; });
        Assert.Equal(0, counter.Calls);

        var n = query.Count();
        Assert.Equal(3, counter.Calls);
        Assert.Equal(3, n);

        query.Count();
        Assert.Equal(6, counter.Calls);
    }

    [Fact]
    public void EnumerateCount_runs_the_predicate_once_per_element()
    {
        var counter = new Counter();
        QueryEngine.EnumerateCount(new[] { 10, 20, 30, 40 }, counter);
        Assert.Equal(4, counter.Calls);
    }

    [Fact]
    public void Materialize_breaks_the_link_to_the_source()
    {
        var list = new List<int> { 1, 2, 3 };
        var snapshot = QueryEngine.Materialize(list.Where(_ => true));
        list.Add(4);
        Assert.Equal(new[] { 1, 2, 3 }, snapshot);
    }

    [Fact]
    public void BrokenForLoopClosures_each_thunk_captures_its_own_local()
    {
        var thunks = QueryEngine.BrokenForLoopClosures(3);
        Assert.Equal(new[] { 0, 1, 2 }, thunks.Select(t => t()));
    }

    [Fact]
    public void CapturedByForeach_each_thunk_captures_its_own_iteration_variable()
    {
        var thunks = QueryEngine.CapturedByForeach(3);
        Assert.Equal(new[] { 0, 1, 2 }, thunks.Select(t => t()));
    }
}
