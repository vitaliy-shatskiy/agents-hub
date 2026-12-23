namespace AgentsHub.Install.Flip;

internal sealed record SddlAce(string Text, string Type, string Flags, IReadOnlySet<string> FlagSet, int Mask, string Sid)
{
    private static readonly string[] AllowTypes = ["A", "XA", "OA", "ZA"];

    public bool Inherited => Has("ID");

    public bool IsAllow => AllowTypes.Contains(Type, StringComparer.Ordinal);

    public bool Has(string flag)
    {
        return FlagSet.Contains(flag);
    }

    public bool IsOf(string sid)
    {
        return string.Equals(Sid, sid, StringComparison.OrdinalIgnoreCase);
    }
}
