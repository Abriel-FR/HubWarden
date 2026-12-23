namespace HubWarden.Modules.Disk.Cleanup;

/// <summary>
/// Runs work on a thread of its own. A disk scan or the Home checks can keep every shared thread busy:
/// what the user has just confirmed must not wait several seconds behind them.
/// </summary>
public static class OwnThread
{
    public static Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken) =>
        Task.Factory.StartNew(work, cancellationToken, TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
}
