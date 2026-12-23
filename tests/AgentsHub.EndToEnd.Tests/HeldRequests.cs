namespace AgentsHub.EndToEnd.Tests;

/// <summary>Requests that reached <see cref="HeldOpenQuery" />: a test waits for its own before it calls it held.</summary>
public static class HeldRequests
{
    private static int _entered;

    public static int Entered => Volatile.Read(ref _entered);

    public static void Enter()
    {
        Interlocked.Increment(ref _entered);
    }
}
