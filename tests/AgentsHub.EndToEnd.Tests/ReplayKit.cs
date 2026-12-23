namespace AgentsHub.EndToEnd.Tests;

internal static class ReplayKit
{
    internal static (int, int, int, int) Counts(ReplayQueueReply r)
    {
        return (r.Applied, r.Duplicate, r.Rejected, r.FilesDeleted);
    }
}
