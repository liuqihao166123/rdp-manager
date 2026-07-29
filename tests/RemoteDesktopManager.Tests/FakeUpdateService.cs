using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;

namespace RemoteDesktopManager.Tests;

internal sealed class FakeUpdateService : IUpdateService
{
    public UpdateCheckResult Result { get; set; } = UpdateCheckResult.Current();
    public int Calls { get; private set; }
    public TaskCompletionSource<object?>? Gate { get; set; }
    public bool IgnoreCancellation { get; set; }
    public CancellationToken LastToken { get; private set; }

    public async Task<UpdateCheckResult> CheckLatestAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        LastToken = cancellationToken;
        if (Gate is not null)
        {
            if (IgnoreCancellation)
                await Gate.Task;
            else
                await Gate.Task.WaitAsync(cancellationToken);
        }
        return Result;
    }
}
