using System.Text.Json;

namespace AgentsHub.Hooks;

// The fields of the event ParseInput keeps while it reads, and the HookInput they make.
public static partial class HookCommand
{
    private sealed class InputFields
    {
        public string? Session { get; private set; }
        public string? Cwd { get; private set; }
        public string? Model { get; private set; }
        public string? Tool { get; private set; }
        public string? File { get; set; }
        public string? Prompt { get; set; }
        public string? Source { get; private set; }
        public string? AgentId { get; private set; }
        public string? AgentType { get; private set; }
        public string? Transcript { get; private set; }

        /// <summary>The tool_input fields a rule trigger reads; null while the event has no tool_input object.</summary>
        public Dictionary<string, string>? Governed { get; set; }

        /// <summary>Keeps the string value <paramref name="reader" /> stands on when <paramref name="name" /> is a field the hooks read.</summary>
        public void Take(string? name, ref Utf8JsonReader reader)
        {
            switch (name)
            {
                case "session_id": Session = reader.GetString(); break;
                case "cwd": Cwd = reader.GetString(); break;
                case "model": Model = reader.GetString(); break;
                case "tool_name": Tool = reader.GetString(); break;
                case "source": Source = reader.GetString(); break;
                case "agent_id": AgentId = reader.GetString(); break;
                case "agent_type": AgentType = reader.GetString(); break;
                case "transcript_path": Transcript = reader.GetString(); break;
                // GetString refuses a lone surrogate escape, which would leave a background report counted as typed.
                case PromptField:
                    Prompt = reader.ValueIsEscaped ? Unescape(reader.ValueSpan, false) : reader.GetString(); break;
            }
        }

        /// <summary>The event; null without a session id and a directory.</summary>
        public HookInput? ToInput(bool whole)
        {
            if (Session is not { Length: > 0 } || Cwd is not { Length: > 0 })
                return null;
            return new HookInput(Session, Cwd, Model, Tool, File, Prompt)
            {
                Source = Source, AgentId = AgentId, AgentType = AgentType, TranscriptPath = Transcript, Cut = !whole,
                ToolInput = Governed is null ? null : GovernedArguments(Tool, Governed)
            };
        }
    }
}
