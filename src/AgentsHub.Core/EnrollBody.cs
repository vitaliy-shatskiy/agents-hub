using System.Text.Json;

namespace AgentsHub.Core;

internal sealed record EnrollBody(string? Token, JsonElement? Credential);
