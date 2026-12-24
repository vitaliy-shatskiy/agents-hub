using System.Diagnostics.CodeAnalysis;
using AgentsHub.Storage;

namespace AgentsHub.Site.Domain;

/// <summary>A one-time passkey enrolment link: the SHA-256 of its token, never the token.</summary>
[LogEntity("enroll-token")]
public sealed class EnrollToken : ILogged
{
    /// <summary>Unique.</summary>
    [SuppressMessage("Performance", "CA1819", Justification = "an EF Core BLOB column maps to byte[]")]
    public byte[] TokenHash { get; set; } = [];

    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
}