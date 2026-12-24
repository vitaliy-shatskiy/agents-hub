namespace AgentsHub.Install.FirstInstall;

/// <summary>The kinds a first-install journal records; each has one undo in <see cref="FirstInstallUndo" />.</summary>
public static class ObjectKinds
{
    public const string Account = "account";
    public const string Rights = "rights";
    public const string Directory = "directory";
    public const string Entries = "entries";
    public const string EventSource = "event source";
    public const string Service = "service";
    public const string Started = "started";
    public const string Link = "link";
    public const string Grants = "grants";
    public const string Security = "security";
}
