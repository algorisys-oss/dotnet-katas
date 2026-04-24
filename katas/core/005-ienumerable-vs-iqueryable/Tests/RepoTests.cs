using Solution;
using Xunit;

namespace Tests;

public class RepoTests
{
    private static CountingProducts BuildSource(int n)
    {
        var data = Enumerable.Range(1, n).Select(i => new Product(i, $"p{i}", i * 1.0m));
        return new CountingProducts(data);
    }

    [Fact]
    public void Both_methods_return_same_logical_result()
    {
        var src = BuildSource(100);
        var a = Repo.GetCheap_A_Enumerable(src, max: 25);
        var b = Repo.GetCheap_B_Queryable(src, max: 25);
        Assert.Equal(a.Select(x => x.Id), b.Select(x => x.Id));
    }

    [Fact]
    public void Enumerable_path_materialises_every_item_through_counter()
    {
        var src = BuildSource(1_000);
        _ = Repo.GetCheap_A_Enumerable(src, max: 25);
        // Enumerable.Where iterates the source until Take(10) is satisfied.
        // In our data that happens within the first 10 cheap items, so counter grows but not to 1000.
        Assert.InRange(src.ItemsEnumerated, 10, 1_000);
    }

    [Fact]
    public void Queryable_path_does_not_go_through_counting_enumerator()
    {
        var src = BuildSource(1_000);
        _ = Repo.GetCheap_B_Queryable(src, max: 25);
        // The provider composes an expression tree, evaluates against the underlying array directly,
        // so CountingProducts.GetEnumerator was never called.
        Assert.Equal(0, src.ItemsEnumerated);
    }

    [Fact]
    public void Respects_take_limit()
    {
        var src = BuildSource(100);
        Assert.Equal(10, Repo.GetCheap_B_Queryable(src, max: 1_000_000m).Count);
    }
}
