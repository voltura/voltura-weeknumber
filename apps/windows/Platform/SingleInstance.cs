using System.Security.Cryptography;
using System.Text;

namespace VolturaWeekNumber.Platform;

internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\VolturaWeekNumber";
    private const string ActivationEventName = @"Local\VolturaWeekNumber-Activate";
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activation;
    private RegisteredWaitHandle? _wait;
    private bool _disposed;
    public bool IsFirst { get; }
    public SingleInstance(string? isolatedDirectory = null)
    {
        var suffix = isolatedDirectory is null
            ? string.Empty
            : "-Isolated-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(isolatedDirectory)).ToUpperInvariant())));

        // Publish the signal endpoint before another launch can find the mutex.

        _activation = new EventWaitHandle(
            false,
            EventResetMode.AutoReset,
            ActivationEventName + suffix
        );
        // Only the lifetime of the named object matters. Thread ownership would
        // require disposal on the same thread that ran this constructor.
        _mutex = new Mutex(false, MutexName + suffix, out var created);
        IsFirst = created;

        if (!created)
        {
            _activation.Set();
            Dispose();
        }
    }

    public void Listen(Action activate) =>
        _wait = ThreadPool.RegisterWaitForSingleObject(
            _activation,
            (_, _) => activate(),
            null,
            Timeout.Infinite,
            false
        );

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _wait?.Unregister(null);
        _activation.Dispose();
        _mutex.Dispose();
    }
}
