using System.Diagnostics.CodeAnalysis;
using AgentsHub.Storage;

namespace AgentsHub.Site.Domain;

/// <summary>
/// A one-time sign-in link for an agent: it opens a read-only site session. Its token's hash lives in the unlogged
/// <see cref="SigninLinkSecret"/>, so the change log never carries the token or its hash.
/// </summary>
[LogEntity("signin-link")]
public sealed class SigninLink : ILogged
{
    public const string ReadOnly = "read-only";

    /// <summary>In minutes; the shortest is 1.</summary>
    public const int MaxMinutes = 480;

    /// <summary>Longer <see cref="Agent"/> and <see cref="AgentSession"/> values are cut to this many text elements, never refused.</summary>
    public const int MaxProvenance = 128;

    /// <summary>Always <see cref="ReadOnly"/>.</summary>
    public string Access { get; set; } = ReadOnly;

    /// <summary>Counted from minting; the session ends with the link.</summary>
    public int Minutes { get; set; }

    /// <summary>When the unused link, and the session it opened, end.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>The minting call's <c>AI_AGENT</c>; null when it named none.</summary>
    public string? Agent { get; set; }

    /// <summary>The Claude Code session id of the minting call; null when it had none.</summary>
    public string? AgentSession { get; set; }

    /// <summary>The minting write's agent; null on older rows.</summary>
    public string? MadeBy { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    /// <summary>Null until the link is redeemed.</summary>
    public DateTimeOffset? SessionUntil { get; set; }

    /// <summary>The cookie's session claim; null until the link is redeemed.</summary>
    public string? Session { get; set; }

    /// <summary>Null unless the session signed out before its end.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    public long Id { get; set; }

    public long Revision { get; set; }
}

/// <summary>SHA-256 of a link's token, under the link's id. Not logged: the change log is append-only and copied into every backup.</summary>
public sealed class SigninLinkSecret
{
    public long Id { get; set; }

    /// <summary>Unique.</summary>
    [SuppressMessage("Performance", "CA1819", Justification = "an EF Core BLOB column maps to byte[]")]
    public byte[] TokenHash { get; set; } = [];
}