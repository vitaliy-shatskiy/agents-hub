namespace AgentsHub.Storage;

public sealed class NotFoundException(string message) : Exception(message)
{
    /// <summary>The one wording of a bare lookup miss: "task KEY-7 not found" (the CLI prints it after "error: ").</summary>
    public static NotFoundException Of(string subject)
    {
        return new NotFoundException($"{subject} not found");
    }
}

/// <param name="currentRevision">The stored revision the write lost to, when known: a client shows it and refetches.</param>
public sealed class ConcurrencyConflictException(
    string entity,
    long id,
    Exception? inner = null,
    long? currentRevision = null)
    : Exception($"{entity} {id} was changed by another write", inner)
{
    public string Entity { get; } = entity;
    public long Id { get; } = id;
    public long? CurrentRevision { get; } = currentRevision;
}

public sealed class RefusedException(string message) : Exception(message);