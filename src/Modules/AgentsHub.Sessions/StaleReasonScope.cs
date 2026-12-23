namespace AgentsHub.Sessions;

/// <summary>
/// The redaction of stored stale reasons for one project's scope: a card or file the scope does not see is not named.
/// The capsule never shows a raw reason.
/// </summary>
public delegate Task<Func<string?, string?>> StaleReasonScope(long projectId, CancellationToken ct);
