using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Storage;

/// <summary>The writes made through the site: the candidates of the site's undo stack.</summary>
public static partial class ChangeLogReader
{
    /// <summary>The session of the site's sign-in and enrolment ceremonies: nobody signed in wrote it.</summary>
    private const string SigninSession = "site:signin";

    /// <summary>
    ///     Ids of the writes since <paramref name="since" />, newest first, made through the site: every row passes
    ///     <see cref="IsSiteOwner" />, has a write id, is not a <c>schema</c> op, and is of <paramref name="entities" /> or a
    ///     side row (a <c>project</c> update of <c>nextNumber</c> only, a <c>label</c> create); at least one row is of
    ///     <paramref name="entities" />.
    /// </summary>
    /// <remarks>Reads newest first and stops at the first row older than <paramref name="since" />: log order is time order.</remarks>
    public static async Task<IReadOnlyList<long>> SiteWritesAsync(SqliteConnection c,
        IReadOnlyCollection<string> entities, DateTimeOffset since,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entities);
        using var cmd = Command(c,
            "SELECT At, Entity, Op, Changed, Session, Agent, WriteId FROM log_Change ORDER BY Seq DESC");
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var limit = since.ToUnixTimeMilliseconds();
        var order = new List<long>();
        var verdict = new Dictionary<long, (bool Ok, bool Main)>();
        var broken = new HashSet<long>();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            if (r.GetInt64(0) < limit)
                break;
            if (Number(r, 6) is not { } write)
                continue;
            var entity = r.GetString(1);
            var main = entities.Contains(entity);
            var ok = IsSiteOwner(Text(r, 4), Text(r, 5)) && r.GetString(2) != LogSchemaSync.Op
                                                         && (main || IsSideRow(entity, r.GetString(2), Text(r, 3)));
            if (!verdict.TryGetValue(write, out var v))
            {
                order.Add(write);
                v = (true, false);
            }

            verdict[write] = (v.Ok && ok, v.Main || main);
        }

        return [.. order.Where(w => verdict[w] is { Ok: true, Main: true })];
    }

    /// <summary>Whether a row was written by the signed-in owner through the site; any other row is an agent's or the CLI's.</summary>
    public static bool IsSiteOwner(string? session, string? agent)
    {
        return agent == "owner" && session is not null && session.StartsWith("site:", StringComparison.Ordinal) &&
               session != SigninSession;
    }

    /// <summary>A row a site write carries beside its own: the project number bump of a task create, a new label.</summary>
    private static bool IsSideRow(string entity, string op, string? changed)
    {
        if (entity == "label")
            return op == "create";
        if (entity != "project" || op != "update" || changed is null)
            return false;
        using var doc = JsonDocument.Parse(changed);
        return doc.RootElement.EnumerateArray().All(x => x.GetProperty("f").GetString() == "nextNumber");
    }
}