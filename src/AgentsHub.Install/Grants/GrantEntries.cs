namespace AgentsHub.Install.Grants;

internal static class GrantEntries
{
    /// <summary>
    ///     <paramref name="ownEntry" />: an entry of the holder's SID inherited from above does not count, because it comes
    ///     from another feature's grant that may go away; a group or explicit entry still does.
    /// </summary>
    public static PlannedGrant Plan(GrantGuard guard, GrantRequest request, string? refusal, bool ownEntry = false)
    {
        var entry = new PlannedGrant(request.Path, request.Kind, request.Spec, request.Sid, request.Why, GrantAction.Skip, refusal,
            [], false, false, request.Purpose, request.Holder);
        if (refusal is not null)
            return entry;
        if (!PlannedGrant.IsKnownKind(request.Kind))
            return entry with { Reason = $"an entry kind '{request.Kind}' no grant is made on" };
        var facts = guard.Machine.Files.Stat(request.Path);
        var isFile = string.Equals(request.Kind, PlannedGrant.FileKind, StringComparison.Ordinal);
        if (facts is null || facts.IsDirectory == isFile)
            return entry with { Reason = $"does not exist (as a {(isFile ? "file" : "directory")})" };
        if (guard.IsLink(request.Path))
            return entry with { Reason = "is a link: a grant on it would land on another path; configure the real path" };
        var security = guard.Machine.AccessControl.Read(request.Path);
        if (security is null)
            return entry with { Reason = "its access list cannot be read" };
        var state = AccessReading.Read(security.Dacl, request.Sids, ownEntry);
        return state.Readable
            ? entry with { Action = GrantAction.Present, Reason = "the hub account reads it already", Deny = state.Deny, Readable = true }
            : entry with { Action = GrantAction.Grant, Deny = state.Deny };
    }
}
