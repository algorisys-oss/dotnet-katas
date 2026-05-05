namespace Solution;

// A managed-only disposable. Standard pattern.
public class FileLockManaged : IDisposable
{
    public bool Disposed { get; private set; }
    public string Name { get; }
    private readonly Action<string>? _onDispose;

    public FileLockManaged(string name, Action<string>? onDispose = null)
    {
        Name = name;
        _onDispose = onDispose;
    }

    public void Dispose()
    {
        if (Disposed) return;
        _onDispose?.Invoke(Name);
        Disposed = true;
    }
}

// Holds an unmanaged-style resource — needs the full Dispose pattern with finalizer.
public class FileHandleNative : IDisposable
{
    public bool Disposed { get; private set; }
    public bool ManagedReleased { get; private set; }
    public bool UnmanagedReleased { get; private set; }

    protected virtual void Dispose(bool disposing)
    {
        if (Disposed) return;

        if (disposing)
        {
            // Release managed resources (close DbConnection, dispose nested IDisposable, etc.).
            ManagedReleased = true;
        }

        // Release unmanaged resources (free pointers, native handles).
        UnmanagedReleased = true;

        Disposed = true;
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);     // skip finalizer since we cleaned up explicitly
    }

    ~FileHandleNative()
    {
        // Reached only if Dispose() was never called — last-resort cleanup.
        Dispose(disposing: false);
    }
}

// IAsyncDisposable — for async cleanup (network connections, async streams).
public class AsyncResource : IAsyncDisposable
{
    public bool Disposed { get; private set; }

    public async ValueTask DisposeAsync()
    {
        if (Disposed) return;
        await Task.Yield();             // simulate async cleanup
        Disposed = true;
    }
}

public static class Demo
{
    public static (string Name, bool Disposed) UsingBlockTriggersDisposeOnNormalExit()
    {
        FileLockManaged? capturedRef = null;
        using (var f = new FileLockManaged("a.txt"))
        {
            capturedRef = f;
            // do work
        }   // Dispose called here
        return (capturedRef.Name, capturedRef.Disposed);
    }

    public static (string Name, bool Disposed) UsingBlockTriggersDisposeOnException()
    {
        FileLockManaged? capturedRef = null;
        try
        {
            using var f = new FileLockManaged("b.txt");
            capturedRef = f;
            throw new InvalidOperationException("boom");
        }
        catch (InvalidOperationException) { /* swallow for the demo */ }

        return (capturedRef!.Name, capturedRef.Disposed);
    }

    public static int CountDisposesIfYouManuallyForget()
    {
        // Forgetting `using` means Dispose runs only at GC time (or never).
        var disposes = 0;
        for (int i = 0; i < 3; i++)
        {
            var f = new FileLockManaged($"f{i}.txt", _ => disposes++);
            // Forgot to dispose
        }
        return disposes;   // expected: 0 — none disposed deterministically
    }
}
