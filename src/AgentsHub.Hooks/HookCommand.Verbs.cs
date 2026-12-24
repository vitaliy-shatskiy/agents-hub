using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using AgentsHub.Contracts;
using AgentsHub.Paths;

namespace AgentsHub.Hooks;

// The hook verbs' handlers (one per verb: session-start, prompt, pre-tool, post-tool, subagent-start, end) and the session start's worktree read.
public static partial class HookCommand
{
    /// <summary>
    ///     Registers the session, prints its capsule, caches it, then tells the hub it was delivered; with the hub out of
    ///     reach, prints the cached capsule marked stale. After a compaction or resume the session's goal is the last line,
    ///     never cached: the cache is the project's. A repair line of an interrupted upgrade
    ///     (<see cref="SwapJournal.RepairLine" />) goes first; the rest is cut to whole lines within the cap, and a cut capsule
    ///     is not acknowledged.
    /// </summary>
    private static async Task SessionStartAsync(HookRun run)
    {
        var request = new SessionStartRequest { Envelope = run.Envelope(), Source = run.Input.Source ?? "" };
        request.Worktrees.AddRange(await WorktreesAsync(run.Host, run.Input.Cwd, run.Ct).ConfigureAwait(false));
        run.Trace?.Mark("git");
        var projects = ProjectCache.For(run.Host.Env);
        var capsules = CapsuleCache.For(run.Host.Env);
        var reply = await run.CallAsync((hub, options) => hub.SessionStartAsync(request, options))
            .ConfigureAwait(false);
        var repair = SwapJournal.RepairLine(run.Host.HubBinDir, run.Host.Env, reply is null) is { } line
            ? line + "\n"
            : "";
        run.Trace?.Mark("swap");
        if (reply is null)
        {
            if (capsules?.Read(projects?.KeyFor(run.Input.Cwd)) is var (cached, writtenAt))
            {
                var stale = repair +
                            $"stale: hub unavailable, capsule of {writtenAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture)}\n";
                await run.PrintAsync("SessionStart", stale + WholeLines(cached, CapsuleLimits.Cap - stale.Length))
                    .ConfigureAwait(false);
            }
            else if (repair.Length > 0)
            {
                await run.PrintAsync("SessionStart", repair).ConfigureAwait(false);
            }

            return;
        }

        // The hub leaves room for the goal line within the cap; a goal that would break it anyway is not printed.
        var goal = reply.HasGoal && GoalPin.OneLine(reply.Goal) is { Length: > 0 } pinned &&
                   reply.Text.Length + GoalPin.Line(pinned).Length + 1 <= CapsuleLimits.Cap
            ? GoalPin.Line(pinned) + "\n"
            : "";
        var shown = WholeLines(reply.Text + goal, CapsuleLimits.Cap - repair.Length);
        await run.PrintAsync("SessionStart", repair + shown).ConfigureAwait(false);
        var key = reply.HasProjectKey ? reply.ProjectKey : null;
        capsules?.Write(key, reply.Text);
        if (key is not null)
            projects?.Record([(run.Input.Cwd, key)]);
        // Only now that the capsule is on stdout may the hub count its changes as seen; a lost ack only shows them again.
        if (key is not null && reply.LastSeq > 0 && shown.Length == reply.Text.Length + goal.Length)
        {
            var ack = new AckCapsuleRequest { Envelope = run.Envelope(), LastSeq = reply.LastSeq };
            await run.CallAsync((hub, options) => hub.AckCapsuleAsync(ack, options)).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Marks the session seen, then one <c>Push</c> that starts the next push turn with the prompt's words and anchors
    ///     (<see cref="Anchors" />). Placeholder lines the hub has not told yet are printed alone, since the hub counts them
    ///     as told once it has answered: that prompt sends no words or anchors. A turn nobody typed
    ///     (<see cref="IsNotTyped" />) only acknowledges no push, as a sign of activity, under <see cref="Budget" />. Facts
    ///     count as sent only once their printing is acknowledged (<see cref="HookRun.PrintPushAsync" />).
    /// </summary>
    private static async Task PromptAsync(HookRun run)
    {
        if (IsNotTyped(run.Input.Prompt))
        {
            // No turn and nothing printed, but the hub sees the session working: an acknowledgement of no push is a no-op.
            // It gets the short Budget so a stalled hub cannot hold a turn nobody typed, and its cut is not logged.
            using var cap = CancellationTokenSource.CreateLinkedTokenSource(run.Ct);
            cap.CancelAfter(NotTypedAck.Cap(run.Deadline, run.Host.Clock.GetUtcNow().UtcDateTime));
            var capped = new HookRun(run.Host, run.Input, cap.Token, run.Trace);
            var seen = new PushAckRequest { Envelope = capped.PushEnvelope() };
            await capped.MemoryAsync(MemorySwitchCache.Push, (hub, options) => hub.PushAckAsync(seen, options))
                .ConfigureAwait(false);
            return;
        }

        HeartbeatReply? heartbeat;
        bool overCap;
        // A hub that accepts the connection but never answers costs the prompt HeartbeatCap, not its whole budget.
        using (var cap = new CancellationTokenSource(HeartbeatCap, run.Host.Clock))
        using (var capped = CancellationTokenSource.CreateLinkedTokenSource(run.Ct, cap.Token))
        {
            var end = run.Host.Clock.GetUtcNow() + HeartbeatCap;
            heartbeat = await run.Within(capped.Token, HeartbeatCap).HeartbeatAsync().ConfigureAwait(false);
            overCap = cap.IsCancellationRequested || run.Host.Clock.GetUtcNow() >= end;
        }

        if (heartbeat is not { } reply)
        {
            // A slow hub: a /goal is still sent within the rest of the budget, else the old goal stays.
            if (overCap && !run.Ct.IsCancellationRequested && Goal(run.Input.Prompt) is (var set, true))
                await PushGoalAsync(set, run).ConfigureAwait(false);
            return;
        }
        var push = new PushRequest { Envelope = run.Envelope(), StartsTurn = true, Acks = true };
        // The goal rides on the push the prompt makes anyway; the hub keeps it with the turn even when nothing is printed.
        if (Goal(run.Input.Prompt) is var (offered, replaces))
            (push.Goal, push.GoalReplaces) = (offered, replaces);
        if (reply.Lines.Count > 0)
        {
            await run.PrintAsync("UserPromptSubmit", string.Join('\n', reply.Lines)).ConfigureAwait(false);
            // One hook, one output: this reply is never printed or acknowledged, so the hub records no fact for it and a due
            // goal stays owed; the turn and the offered goal are still kept.
            await run.MemoryAsync(MemorySwitchCache.Push, (hub, options) => hub.PushAsync(push, options))
                .ConfigureAwait(false);
            return;
        }

        if (Words(run.Input.Prompt) is { Count: >= 2 } words)
        {
            push.Words.AddRange(words);
            // The query of the push by meaning.
            push.Prompt = CodePoints.Head(run.Input.Prompt!, MaxPromptChars);
        }

        var (tasks, paths, named) = Anchors(run.Input.Prompt, run.Input.Cwd, ProjectCache.For(run.Host.Env)?.Keys());
        push.TaskIds.AddRange(tasks);
        push.Paths.AddRange(paths);
        push.FactRefs.AddRange(named);
        await run.PrintPushAsync("UserPromptSubmit",
            await run.MemoryAsync(MemorySwitchCache.Push, (hub, options) => hub.PushAsync(push, options))
                .ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <summary>
    ///     A push that only starts the turn and replaces the session's goal with <paramref name="goal" /> (empty: clears it),
    ///     printed by nobody, so never acknowledged. The run comes second: the project catalog reads an async method whose
    ///     first parameter is the run as a hook verb.
    /// </summary>
    private static async Task PushGoalAsync(string goal, HookRun run)
    {
        var push = new PushRequest
        {
            Envelope = run.Envelope(), StartsTurn = true, Acks = true, Goal = goal, GoalReplaces = true
        };
        await run.MemoryAsync(MemorySwitchCache.Push, (hub, options) => hub.PushAsync(push, options))
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Before a tool call: one <c>Push</c> with the tool and its arguments; prints, as context only (never a permission
    ///     decision), the rule facts the call triggers that the session has not been shown. A subagent's call pushes under
    ///     its own key (<see cref="HookInput.PushSession" />) and gets only the rules marked for subagents.
    /// </summary>
    private static async Task PreToolAsync(HookRun run)
    {
        // An event cut before its end may have lost its agent_id, and would push as the main session: push nothing.
        if (run.Input.Tool is not { Length: > 0 } tool || run.Input.Cut)
            return;
        var push = new PushRequest
        { Envelope = run.PushEnvelope(), Acks = true, ToolName = tool, ToolInput = run.Input.ToolInput ?? "" };
        await run.PrintPushAsync("PreToolUse",
            await run.MemoryAsync(MemorySwitchCache.Push, (hub, options) => hub.PushAsync(push, options))
                .ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <summary>
    ///     After a <c>Read</c>, <c>Edit</c> or <c>Write</c> of a file: prints the facts the hub links to that file and has not
    ///     shown the session yet; a write under a memory directory is also reported to the hub's back-flow (D32), whose answer
    ///     nobody reads.
    /// </summary>
    private static async Task PostToolAsync(HookRun run)
    {
        if (run.Input.Tool is not ("Read" or "Edit" or "Write") || TouchedPath(run.Input.FilePath) is not { } path)
            return;
        var ping = Task.CompletedTask;
        if (!string.Equals(run.Input.Tool, "Read", StringComparison.Ordinal) && IsMemoryCard(path))
        {
            // By its real path, resolved within the run's budget before the ping and the push start, in that order.
            var changed = new FileChangedRequest
            {
                Envelope = run.Envelope(), Path = await MemoryCardPaths.ResolveAsync(path, run.Ct).ConfigureAwait(false)
            };
            ping = run.MemoryAsync(MemorySwitchCache.Ping, (hub, options) => hub.FileChangedAsync(changed, options));
        }

        try
        {
            var push = new PushRequest { Envelope = run.PushEnvelope(), Acks = true };
            push.Paths.Add(path);
            await run.PrintPushAsync("PostToolUse",
                await run.MemoryAsync(MemorySwitchCache.Push, (hub, options) => hub.PushAsync(push, options))
                    .ConfigureAwait(false)).ConfigureAwait(false);
        }
        finally
        {
            await ping.ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     A subagent starts: its dispatch brief (<see cref="SubagentBrief" />, from the parent's transcript) goes to the
    ///     hub's <c>Pack</c> with its anchors under the agent's push session; the pack is printed as the subagent's context,
    ///     then acknowledged. No brief, no hub, nothing to pack or no budget left: nothing is printed.
    /// </summary>
    private static async Task SubagentStartAsync(HookRun run)
    {
        if (run.Input.AgentId is not { Length: > 0 })
            return;
        var brief = await SubagentBrief.ReadAsync(run.Input.TranscriptPath, run.Input.AgentType, run.Input.SessionId,
            run.Input.AgentId,
            DispatchClaims.For(run.Host.Env), run.Ct).ConfigureAwait(false);
        run.Trace?.Mark("brief");
        if (string.IsNullOrWhiteSpace(brief))
            return;
        var request = new PackRequest
        {
            Envelope = run.PushEnvelope(), Brief = brief[..Math.Min(brief.Length, MaxPromptChars)],
            BudgetChars = SubagentPackChars, Hold = true
        };
        var (tasks, paths, named) = Anchors(brief, run.Input.Cwd, ProjectCache.For(run.Host.Env)?.Keys());
        request.TaskIds.AddRange(tasks);
        request.Paths.AddRange(paths);
        request.FactRefs.AddRange(named);
        var reply = await run.MemoryAsync(MemorySwitchCache.Pack, (hub, options) => hub.PackAsync(request, options))
            .ConfigureAwait(false);
        // A reply over the requested size is not printed; its facts come again on the agent's next push.
        if (reply is not { Text.Length: > 0 } || reply.Text.Length > SubagentPackChars ||
            run.Ct.IsCancellationRequested)
            return;
        await run.PrintAsync("SubagentStart", reply.Text.TrimEnd('\n')).ConfigureAwait(false);
        if (reply.PushId == 0)
            return;
        var ack = new PushAckRequest { Envelope = run.PushEnvelope(), PushId = reply.PushId };
        await run.MemoryAsync(MemorySwitchCache.Push, (hub, options) => hub.PushAckAsync(ack, options))
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Marks the session ended, which releases its claims; prints nothing (Claude Code discards SessionEnd output). An
    ///     end lost to the budget or a down hub leaves the claims to the hub's <c>claim-release</c> job.
    /// </summary>
    private static async Task EndAsync(HookRun run)
    {
        var request = new SessionEndRequest { Envelope = run.Envelope() };
        await run.CallAsync((hub, options) => hub.SessionEndAsync(request, options)).ConfigureAwait(false);
    }

    /// <summary>
    ///     The worktrees <c>git worktree list --porcelain</c> reports for <paramref name="cwd" />; none when git fails, is
    ///     missing or
    ///     takes longer than <see cref="WorktreeCap" /> or the run's budget.
    /// </summary>
    private static async Task<IReadOnlyList<Worktree>> WorktreesAsync(HookHost host, string cwd, CancellationToken ct)
    {
        // Full path from the caller's PATH: a bare name would also search the working directory.
        if (ExecutablePaths.OnPath("git", host.Env("PATH")) is not { } gitPath)
            return [];
        using var cap = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cap.CancelAfter(WorktreeCap);
        var info = new ProcessStartInfo(gitPath)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in (string[])["-C", cwd, "worktree", "list", "--porcelain"])
            info.ArgumentList.Add(a);
        try
        {
            var git = await host.RunProcess(info, cap.Token).ConfigureAwait(false);
            return git.ExitCode == 0 ? ParsePorcelain(git.Stdout) : [];
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>
    ///     One worktree per <c>worktree &lt;path&gt;</c> record; branch without <c>refs/heads/</c>, empty when detached; bare
    ///     repositories are skipped.
    /// </summary>
    public static IReadOnlyList<Worktree> ParsePorcelain(string porcelain)
    {
        var result = new List<Worktree>();
        foreach (var record in porcelain.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = record.Split('\n');
            if (!lines[0].StartsWith("worktree ", StringComparison.Ordinal) || lines.Contains("bare"))
                continue;
            var path = lines[0]["worktree ".Length..];
            var branch =
                lines.FirstOrDefault(l => l.StartsWith("branch ", StringComparison.Ordinal))?["branch ".Length..] ?? "";
            result.Add(new Worktree
            {
                Path = path,
                Branch = branch.StartsWith("refs/heads/", StringComparison.Ordinal)
                    ? branch["refs/heads/".Length..]
                    : branch
            });
        }

        return result;
    }

    /// <summary>
    ///     The leading whole lines of <paramref name="text" /> that fit in <paramref name="room" /> characters. The hub leaves
    ///     <see cref="CapsuleLimits.StaleReserve" /> unused in a session-start capsule, so this cuts only a capsule cached by
    ///     an older build.
    /// </summary>
    private static string WholeLines(string text, int room)
    {
        if (text.Length <= room)
            return text;
        var end = room < 1 ? -1 : text.LastIndexOf('\n', room - 1, StringComparison.Ordinal);
        return end < 0 ? "" : text[..(end + 1)];
    }
}
