namespace S3Viewer.Services;

/// <summary>
/// Reports synchronously on the caller's thread. <see cref="Progress{T}"/> posts each report to the
/// thread pool when there is no synchronization context, which reorders reports and lets callbacks
/// read offsets that have already moved on.
/// </summary>
public sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
