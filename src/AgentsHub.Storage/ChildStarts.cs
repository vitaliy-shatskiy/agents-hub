using System.Collections.Concurrent;

namespace AgentsHub.Storage;

/// <summary>Starts of child processes in the hub that let the child inherit handles.</summary>
public static class ChildStarts
{
    /// <summary>The managed threads blocked in <see cref="Enter" /> because another start holds the gate.</summary>
    private static readonly ConcurrentDictionary<int, byte> Waiters = new();

    /// <summary>
    ///     Held by every such start (git's from making its pipes until the hub closed the child's ends), so no other child is
    ///     born holding an end of git's pipes: git's output would then never end and the call would time out.
    /// </summary>
    public static Lock Gate { get; } = new();

    /// <summary>
    ///     Enters <see cref="Gate" /> (the caller exits it); while it waits for another start, the calling thread is
    ///     <see cref="IsWaiting" />.
    /// </summary>
    public static void Enter()
    {
        if (Gate.TryEnter())
            return;
        var thread = Environment.CurrentManagedThreadId;
        Waiters.TryAdd(thread, 0);
        try
        {
            Gate.Enter();
        }
        finally
        {
            Waiters.TryRemove(thread, out _);
        }
    }

    /// <summary>True while the managed thread <paramref name="managedThreadId" /> waits in <see cref="Enter" />.</summary>
    internal static bool IsWaiting(int managedThreadId)
    {
        return Waiters.ContainsKey(managedThreadId);
    }
}
