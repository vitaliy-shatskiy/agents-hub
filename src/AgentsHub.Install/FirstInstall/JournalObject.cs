namespace AgentsHub.Install.FirstInstall;

/// <summary>One machine object a first-install step may make, recorded before the step touches it.</summary>
/// <param name="Kind">One of <see cref="ObjectKinds" />; the key of the undo table.</param>
/// <param name="Target">The account name, path, event source or service name.</param>
/// <param name="Existed">Found before the step: kept, whatever the run did to it.</param>
/// <param name="Sid">The account SID an access entry or a right belongs to.</param>
/// <param name="Before">What the object held before the step: rights, the SID's own entries, log rows, a link target.</param>
public sealed record JournalObject(string Kind, string Target, bool Existed, string? Sid = null, IReadOnlyList<string>? Before = null)
{
    public IReadOnlyList<string> BeforeOrEmpty => Before ?? [];
}
