using System.Text.Json;

namespace AgentsHub.Core;

/// <summary>
///     The body of <c>/auth/signin/complete</c>: the assertion and the internal path that asked for the sign-in
///     (D122).
/// </summary>
internal sealed record SignInBody(JsonElement? Credential, string? ReturnUrl);
