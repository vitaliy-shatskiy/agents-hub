namespace AgentsHub.Install.Grants;

/// <summary>What a grant plan is asked for; Sids are the ones the holder reads through.</summary>
public sealed record GrantRequest(
    string Path,
    string Kind,
    GrantSpec Spec,
    string Sid,
    IReadOnlyList<string> Sids,
    string Why,
    string? Purpose = null,
    string? Holder = null);
