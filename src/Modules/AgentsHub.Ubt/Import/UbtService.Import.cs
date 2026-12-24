using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Import;
using AgentsHub.Ubt.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

public sealed partial class UbtService
{
    private const int ImportBatch = 200;

    public Task<ImportResult> ImportAsync(string projectKey, IReadOnlyList<ImportRow> rows, bool dryRun,
        ChangeContext ctx, CancellationToken ct)
    {
        ValidImport(rows);
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var project = await ProjectAsync(db, projectKey, c).ConfigureAwait(false);
            var (create, present, conflicts) = await PlanImportAsync(db, project, rows, c).ConfigureAwait(false);
            if (conflicts.Count > 0 || dryRun)
                return new ImportResult(create.Count, present, conflicts);
            await CreateImportedAsync(db, project, create, now, c).ConfigureAwait(false);
            await LinkImportedAsync(db, project, rows, c).ConfigureAwait(false);
            // the batches cleared the tracker, so the project is read again
            project = await ProjectAsync(db, projectKey, c).ConfigureAwait(false);
            project.NextNumber = Math.Max(project.NextNumber, rows.Max(r => r.Number) + 1L);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            // inside this transaction the project's newest row is this import's last one; with nothing created there is none to point at
            var lastSeq = create.Count == 0
                ? 0
                : (await ChangeLogReader.LatestSinceAsync(Connection(db), project.Id, 0, 1, c).ConfigureAwait(false))
                .Select(r => r.Seq).SingleOrDefault();
            return new ImportResult(create.Count, present, [], lastSeq);
        }, ct);
    }

    private static void ValidImport(IReadOnlyList<ImportRow> rows)
    {
        if (rows is not { Count: > 0 })
            throw new RefusedException("nothing to import");
        foreach (var r in rows)
        {
            Required(r.ExternalSystem, $"external system of number {r.Number}");
            Required(r.ExternalId, $"external id of number {r.Number}");
            var name = ImportName(r);
            if (r.Number < 1)
                throw new RefusedException($"{name}: number {r.Number} is below 1");
            ValidType(r.Type);
            Defined(r.Status);
            if (r.Size is { } size)
                Defined(size);
            Required(r.Title, $"{name}: title");
            if (!IsClosed(r.Status) && (r.ClosedAt is not null || r.ClosedReason is not null))
                throw new RefusedException($"{name}: closed fields on a task that is not done or dropped");
            foreach (var label in r.Labels)
                ValidLabel(label);
            foreach (var note in r.Notes)
                Required(note, $"{name}: note");
            foreach (var (type, to) in r.Links)
            {
                if (!LinkTypes.IsValid(type) || LinkTypes.AffectsReadiness(type))
                    throw new RefusedException(
                        $"{name}: link type '{type}' must be lower-kebab and not a readiness type");
                if (to == r.Number)
                    throw new RefusedException($"{name}: links to itself");
            }
        }

        if (rows.GroupBy(r => r.Number).FirstOrDefault(g => g.Count() > 1) is { } number)
            throw new RefusedException($"number {number.Key} appears {number.Count()} times");
        if (rows.GroupBy(ImportName).FirstOrDefault(g => g.Count() > 1) is { } external)
            throw new RefusedException($"{external.Key} appears {external.Count()} times");
    }

    /// <summary>Splits the rows into new and already present and lists every conflict.</summary>
    private static async Task<(List<ImportRow> Create, int Present, List<string> Conflicts)> PlanImportAsync(
        UbtDbContext db, Project project,
        IReadOnlyList<ImportRow> rows, CancellationToken ct)
    {
        var numbers = rows.Select(r => (long)r.Number).ToList();
        var externalIds = rows.Select(r => r.ExternalId).Distinct(StringComparer.Ordinal).ToList();
        var byNumber = await db.Tasks.AsNoTracking().Where(t => t.ProjectId == project.Id && numbers.Contains(t.Number))
            .ToDictionaryAsync(t => t.Number, ct).ConfigureAwait(false);
        // the external-id index is global, so a row is matched in any project
        var byExternal = (await db.Tasks.AsNoTracking()
            .Where(t => t.ExternalSystem != null && externalIds.Contains(t.ExternalId!))
            .ToListAsync(ct).ConfigureAwait(false)).ToDictionary(t => (t.ExternalSystem!, t.ExternalId!));
        var foundIds = byExternal.Values.Select(t => t.Id).ToList();
        var labels = (await db.TaskLabels.Where(x => !x.IsRemoved && foundIds.Contains(x.TaskId))
            .Join(db.Labels, x => x.LabelId, l => l.Id, (x, l) => new { x.TaskId, l.Name })
            .ToListAsync(ct).ConfigureAwait(false)).ToLookup(x => x.TaskId, x => x.Name);
        var notes = (await db.Notes.Where(n => foundIds.Contains(n.TaskId)).OrderBy(n => n.Id)
            .Select(n => new { n.TaskId, n.Text })
            .ToListAsync(ct).ConfigureAwait(false)).ToLookup(n => n.TaskId, n => n.Text);
        // a link target outside the project can never equal a row's link, so its number stands for it as -1
        var links = (await db.Links.Where(l => !l.IsRemoved && foundIds.Contains(l.FromTaskId))
            .Join(db.Tasks, l => l.ToTaskId, t => t.Id,
                (l, t) => new { l.FromTaskId, l.Type, Number = t.ProjectId == project.Id ? t.Number : -1L })
            .ToListAsync(ct).ConfigureAwait(false)).ToLookup(l => l.FromTaskId, l => (l.Type, l.Number));

        var create = new List<ImportRow>();
        var present = 0;
        var conflicts = new List<string>();
        foreach (var r in rows)
            if (byExternal.TryGetValue((r.ExternalSystem, r.ExternalId), out var task))
            {
                var differ = Differences(r, task, project.Id, labels[task.Id], notes[task.Id], links[task.Id]);
                if (differ.Count == 0)
                    present++;
                else
                    conflicts.Add(
                        $"{ImportName(r)}: exists as task #{task.Id} with another {string.Join(", ", differ)}");
            }
            else if (byNumber.TryGetValue(r.Number, out var taken))
            {
                conflicts.Add($"{ImportName(r)}: number {r.Number} is taken by {DisplayId(project.Key, taken.Number)}");
            }
            else
            {
                create.Add(r);
            }

        var imported = numbers.ToHashSet();
        var outside = rows.SelectMany(r => r.Links.Select(l => (long)l.ToNumber)).Where(n => !imported.Contains(n))
            .Distinct().ToList();
        if (outside.Count > 0)
        {
            var existing = await db.Tasks.Where(t => t.ProjectId == project.Id && outside.Contains(t.Number))
                .Select(t => t.Number)
                .ToListAsync(ct).ConfigureAwait(false);
            conflicts.AddRange(outside.Except(existing).Select(n =>
                $"a link points at number {n}, which is neither imported nor in {project.Key}"));
        }

        return (create, present, conflicts);
    }

    private static List<string> Differences(ImportRow r, TaskItem t, long projectId, IEnumerable<string> labels,
        IEnumerable<string> notes,
        IEnumerable<(string Type, long Number)> links)
    {
        var differ = new List<string>();
        Check(t.ProjectId == projectId, "project");
        Check(t.Number == r.Number, "number");
        Check(t.Type == r.Type, "type");
        Check(t.Status == r.Status, "status");
        Check(t.Title == r.Title, "title");
        Check(t.Description == r.Description, "description");
        Check(t.Size == r.Size, "size");
        Check(t.ClosedAt == r.ClosedAt, "closedAt");
        Check(t.ClosedReason == r.ClosedReason, "closedReason");
        Check(
            labels.Order(StringComparer.Ordinal)
                .SequenceEqual(r.Labels.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)), "labels");
        Check(notes.SequenceEqual(r.Notes), "notes");
        Check(links.ToHashSet().SetEquals(r.Links.Select(l => (l.Type, (long)l.ToNumber))), "links");
        return differ;

        void Check(bool same, string field)
        {
            if (!same)
                differ.Add(field);
        }
    }

    private static async Task CreateImportedAsync(UbtDbContext db, Project project, IReadOnlyList<ImportRow> rows,
        DateTimeOffset now, CancellationToken ct)
    {
        var names = rows.SelectMany(r => r.Labels).Distinct(StringComparer.Ordinal).ToList();
        var labelIds = names.Zip(await EnsureLabelsAsync(db, names, ct).ConfigureAwait(false))
            .ToDictionary(x => x.First, x => x.Second, StringComparer.Ordinal);
        foreach (var batch in rows.Chunk(ImportBatch))
        {
            var tasks = batch.Select(r => new TaskItem
            {
                OrgId = project.OrgId, ProjectId = project.Id, Number = r.Number, Type = r.Type, Title = r.Title,
                Status = r.Status, Size = r.Size,
                Description = r.Description, ExternalSystem = r.ExternalSystem, ExternalId = r.ExternalId,
                ClosedAt = r.ClosedAt,
                ClosedReason = r.ClosedReason, CreatedAt = now, UpdatedAt = now
            }).ToList();
            db.Tasks.AddRange(tasks);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            foreach (var (r, task) in batch.Zip(tasks))
            {
                foreach (var name in r.Labels.Distinct(StringComparer.Ordinal))
                    db.TaskLabels.Add(new TaskLabel
                    { TaskId = task.Id, LabelId = labelIds[name], OrgId = task.OrgId, ProjectId = task.ProjectId });
                foreach (var note in r.Notes)
                    AddNote(db, task, note, now);
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            // keeps change detection linear over a large import
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>The targets were already checked by <see cref="PlanImportAsync"/>.</summary>
    private static async Task LinkImportedAsync(UbtDbContext db, Project project, IReadOnlyList<ImportRow> rows,
        CancellationToken ct)
    {
        var wanted = rows.SelectMany(r => r.Links.Select(l => (From: (long)r.Number, To: (long)l.ToNumber, l.Type)))
            .Distinct().ToList();
        if (wanted.Count == 0)
            return;
        var numbers = wanted.SelectMany(w => new[] { w.From, w.To }).Distinct().ToList();
        var ids = await db.Tasks.Where(t => t.ProjectId == project.Id && numbers.Contains(t.Number))
            .ToDictionaryAsync(t => t.Number, t => t.Id, ct).ConfigureAwait(false);
        var fromIds = wanted.Select(w => ids[w.From]).Distinct().ToList();
        var live = (await db.Links.Where(l => !l.IsRemoved && fromIds.Contains(l.FromTaskId))
            .Select(l => new { l.FromTaskId, l.ToTaskId, l.Type })
            .ToListAsync(ct).ConfigureAwait(false)).Select(l => (l.FromTaskId, l.ToTaskId, l.Type)).ToHashSet();
        foreach (var (from, to, type) in wanted)
            if (live.Add((ids[from], ids[to], type)))
                db.Links.Add(new Link
                {
                    FromTaskId = ids[from], ToTaskId = ids[to], OrgId = project.OrgId, ProjectId = project.Id,
                    Type = type
                });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private static string ImportName(ImportRow r)
    {
        return $"{r.ExternalSystem}:{r.ExternalId}";
    }
}