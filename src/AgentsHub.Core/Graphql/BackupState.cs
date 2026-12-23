namespace AgentsHub.Core.Graphql;

/// <param name="Ok">The newest copy is verified, the last attempt had no problem and the last restore test did not fail.</param>
/// <param name="Error">The last attempt's first problem, else a failed restore test's reason; null when there is neither.</param>
/// <param name="RestoreTest">The last restore test of the newest copy (D14); null when none ran or backups are off.</param>
public sealed record BackupState(
    DateTimeOffset? LastVerifiedAt,
    bool Ok,
    string? Error,
    RestoreTestState? RestoreTest = null);
