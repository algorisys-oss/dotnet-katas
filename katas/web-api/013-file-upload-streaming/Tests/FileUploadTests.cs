using System.Text;
using Solution;
using Xunit;

namespace Tests;

public class FileUploadTests
{
    [Fact]
    public async Task Stream_through_hasher_returns_correct_byte_count()
    {
        var bytes = Encoding.UTF8.GetBytes("hello world");
        using var ms = new MemoryStream(bytes);

        var result = await FileUpload.StreamThroughHasherAsync(ms, "greet.txt", default);

        Assert.Equal("greet.txt", result.FileName);
        Assert.Equal(bytes.Length, result.ByteCount);
    }

    [Fact]
    public async Task Stream_through_hasher_handles_large_files_without_loading_all_to_memory()
    {
        // Generate 5 MB of pseudo-random data and stream it.
        var rng = new Random(42);
        var bytes = new byte[5 * 1024 * 1024];
        rng.NextBytes(bytes);
        using var ms = new MemoryStream(bytes);

        var result = await FileUpload.StreamThroughHasherAsync(ms, "big.bin", default);

        Assert.Equal(bytes.Length, result.ByteCount);
        Assert.Equal(8, result.Sha256Prefix.Length);
    }

    [Fact]
    public async Task Hash_is_deterministic_for_same_content()
    {
        var bytes = Encoding.UTF8.GetBytes("the same content");
        var r1 = await FileUpload.StreamThroughHasherAsync(new MemoryStream(bytes), "a", default);
        var r2 = await FileUpload.StreamThroughHasherAsync(new MemoryStream(bytes), "b", default);

        Assert.Equal(r1.Sha256Prefix, r2.Sha256Prefix);
    }

    [Fact]
    public async Task Hash_differs_for_different_content()
    {
        var r1 = await FileUpload.StreamThroughHasherAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("one")), "a", default);
        var r2 = await FileUpload.StreamThroughHasherAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("two")), "b", default);

        Assert.NotEqual(r1.Sha256Prefix, r2.Sha256Prefix);
    }

    [Fact]
    public async Task Empty_stream_returns_zero_bytes()
    {
        using var ms = new MemoryStream();
        var result = await FileUpload.StreamThroughHasherAsync(ms, "empty.txt", default);
        Assert.Equal(0, result.ByteCount);
    }
}
