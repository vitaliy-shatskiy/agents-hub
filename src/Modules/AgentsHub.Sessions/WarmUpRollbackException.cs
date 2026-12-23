namespace AgentsHub.Sessions;

/// <summary>Makes the writer roll the session warm-up's write back; never seen by a caller.</summary>
internal sealed class WarmUpRollbackException : Exception
{
    public WarmUpRollbackException() : base("the warm-up write is rolled back")
    {
    }

    public WarmUpRollbackException(string message) : base(message)
    {
    }

    public WarmUpRollbackException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
