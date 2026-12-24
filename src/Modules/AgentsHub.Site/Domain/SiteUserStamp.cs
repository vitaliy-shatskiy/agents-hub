namespace AgentsHub.Site.Domain;

/// <summary>Not logged: the stamp is a sign-in secret. A stamp change still logs an update of the user, with no value.</summary>
public sealed class SiteUserStamp
{
    public long Id { get; set; }
    public string Stamp { get; set; } = "";
}