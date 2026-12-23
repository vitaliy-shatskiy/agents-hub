using System.Diagnostics.CodeAnalysis;
using AgentsHub.Storage;

namespace AgentsHub.Site.Domain;

/// <summary>The public key only; removing a passkey keeps the row.</summary>
[LogEntity("site-passkey")]
public sealed class SitePasskey : ILogged
{
    /// <summary>Unique, removed passkeys included.</summary>
    [SuppressMessage("Performance", "CA1819", Justification = "an EF Core BLOB column maps to byte[]")]
    public byte[] CredentialId { get; set; } = [];

    [SuppressMessage("Performance", "CA1819", Justification = "an EF Core BLOB column maps to byte[]")]
    public byte[] PublicKey { get; set; } = [];

    /// <summary>The site host name the passkey was registered for (D119 counts by it).</summary>
    public string RpId { get; set; } = "";

    public long SignCount { get; set; }

    /// <summary>Comma-separated; null when the authenticator named none.</summary>
    public string? Transports { get; set; }

    public bool IsUserVerified { get; set; }
    public bool IsBackupEligible { get; set; }
    public bool IsBackedUp { get; set; }
    public string? Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public bool IsRemoved { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
}