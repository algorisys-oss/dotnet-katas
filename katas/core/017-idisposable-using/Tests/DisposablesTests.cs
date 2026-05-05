using Solution;
using Xunit;

namespace Tests;

public class DisposablesTests
{
    [Fact]
    public void Using_block_disposes_on_normal_exit()
    {
        var (name, disposed) = Demo.UsingBlockTriggersDisposeOnNormalExit();
        Assert.Equal("a.txt", name);
        Assert.True(disposed);
    }

    [Fact]
    public void Using_block_disposes_on_exception_too()
    {
        var (name, disposed) = Demo.UsingBlockTriggersDisposeOnException();
        Assert.Equal("b.txt", name);
        Assert.True(disposed);
    }

    [Fact]
    public void Forgetting_using_does_not_deterministically_dispose()
    {
        var n = Demo.CountDisposesIfYouManuallyForget();
        Assert.Equal(0, n);   // None disposed; GC eventually frees the heap object.
    }

    [Fact]
    public void Calling_Dispose_twice_is_safe()
    {
        var f = new FileLockManaged("x");
        f.Dispose();
        f.Dispose();
        Assert.True(f.Disposed);   // no exception
    }

    [Fact]
    public void Native_dispose_pattern_releases_managed_and_unmanaged()
    {
        var h = new FileHandleNative();
        h.Dispose();
        Assert.True(h.Disposed);
        Assert.True(h.ManagedReleased);
        Assert.True(h.UnmanagedReleased);
    }

    [Fact]
    public async Task Async_dispose_with_using_keyword()
    {
        AsyncResource? captured = null;
        await using (var r = new AsyncResource())
        {
            captured = r;
        }
        Assert.True(captured!.Disposed);
    }

    [Fact]
    public async Task Async_dispose_via_method_call()
    {
        var r = new AsyncResource();
        await r.DisposeAsync();
        Assert.True(r.Disposed);
    }
}
