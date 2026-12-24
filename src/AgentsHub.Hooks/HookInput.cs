namespace AgentsHub.Hooks;

/// <summary>
///     What a hook reads of its event: <c>session_id</c>, <c>cwd</c>, <c>model</c> (session start), <c>tool_name</c> and
///     <c>tool_input.file_path</c> (a tool event), <c>prompt</c> (a prompt), <c>source</c> (session start: <c>startup</c>,
///     <c>resume</c>,
///     <c>clear</c> or <c>compact</c>), and inside a subagent <c>agent_id</c>, <c>agent_type</c> and
///     <c>transcript_path</c> (the parent's).
/// </summary>
public sealed record HookInput(
    string SessionId,
    string Cwd,
    string? Model,
    string? Tool = null,
    string? FilePath = null,
    string? Prompt = null)
{
    public string? Source { get; init; }

    /// <summary>
    ///     A tool event's governed arguments: the fields a rule trigger reads for that tool, one per line, at most
    ///     <see cref="HookCommand.MaxToolInput" /> characters; null when the event has no <c>tool_input</c> object.
    /// </summary>
    public string? ToolInput { get; init; }

    /// <summary>The event was longer than the hook keeps: fields after the cut (an <c>agent_id</c> too) were not read.</summary>
    public bool Cut { get; init; }

    /// <summary>The subagent the hook fires in; null in the main session.</summary>
    public string? AgentId { get; init; }

    public string? AgentType { get; init; }

    public string? TranscriptPath { get; init; }

    /// <summary>
    ///     The session the hub's "pushed once" is keyed on. A subagent's hooks carry the parent's <c>session_id</c>, so it
    ///     pushes under <c>session/agent_id</c>: neither side's pushes count as seen by the other.
    /// </summary>
    public string PushSession => AgentId is { Length: > 0 } agent ? $"{SessionId}/{agent}" : SessionId;
}