using AgentsHub.Storage;

namespace AgentsHub.Sessions;

/// <summary>
/// The session registry and the session capsule.
/// A blank session key or directory throws RefusedException; an unregistered session NotFoundException.
/// </summary>
public interface ISessionService
{
    /// <summary>
    /// Registers or refreshes the session and builds the capsule. The capsule mark does not move:
    /// the caller reports the delivery with AckCapsuleAsync.
    /// </summary>
    Task<CapsuleResult> StartAsync(CapsuleRequest r, ChangeContext ctx, CancellationToken ct);

    /// <summary>
    /// Moves the capsule mark of the project of cwd to lastSeq, only forward and never past the newest change.
    /// A blank directory or one outside every project changes nothing.
    /// </summary>
    Task AckCapsuleAsync(string cwd, long lastSeq, ChangeContext ctx, CancellationToken ct);

    /// <summary>
    /// Marks changes up to lastSeq as history for the next capsule (as after a bulk import), only forward.
    /// Zero or less changes nothing.
    /// </summary>
    /// <exception cref="NotFoundException">No such project.</exception>
    Task MarkSeenAsync(string projectKey, long lastSeq, ChangeContext ctx, CancellationToken ct);

    /// <summary>
    ///     Marks the session seen (reopening an ended one) and returns and acknowledges its pending placeholder lines.
    /// </summary>
    Task<IReadOnlyList<string>> HeartbeatAsync(string sessionKey, ChangeContext ctx, CancellationToken ct);

    /// <summary>Marks the session ended and releases its claims; the capsule mark does not move.</summary>
    Task EndAsync(string sessionKey, ChangeContext ctx, CancellationToken ct);

    /// <summary>
    /// Releases the claims of every session idle for SessionService.ClaimIdle; a claim no session made is kept.
    /// Returns the display ids released.
    /// </summary>
    Task<IReadOnlyList<string>> ReleaseIdleClaimsAsync(ChangeContext ctx, CancellationToken ct);

    /// <summary>The capsule StartAsync would build now, writing nothing.</summary>
    Task<CapsuleResult> PeekAsync(CapsuleRequest r, CancellationToken ct);

    /// <summary>
    ///     Runs a session start's reads once so the first real one does not pay for first use; stores nothing.
    /// </summary>
    Task WarmUpAsync(CancellationToken ct);

    /// <summary>Records that the replay of an offline add turned placeholder into taskId. Idempotent.</summary>
    /// <exception cref="RefusedException">The placeholder already names another task.</exception>
    Task MapPlaceholderAsync(string placeholder, long taskId, string? sessionKey, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>
    /// The internal id of the task placeholder became; null when unknown or older than
    /// SessionService.PlaceholderLifetime (D59).
    /// </summary>
    Task<long?> ResolvePlaceholderAsync(string placeholder, CancellationToken ct);
}