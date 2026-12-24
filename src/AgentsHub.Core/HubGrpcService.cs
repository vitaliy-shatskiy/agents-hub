using System.Globalization;
using AgentsHub.Core.Embedding;
using AgentsHub.Core.Graphql;
using AgentsHub.Core.Queue;
using AgentsHub.Memory.Push;
using AgentsHub.Search;
using AgentsHub.Sessions;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Import;
using AgentsHub.Ubt.Persistence;
using Grpc.Core;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core;

/// <summary>
///     The hub's gRPC surface over <see cref="IUbtService" /> and <see cref="ISessionService" />; one rpc is at most one
///     writer call
///     (<see cref="Import" /> adds a second one for the capsule mark).
///     Module exceptions become status codes in <see cref="ErrorMapping" />.
/// </summary>
/// <remarks>
///     Everything arriving here is untrusted agent input: the envelope fills provenance, never authority (architecture
///     3.1).
///     A task reference in the placeholder form is resolved through <see cref="ISessionService.ResolvePlaceholderAsync" />
///     before the UBT sees it.
/// </remarks>
public sealed class HubGrpcService(
    IUbtService ubt,
    ISessionService sessions,
    QueueReplayer replayer,
    BackupService? backup = null,
    SiteOptions? site = null,
    EmbeddingPrewarm? prewarm = null,
    TaskNearDuplicates? nearTasks = null,
    HubReader? reader = null,
    OwnerRule? owner = null,
    IFactPush? push = null)
    : Wire.Hub.HubBase
{
    private const string OwnerAgent = "owner";

    /// <summary>
    ///     The prefix of the site's idempotency keys (<c>site:&lt;session&gt;:…</c>): agents and the site share one
    ///     idempotency table.
    /// </summary>
    internal const string SiteKeyPrefix = "site:";

    public override async Task<Wire.ReadyReply> Ready(Wire.ReadyRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var key = await ProjectKeyAsync(r.Envelope, r.ProjectKey, ct).ConfigureAwait(false) ??
                  throw NoProject(r.Envelope);
        var page = await ubt.ReadyPageAsync(key, Limit(r.Limit, 10), ct).ConfigureAwait(false);
        var reply = new Wire.ReadyReply { Remaining = page.Remaining };
        reply.Tasks.Add(page.Tasks.Select(ToWire));
        return reply;
    }

    public override async Task<Wire.ListReply> List(Wire.ListRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var key = await ProjectKeyAsync(r.Envelope, r.ProjectKey, ct).ConfigureAwait(false);
        var query = new TaskQuery(key, [.. r.Statuses.Select(ParseStatus)], r.HasLabel ? r.Label : null,
            Limit(r.Limit, 50), r.AfterNumber,
            r.HasGrep ? r.Grep : null, r.AfterId);
        var page = await ubt.ListPageAsync(query, ct).ConfigureAwait(false);
        var reply = new Wire.ListReply { Remaining = page.Remaining };
        reply.Tasks.Add(page.Tasks.Select(ToWire));
        return reply;
    }

    public override async Task<Wire.ShowReply> Show(Wire.ShowRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var reply = new Wire.ShowReply();
        foreach (var text in r.Refs)
        {
            var task = await RefAsync(r.Envelope, text, ct).ConfigureAwait(false);
            var item = new Wire.ShowItem { Task = ToWire(await ubt.GetTaskAsync(task, ct).ConfigureAwait(false)) };
            item.Notes.Add((await ubt.NotesAsync(task, ct).ConfigureAwait(false)).Select(ToWire));
            item.Links.Add((await ubt.LinksAsync(task, ct).ConfigureAwait(false)).Select(ToWire));
            if (r.Explain)
                item.BlockedBy.Add(await ubt.ExplainBlockedAsync(task, ct).ConfigureAwait(false));
            reply.Items.Add(item);
        }

        return reply;
    }

    /// <summary>
    ///     Creates the task with its <c>discovered-from</c> link. An agent's add (D52) is first checked against the project's
    ///     live tasks (<see cref="TaskNearDuplicates" />) and refused when it nearly repeats one; <c>force</c>, a retried add
    ///     and a queue replay skip the check. The check fails open and the reply says why it did not run.
    /// </summary>
    public override async Task<Wire.AddReply> Add(Wire.AddRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var key = await ProjectKeyAsync(r.Envelope, r.ProjectKey, ct).ConfigureAwait(false) ??
                  throw NoProject(r.Envelope);
        TaskRef? from = r.HasDiscoveredFrom
            ? await RefAsync(r.Envelope, r.DiscoveredFrom, ct).ConfigureAwait(false)
            : null;
        var task = new NewTask(key, r.Title,
            r.HasType ? r.Type : "Task",
            r.HasPriority ? ParseName<Priority>(r.Priority, "priority") : Priority.P2,
            r.HasSize ? ParseName<TaskSize>(r.Size, "size") : null,
            r.HasDescription ? r.Description : null,
            [.. r.Labels],
            r.HasStatus ? ParseStatus(r.Status) : ItemStatus.Open,
            [.. r.Notes],
            from,
            true,
            r.HasAcceptance ? r.Acceptance : null);
        var ctx = Context(r.Envelope);
        var (notRun, notCompared) =
            await NearCheckAsync(task, r.Force, call is ReplayCallContext { FromQueue: true }, ctx, ct)
                .ConfigureAwait(false);
        var created = await ubt.CreateTaskAsync(task, ctx, ct).ConfigureAwait(false);
        var origin = (await ubt.LinksAsync(new TaskRef(created.DisplayId), ct).ConfigureAwait(false))
            .FirstOrDefault(l => l.Type == LinkTypes.DiscoveredFrom && l.From == created.DisplayId)?.To;
        return new Wire.AddReply
        {
            Task = ToWire(created), NearCheckNotRun = notRun ?? "", DiscoveredFrom = origin ?? "",
            NearCheckUnchecked = notCompared ?? ""
        };
    }

    /// <summary>
    ///     Why the check did not run (null: it ran, or does not apply), and how many live tasks it could not compare
    ///     with.
    /// </summary>
    /// <exception cref="RefusedException">The task nearly repeats a live task of its project.</exception>
    private async Task<(string? NotRun, string? Unchecked)> NearCheckAsync(NewTask task, bool force, bool replayed,
        ChangeContext ctx, CancellationToken ct)
    {
        if (force || replayed || ctx.Agent == OwnerAgent)
            return (null, null);
        if (ctx.IdempotencyKey is { } idempotency && reader is not null &&
            await reader.HasIdempotencyKeyAsync(idempotency, ct).ConfigureAwait(false))
            return (null, null);
        if (nearTasks is null)
            return ("search is not enabled on this hub (Search:Enabled)", null);
        var near = await nearTasks.FindAsync(task.ProjectKey, task.Title, task.Description, ct).ConfigureAwait(false);
        if (near.Duplicates.Count > 0)
            throw new RefusedException("near-duplicate of live " + string.Join("; ", near.Duplicates.Select(d =>
                                                                     string.Create(CultureInfo.InvariantCulture,
                                                                         $"{d.DisplayId} \"{Short(d.Title)}\" (cosine {d.Cosine:0.00})")))
                                                                 + $": add to it (aghub note {near.Duplicates[0].DisplayId} --text ...), or add with --force");
        return (near.NotRun, near.Unchecked);
    }

    /// <summary>At most 80 text elements: the cut never splits a surrogate pair or a combining sequence.</summary>
    internal static string Short(string title)
    {
        var text = new StringInfo(title);
        return text.LengthInTextElements <= 80 ? title : text.SubstringByTextElements(0, 77) + "...";
    }

    public override async Task<Wire.UpdateReply> Update(Wire.UpdateRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var patch = new TaskPatch(
            r.HasTitle ? r.Title : null,
            r.HasType ? r.Type : null,
            r.HasPriority ? ParseName<Priority>(r.Priority, "priority") : null,
            r.HasSize ? ParseName<TaskSize>(r.Size, "size") : null,
            r.HasHours ? ParseHours(r.Hours) : null,
            r.HasDescription ? r.Description : null,
            r.HasDesign ? r.Design : null,
            r.HasAcceptance ? r.Acceptance : null,
            r.HasDeferUntil ? Instant(r.DeferUntil) : null,
            r.HasDueAt ? Instant(r.DueAt) : null);
        var task = await RefAsync(r.Envelope, r.Ref, ct).ConfigureAwait(false);
        return new Wire.UpdateReply
        {
            Task = ToWire(await ubt.UpdateTaskAsync(task, patch, r.ExpectedRevision, Context(r.Envelope), ct)
                .ConfigureAwait(false))
        };
    }

    public override async Task<Wire.SetStatusReply> SetStatus(Wire.SetStatusRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var status = ParseStatus(r.Status);
        var reason = r.HasReason ? r.Reason : null;
        var note = r.HasNote ? r.Note : null;
        var refs = new List<TaskRef>();
        foreach (var text in r.Refs)
            refs.Add(await RefAsync(r.Envelope, text, ct).ConfigureAwait(false));
        IReadOnlyList<TaskView> changed;
        if (refs.Count == 1)
            changed =
            [
                await ubt.SetStatusAsync(refs[0], status, r.HasExpectedRevision ? r.ExpectedRevision : null, reason,
                        Context(r.Envelope), ct, note)
                    .ConfigureAwait(false)
            ];
        else if (r.HasExpectedRevision)
            throw new RefusedException("expected_revision needs exactly one task");
        else
            changed = await ubt.SetStatusManyAsync(refs, status, reason, note, Context(r.Envelope), ct)
                .ConfigureAwait(false);
        var reply = new Wire.SetStatusReply();
        reply.Tasks.Add(changed.Select(ToWire));
        return reply;
    }

    public override async Task<Wire.ClaimReply> Claim(Wire.ClaimRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var task = await RefAsync(r.Envelope, r.Ref, ct).ConfigureAwait(false);
        return new Wire.ClaimReply
        { Task = ToWire(await ubt.ClaimAsync(task, r.Force, Context(r.Envelope), ct).ConfigureAwait(false)) };
    }

    public override async Task<Wire.ReleaseReply> Release(Wire.ReleaseRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var task = await RefAsync(r.Envelope, r.Ref, ct).ConfigureAwait(false);
        return new Wire.ReleaseReply
        { Task = ToWire(await ubt.ReleaseAsync(task, r.Force, Context(r.Envelope), ct).ConfigureAwait(false)) };
    }

    public override async Task<Wire.NoteReply> Note(Wire.NoteRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var task = await RefAsync(r.Envelope, r.Ref, ct).ConfigureAwait(false);
        // the display id is read before the write: once the note is committed nothing can fail the reply
        var displayId = (await ubt.GetTaskAsync(task, ct).ConfigureAwait(false)).DisplayId;
        var noteId = await ubt.AddNoteAsync(task, r.Text, Context(r.Envelope), ct).ConfigureAwait(false);
        return new Wire.NoteReply { NoteId = noteId, DisplayId = displayId };
    }

    public override async Task<Wire.LabelReply> Label(Wire.LabelRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        // only the owner removes needs-owner; other labels stay open to agents. A queue replay is refused too: the pipe identity
        // is gone by then
        if (!r.Present && string.Equals(r.Label, TaskNode.NeedsOwner, StringComparison.OrdinalIgnoreCase))
        {
            var does = $"removes the {TaskNode.NeedsOwner} label";
            var command = $"aghub label {r.Ref} {TaskNode.NeedsOwner} --remove";
            if (owner is null)
                throw new RefusedException(
                    $"only the owner {does}: run {command} from an elevated terminal of the owner's account");
            owner.RequireOwner(new OwnerProof.Pipe(call), does, command);
        }

        var task = await RefAsync(r.Envelope, r.Ref, ct).ConfigureAwait(false);
        await ubt.SetLabelAsync(task, r.Label, r.Present, Context(r.Envelope), ct).ConfigureAwait(false);
        return new Wire.LabelReply();
    }

    public override async Task<Wire.LinkReply> Link(Wire.LinkRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var from = await RefAsync(r.Envelope, r.From, ct).ConfigureAwait(false);
        var to = await RefAsync(r.Envelope, r.To, ct).ConfigureAwait(false);
        // the display ids are read before the write: once the link is committed nothing can fail the reply
        var fromId = (await ubt.GetTaskAsync(from, ct).ConfigureAwait(false)).DisplayId;
        var toId = (await ubt.GetTaskAsync(to, ct).ConfigureAwait(false)).DisplayId;
        var linkId = await ubt.AddLinkAsync(from, to, r.Type, Context(r.Envelope), ct).ConfigureAwait(false);
        return new Wire.LinkReply { LinkId = linkId, From = fromId, To = toId };
    }

    public override async Task<Wire.UnlinkReply> Unlink(Wire.UnlinkRequest r, ServerCallContext call)
    {
        await ubt.RemoveLinkAsync(r.LinkId, Context(r.Envelope), call.CancellationToken).ConfigureAwait(false);
        return new Wire.UnlinkReply();
    }

    public override async Task<Wire.FindReply> Find(Wire.FindRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var key = r.AllProjects ? null : await ProjectKeyAsync(r.Envelope, r.ProjectKey, ct).ConfigureAwait(false);
        var page = await ubt.FindPageAsync(r.Query, key, Limit(r.Limit, 10), ct).ConfigureAwait(false);
        var reply = new Wire.FindReply { Remaining = page.Remaining };
        reply.Hits.Add(page.Hits.Select(h => new Wire.SearchHit
        {
            DisplayId = h.DisplayId, Title = h.Title, Status = ItemStatusConverter.ToText(h.Status),
            Snippet = h.Snippet, Rank = h.Rank
        }));
        return reply;
    }

    public override async Task<Wire.RepairBlockedReply> RepairBlocked(Wire.RepairBlockedRequest r,
        ServerCallContext call)
    {
        return new Wire.RepairBlockedReply
        {
            Changed = await ubt.RepairBlockedAsync(Context(r.Envelope), call.CancellationToken).ConfigureAwait(false)
        };
    }

    public override async Task<Wire.CapsuleReply> Capsule(Wire.PeekCapsuleRequest r, ServerCallContext call)
    {
        return ToWire(await sessions.PeekAsync(CapsuleRequest(r.Envelope, r.Worktrees), call.CancellationToken)
            .ConfigureAwait(false));
    }

    /// <summary>
    ///     A registration is activity and warms the embedding worker (<see cref="EmbeddingPrewarm" />); a start after a
    ///     compaction begins the session's next push epoch, so its facts go to the new context again.
    /// </summary>
    public override async Task<Wire.CapsuleReply> SessionStart(Wire.SessionStartRequest r, ServerCallContext call)
    {
        prewarm?.OwnerActive();
        if (push is not null && r.Source == "compact" && r.Envelope?.Session is { Length: > 0 } session)
            await push.NewEpochAsync(session, Context(r.Envelope), call.CancellationToken).ConfigureAwait(false);
        return ToWire(await sessions.StartAsync(
            CapsuleRequest(r.Envelope, r.Worktrees) with { Source = Known(r.Source) }, Context(r.Envelope),
            call.CancellationToken).ConfigureAwait(false));
    }

    public override async Task<Wire.AckCapsuleReply> AckCapsule(Wire.AckCapsuleRequest r, ServerCallContext call)
    {
        await sessions.AckCapsuleAsync(Wire.EnvelopeProject.ProjectDirectory(r.Envelope), r.LastSeq,
            Context(r.Envelope), call.CancellationToken).ConfigureAwait(false);
        return new Wire.AckCapsuleReply();
    }

    public override async Task<Wire.HeartbeatReply> Heartbeat(Wire.HeartbeatRequest r, ServerCallContext call)
    {
        var reply = new Wire.HeartbeatReply();
        reply.Lines.Add(await sessions
            .HeartbeatAsync(r.Envelope?.Session ?? "", Context(r.Envelope), call.CancellationToken)
            .ConfigureAwait(false));
        return reply;
    }

    public override async Task<Wire.SessionEndReply> SessionEnd(Wire.SessionEndRequest r, ServerCallContext call)
    {
        await sessions.EndAsync(r.Envelope?.Session ?? "", Context(r.Envelope), call.CancellationToken)
            .ConfigureAwait(false);
        return new Wire.SessionEndReply();
    }

    public override async Task<Wire.ReplayQueueReply> ReplayQueue(Wire.ReplayQueueRequest r, ServerCallContext call)
    {
        var report = await replayer.ReplayAsync(call.CancellationToken).ConfigureAwait(false);
        return new Wire.ReplayQueueReply
        {
            Applied = report.Applied, Duplicate = report.Duplicate, Rejected = report.Rejected,
            FilesDeleted = report.FilesDeleted
        };
    }

    public override async Task<Wire.ProjectAddReply> ProjectAdd(Wire.ProjectAddRequest r, ServerCallContext call)
    {
        var cls = r.Work ? DataClass.Work : DataClass.Personal;
        var p = new NewProject(r.Org is { Length: > 0 } org ? org : cls.ToString(), cls, r.Key, r.Name,
            r.HasRepoPath ? r.RepoPath : null);
        return new Wire.ProjectAddReply
        {
            Project = ToWire(await ubt.AddProjectAsync(p, Context(r.Envelope), call.CancellationToken)
                .ConfigureAwait(false))
        };
    }

    public override async Task<Wire.RepoAddReply> RepoAdd(Wire.RepoAddRequest r, ServerCallContext call)
    {
        return new Wire.RepoAddReply
        {
            RepoId = await ubt.AddRepoAsync(r.ProjectKey, r.Path, Context(r.Envelope), call.CancellationToken)
                .ConfigureAwait(false)
        };
    }

    public override async Task<Wire.ProjectsReply> Projects(Wire.ProjectsRequest r, ServerCallContext call)
    {
        var reply = new Wire.ProjectsReply();
        reply.Projects.Add((await ubt.ProjectsAsync(call.CancellationToken).ConfigureAwait(false)).Select(ToWire));
        return reply;
    }

    public override async Task<Wire.ImportReply> Import(Wire.ImportRequest r, ServerCallContext call)
    {
        if (r.ProjectKey.Length == 0)
            throw new RefusedException("import needs a project key");
        var rows = r.Rows.Select(t => new ImportRow(t.Number, t.ExternalSystem, t.ExternalId, t.Type,
            ParseStatus(t.Status), t.Title,
            t.HasDescription ? t.Description : null, t.HasSize ? ParseName<TaskSize>(t.Size, "size") : null,
            t.HasClosedAt ? Instant(t.ClosedAt) : null,
            t.HasClosedReason ? t.ClosedReason : null, [.. t.Labels], [.. t.Notes],
            [.. t.Links.Select(l => (l.Type, l.ToNumber))])).ToList();
        var ctx = Context(r.Envelope);
        var result = await ubt.ImportAsync(r.ProjectKey, rows, r.DryRun, ctx, call.CancellationToken)
            .ConfigureAwait(false);
        // an import is history, not news: the capsule mark goes to the import's last change, never to "the newest now". A second
        // writer call, so without the idempotency key; if it fails, the rows merely show as changes.
        if (!r.DryRun && !r.KeepChanges && result.Created > 0 && result.LastSeq > 0)
            await sessions
                .MarkSeenAsync(r.ProjectKey, result.LastSeq, ctx with { IdempotencyKey = null }, call.CancellationToken)
                .ConfigureAwait(false);
        var reply = new Wire.ImportReply { Created = result.Created, AlreadyPresent = result.AlreadyPresent };
        reply.Conflicts.Add(result.Conflicts);
        return reply;
    }

    public override async Task<Wire.ExportReply> Export(Wire.ExportRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        // numbers are per project, so a page position is only meaningful within one
        if (r.ProjectKey.Length == 0)
            throw new RefusedException("export needs a project key");
        var tasks = await ubt.ListAsync(new TaskQuery(r.ProjectKey, null, null, Limit(r.Limit, 200), r.AfterNumber), ct)
            .ConfigureAwait(false);
        var reply = new Wire.ExportReply();
        foreach (var t in tasks)
        {
            var item = new Wire.ExportItem { Task = ToWire(t) };
            var task = new TaskRef("#" + t.Id.ToString(CultureInfo.InvariantCulture));
            item.Notes.Add((await ubt.NotesAsync(task, ct).ConfigureAwait(false)).Select(ToWire));
            item.Links.Add((await ubt.LinksAsync(task, ct).ConfigureAwait(false)).Where(l => l.From == t.DisplayId)
                .Select(ToWire));
            reply.Items.Add(item);
        }

        return reply;
    }

    /// <summary>The task's changes, newest first, over the same read the site's history uses (D137).</summary>
    public override async Task<Wire.HistoryReply> History(Wire.HistoryRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var task = await RefAsync(r.Envelope, r.Ref, ct).ConfigureAwait(false);
        var page = await ubt
            .TaskHistoryAsync(task, r.BeforeSeq > 0 ? r.BeforeSeq : null, Limit(r.Limit, 20), null, null, ct)
            .ConfigureAwait(false);
        var reply = new Wire.HistoryReply
        {
            DisplayId = (await ubt.GetTaskAsync(task, ct).ConfigureAwait(false)).DisplayId, Total = page.Total,
            HasMore = page.HasMore
        };
        foreach (var i in page.Items)
        {
            var e = new Wire.HistoryEntry { Seq = i.Seq, At = Ms(i.By.At), Kind = i.Kind, Op = i.Op };
            if (i.By.Agent is { } agent)
                e.Agent = agent;
            if (i.By.Session is { } session)
                e.Session = session;
            if (i.By.Account is { } account)
                e.Account = account;
            if (i.By.Model is { } model)
                e.Model = model;
            if (i.By.Tokens is { } tokens)
                e.Tokens = tokens;
            if (i.Text is { } text)
                e.Text = text;
            if (i.Cause is { } cause)
                e.Cause = cause;
            foreach (var c in i.Changes)
            {
                var f = new Wire.FieldChange { Field = c.Field };
                if (c.From is { } from)
                    f.From = from;
                if (c.To is { } to)
                    f.To = to;
                e.Changes.Add(f);
            }

            reply.Entries.Add(e);
        }

        return reply;
    }

    public override async Task<Wire.BackupReply> Backup(Wire.BackupRequest r, ServerCallContext call)
    {
        var siteProblem = site?.BusyPort is { } port ? SiteProblem(port) : "";
        // none: the instance the queue replayer dispatches writes through
        if (backup is not { Enabled: true })
            return new Wire.BackupReply { SiteProblem = siteProblem };
        var reply = new Wire.BackupReply { Enabled = true, SiteProblem = siteProblem };
        if (r.RunNow)
            await backup.TryRunAsync(call.CancellationToken).ConfigureAwait(false);
        var status = backup.Status();
        reply.Copies = status.Copies;
        reply.Problems.Add(status.Problems);
        if (status.Last is { } last)
        {
            reply.LastPath = last.Path;
            reply.LastAtMs = last.At.ToUnixTimeMilliseconds();
            reply.LastVerified = last.Verified;
        }

        return reply;
    }

    /// <summary>
    ///     The site's problem as <c>aghub backup</c> prints it: the hub's own Error line (
    ///     <see cref="Program.SitePortBusyMessage" />).
    /// </summary>
    internal static string SiteProblem(int port)
    {
        return Program.SitePortBusyMessage.Replace("{Port}", port.ToString(CultureInfo.InvariantCulture),
            StringComparison.Ordinal);
    }

    /// <summary>Envelope strings as provenance; an empty string is unknown (null), never "".</summary>
    /// <exception cref="RefusedException">
    ///     The idempotency key or the session is in the site's space (
    ///     <see cref="SiteKeyPrefix" />).
    /// </exception>
    internal static ChangeContext Context(Wire.Envelope? e)
    {
        return e is null
            ? new ChangeContext(null, null, null, null, null)
            : new ChangeContext(AgentSession(e.Session), Known(e.Account), Known(e.Model), Known(e.Agent),
                e.HasTokens ? e.Tokens : null, AgentKey(e.IdempotencyKey));
    }

    private static string? AgentKey(string key)
    {
        return key.StartsWith(SiteKeyPrefix, StringComparison.Ordinal)
            ? throw new RefusedException(
                $"an idempotency key starting with '{SiteKeyPrefix}' is the site's: use another key")
            : Known(key);
    }

    /// <summary>An agent's session is never the site's (<c>site:&lt;id&gt;</c>): the owner's undo reverts site writes.</summary>
    private static string? AgentSession(string session)
    {
        return session.StartsWith(SiteKeyPrefix, StringComparison.Ordinal)
            ? throw new RefusedException(
                $"a session starting with '{SiteKeyPrefix}' is the site's: use another session")
            : Known(session);
    }

    private static string? Known(string s)
    {
        return s.Length == 0 ? null : s;
    }

    /// <summary>The explicit key, else the project of the envelope's directory; null when neither gives one.</summary>
    private async Task<string?> ProjectKeyAsync(Wire.Envelope? e, string key, CancellationToken ct)
    {
        if (key.Length > 0)
            return key;
        var dir = Wire.EnvelopeProject.ProjectDirectory(e);
        if (string.IsNullOrWhiteSpace(dir))
            return null;
        return (await ubt.ProjectForPathAsync(dir, ct).ConfigureAwait(false))?.Key;
    }

    /// <summary>A bare number is a task of the directory's project; a placeholder is the task its replay created.</summary>
    private async Task<TaskRef> RefAsync(Wire.Envelope? e, string text, CancellationToken ct)
    {
        if (text.Length > 0 && text.Length <= 18 && text.All(char.IsAsciiDigit))
            return TaskRef.Parse(
                $"{await ProjectKeyAsync(e, "", ct).ConfigureAwait(false) ?? throw NoProject(e)}-{text}");
        var r = TaskRef.Parse(text);
        if (r.IsPlaceholder && await sessions.ResolvePlaceholderAsync(r.Text, ct).ConfigureAwait(false) is { } id)
            return TaskRef.Parse("#" + id.ToString(CultureInfo.InvariantCulture));
        return r;
    }

    private static RefusedException NoProject(Wire.Envelope? e)
    {
        return new RefusedException(string.IsNullOrWhiteSpace(e?.Cwd)
            ? "no project given and no directory to find one"
            : $"no project given and {e.Cwd} is in no registered repository");
    }

    private static int Limit(int limit, int fallback)
    {
        return limit == 0 ? fallback : limit;
    }

    private static ItemStatus ParseStatus(string text)
    {
        return ItemStatusConverter.AllTexts.Contains(text, StringComparer.Ordinal)
            ? ItemStatusConverter.FromText(text)
            : throw new RefusedException(
                $"status '{text}' is not one of {string.Join(", ", ItemStatusConverter.AllTexts)}");
    }

    private static TEnum ParseName<TEnum>(string text, string what) where TEnum : struct, Enum
    {
        return Enum.GetNames<TEnum>().Contains(text, StringComparer.Ordinal)
            ? Enum.Parse<TEnum>(text)
            : throw new RefusedException($"{what} '{text}' is not one of {string.Join(", ", Enum.GetNames<TEnum>())}");
    }

    private static decimal ParseHours(string text)
    {
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var hours)
            ? hours
            : throw new RefusedException($"hours '{text}' is not a number like 1.5");
    }

    private static DateTimeOffset Instant(long unixMs)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
    }

    private static long Ms(DateTimeOffset at)
    {
        return at.ToUnixTimeMilliseconds();
    }

    private static CapsuleRequest CapsuleRequest(Wire.Envelope? e, IEnumerable<Wire.Worktree> worktrees)
    {
        return new CapsuleRequest(Known(e?.Session ?? ""), e?.Cwd ?? "",
            [.. worktrees.Select(w => new WorktreeInfo(w.Path, w.Branch))])
        { ProjectDir = Known(e?.ProjectDir ?? "") };
    }

    private static Wire.CapsuleReply ToWire(CapsuleResult c)
    {
        var w = new Wire.CapsuleReply { Text = c.Text, LastSeq = c.LastSeq, Truncated = c.Truncated };
        if (c.ProjectKey is not null)
            w.ProjectKey = c.ProjectKey;
        if (c.Goal is not null)
            w.Goal = c.Goal;
        return w;
    }

    private static Wire.LinkInfo ToWire(LinkView l)
    {
        return new Wire.LinkInfo { Id = l.Id, From = l.From, To = l.To, Type = l.Type };
    }

    private static Wire.ProjectInfo ToWire(ProjectView p)
    {
        return new Wire.ProjectInfo { Id = p.Id, OrgId = p.OrgId, Key = p.Key, Name = p.Name, Confirmed = p.Confirmed };
    }

    private static Wire.NoteInfo ToWire(NoteView n)
    {
        var w = new Wire.NoteInfo { Id = n.Id, Text = n.Text, CreatedAt = Ms(n.CreatedAt) };
        if (n.By is not null)
            w.By = n.By;
        return w;
    }

    private static Wire.TaskInfo ToWire(TaskView t)
    {
        var w = new Wire.TaskInfo
        {
            Id = t.Id, DisplayId = t.DisplayId, ProjectKey = t.ProjectKey, Type = t.Type, Title = t.Title,
            Status = ItemStatusConverter.ToText(t.Status),
            DisplayStatus = t.DisplayStatus, IsBlocked = t.IsBlocked, Priority = t.Priority.ToString(),
            Revision = t.Revision,
            CreatedAt = Ms(t.CreatedAt), UpdatedAt = Ms(t.UpdatedAt)
        };
        w.Labels.Add(t.Labels);
        if (t.Size is { } size)
            w.Size = size.ToString();
        if (t.Hours is { } hours)
            w.Hours = hours.ToString(CultureInfo.InvariantCulture);
        if (t.Description is not null)
            w.Description = t.Description;
        if (t.Design is not null)
            w.Design = t.Design;
        if (t.Acceptance is not null)
            w.Acceptance = t.Acceptance;
        if (t.DeferUntil is { } deferUntil)
            w.DeferUntil = Ms(deferUntil);
        if (t.DueAt is { } dueAt)
            w.DueAt = Ms(dueAt);
        if (t.ExternalSystem is not null)
            w.ExternalSystem = t.ExternalSystem;
        if (t.ExternalId is not null)
            w.ExternalId = t.ExternalId;
        if (t.ClaimedBy is not null)
            w.ClaimedBy = t.ClaimedBy;
        if (t.ClosedAt is { } closedAt)
            w.ClosedAt = Ms(closedAt);
        if (t.ClosedReason is not null)
            w.ClosedReason = t.ClosedReason;
        return w;
    }
}