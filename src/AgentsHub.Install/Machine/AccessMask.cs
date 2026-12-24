namespace AgentsHub.Install.Machine;

/// <summary>Access-mask arithmetic shared by every <see cref="IAccessControl" />.</summary>
public static class AccessMask
{
    /// <summary>An ordinary open asks for it; alone it opens nothing.</summary>
    public const int Synchronize = 0x00100000;

    /// <summary>
    ///     What a revoke of <paramref name="revoked" /> leaves of <paramref name="mask" />, as .NET's <c>RemoveAccessRule</c> does:
    ///     the rest keeps Synchronize; 0 (the entry goes) when nothing else is left.
    /// </summary>
    public static int Left(int mask, int revoked)
    {
        var rest = mask & ~revoked & ~Synchronize;
        return rest == 0 ? 0 : rest | (mask & Synchronize);
    }
}
