using Solution;
using Xunit;

namespace Tests;

public class PagedListTests
{
    private static CustomerStore SeedStore(int n = 50)
    {
        var store = new CustomerStore();
        var rng = new Random(42);
        var firstNames = new[] { "Alex", "Priya", "Bob", "Sneha", "Arjun", "Meera" };
        for (int i = 1; i <= n; i++)
            store.All.Add(new Customer(
                i,
                $"{firstNames[rng.Next(firstNames.Length)]}-{i}",
                $"u{i}@example.com",
                new DateTime(2024, 1, 1).AddDays(i)));
        return store;
    }

    [Fact]
    public void Offset_returns_correct_page_size()
    {
        var store = SeedStore(50);
        var page = CustomerQueries.ListOffset(store, page: 1, pageSize: 10, null, "id", false);
        Assert.Equal(10, page.Items.Count);
        Assert.Equal(50, page.TotalCount);
        Assert.Equal(5, page.TotalPages);
    }

    [Fact]
    public void Offset_pagesize_is_capped_at_100()
    {
        var store = SeedStore(200);
        var page = CustomerQueries.ListOffset(store, page: 1, pageSize: 1000, null, "id", false);
        Assert.Equal(100, page.Items.Count);
        Assert.Equal(100, page.PageSize);     // cap applied
    }

    [Fact]
    public void Offset_filter_narrows_results()
    {
        var store = SeedStore(30);
        store.All.Add(new Customer(99999, "ZZZ-Special", "z@example.com", DateTime.UtcNow));

        var page = CustomerQueries.ListOffset(store, 1, 50, "Special", "id", false);
        Assert.Single(page.Items);
        Assert.Contains("Special", page.Items[0].Name);
    }

    [Fact]
    public void Offset_sorting_works_in_both_directions()
    {
        var store = SeedStore(20);
        var asc = CustomerQueries.ListOffset(store, 1, 20, null, "id", false);
        var desc = CustomerQueries.ListOffset(store, 1, 20, null, "id", true);

        Assert.Equal(1, asc.Items.First().Id);
        Assert.Equal(20, asc.Items.Last().Id);
        Assert.Equal(20, desc.Items.First().Id);
        Assert.Equal(1, desc.Items.Last().Id);
    }

    [Fact]
    public void Cursor_pagination_walks_through_all_items()
    {
        var store = SeedStore(25);
        int? cursor = null;
        var seen = new List<int>();

        do
        {
            var page = CustomerQueries.ListByCursor(store, cursor, pageSize: 7);
            seen.AddRange(page.Items.Select(c => c.Id));
            cursor = page.NextCursor;
        } while (cursor is not null);

        Assert.Equal(25, seen.Count);
        Assert.Equal(seen, seen.OrderBy(x => x));   // strictly ascending
    }

    [Fact]
    public void Cursor_returns_null_NextCursor_on_final_page()
    {
        var store = SeedStore(5);
        var page = CustomerQueries.ListByCursor(store, afterId: null, pageSize: 10);
        Assert.Equal(5, page.Items.Count);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public void Cursor_does_not_re_emit_seen_items_when_data_grows_mid_iteration()
    {
        // The strength of cursor: stable iteration even as new items are added.
        var store = SeedStore(10);

        var firstPage = CustomerQueries.ListByCursor(store, null, pageSize: 5);
        Assert.Equal(5, firstPage.Items.Count);

        // Add a new item with a NEW Id during iteration.
        store.All.Add(new Customer(11, "newcomer", "n@example.com", DateTime.UtcNow));

        var secondPage = CustomerQueries.ListByCursor(store, firstPage.NextCursor, pageSize: 5);
        // We continue from cursor=5 → see 6,7,8,9,10. NewItem (id 11) appears as next.
        Assert.DoesNotContain(secondPage.Items, c => c.Id <= 5);
    }
}
