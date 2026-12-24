using System.Globalization;
using System.Text.Json;

namespace AgentsHub.EndToEnd.Tests;

/// <summary><c>aghub hook subagent-start</c>: the brief read from a parent transcript, the pack asked over the pipe.</summary>
public partial class HookTests
{
    private static string SubagentStartAt(string local, string? agentId)
    {
        return JsonSerializer.Serialize(new
        {
            session_id = "sub-session", transcript_path = Path.Combine(local, "parent.jsonl"), cwd = local,
            hook_event_name = "SubagentStart",
            agent_id = agentId, agent_type = "Explore"
        });
    }

    private static void ParentTranscript(string local)
    {
        File.WriteAllText(Path.Combine(local, "parent.jsonl"), JsonSerializer.Serialize(new
        {
            type = "assistant",
            timestamp = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            message = new
            {
                content = new object[]
                {
                    new
                    {
                        type = "tool_use", id = "toolu_1", name = "Agent",
                        input = new
                        {
                            subagent_type = "Explore", prompt = "Read src/Pipe.cs and say which pipe the hub serves."
                        }
                    }
                }
            }
        }) + "\n");
    }

    public sealed partial class Budget
    {
        [Fact]
        public async Task SubagentStart_PrintsThePack_AcknowledgesItUnderTheAgentsSession()
        {
            var memory = new FakeMemory();
            await using var hub = await PushHub.StartAsync(memory);
            ParentTranscript(hub.Local);

            var run = await UnhurriedRunAsync(hub.PipeName, hub.Local, "subagent-start", SubagentStartAt(hub.Local, "agent-1"));

            Assert.Equal((0, ""), (run.Exit, run.Error));
            Assert.Contains("\"hookEventName\":\"SubagentStart\"", run.Out, StringComparison.Ordinal);
            Assert.Contains("F-7,personal,Run builds with nice", run.Out, StringComparison.Ordinal);
            var requests = memory.Requests.ToList();
            var pack = Assert.IsType<PackRequest>(requests[0]);
            Assert.Equal(("sub-session/agent-1", true), (pack.Envelope.Session, pack.Hold));
            Assert.Contains("Read src/Pipe.cs", pack.Brief, StringComparison.Ordinal);
            var ack = Assert.IsType<PushAckRequest>(requests[1]);
            Assert.Equal(("sub-session/agent-1", 3L), (ack.Envelope.Session, ack.PushId));
        }
    }

    public sealed partial class Budget
    {
        [Fact(Explicit = true)]
        public async Task SubagentStart_HubAnswers_WithinRatioOfANoOpRun()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());
            ParentTranscript(hub.Local);
            var noOp = SubagentStartAt(hub.Local, null); // no agent id: no read, no call

            // the dispatch is written fresh before each timed run, as Claude Code writes it just before the hook (SubagentBrief.Window)
            await WithinRatioOfNoOpAsync("subagent-start", () => TimedNoOpAsync(hub, "subagent-start", noOp), () =>
            {
                ParentTranscript(hub.Local);
                return TimedConnectedAsync(hub, "subagent-start", SubagentStartAt(hub.Local, "agent-ratio"));
            });
        }
    }
}
