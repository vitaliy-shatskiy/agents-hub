using System.Text.Json;

namespace AgentsHub.Core;

/// <summary>
///     The body of <c>/auth/passkeys/*</c>: the <see cref="SiteHosting.AddPasskeyAction" /> grant for the options, the new
///     passkey's attestation for the completion.
/// </summary>
internal sealed record PasskeyAddBody(string? Grant, JsonElement? Credential);
