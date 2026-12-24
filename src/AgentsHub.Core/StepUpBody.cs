using System.Text.Json;

namespace AgentsHub.Core;

/// <summary>The body of the step-up endpoints: the action and subject the grant is for, and on completion the assertion.</summary>
internal sealed record StepUpBody(string? Action, string? Subject, JsonElement? Credential);
