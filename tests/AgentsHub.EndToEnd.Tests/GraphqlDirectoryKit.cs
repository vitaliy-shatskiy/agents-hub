using System.Diagnostics;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Shared by the GraphqlDirectory test classes; each test starts its own hub, as a switch changes its state.</summary>
internal static class GraphqlDirectoryKit
{
    internal const string Kettle =
        "---\nname: kettle\ndescription: The kettle\nmetadata:\n  type: project\n---\n\nThe kettle is in the kitchen.\n";

    internal const string Notes =
        "---\nname: notes\ndescription: Notes\nmetadata:\n  type: user\n---\n\nThe owner keeps notes in a notebook.\n";

    internal const string Rollout =
        "---\nname: rollout\ndescription: The rollout\nmetadata:\n  type: project\n---\n\nThe rollout goes region by region.\n";

    internal const string Dirs =
        "query { memoryDirectories { switched total inProgress { key } items { id key path state orgName work noProject configOrder "
        + "cards facts switchStepUp { action subject } switchBackStepUp { action subject } importStepUp { action subject } } } }";

    internal const string Switch =
        "mutation($id: ID!, $g: String!) { switchDirectory(id: $id, grant: $g) { state key } }";

    internal const string SwitchBack =
        "mutation($id: ID!, $g: String!) { switchBackDirectory(id: $id, grant: $g) { state key } }";

    internal const string Check =
        "mutation($id: ID!, $b: Boolean!) { checkSwitch(id: $id, back: $b) { directory ready reasons cardFiles cardFileCount workBeforePersonal } }";

    internal const string Import =
        "mutation($id: ID!, $g: String!) { importDirectory(id: $id, grant: $g) { directory { state key } cards facts sourceLines linesLanded unreadable } }";

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Two personal roots and the work root with a card in each, the scheduler on (a switch needs its memory rescan).
    /// </summary>
    internal static Task<MemoryHub> StartAsync(Action<WebApplicationBuilder>? configure = null,
        Action<MemoryHub>? before = null,
        params ExtraRoot[] extra)
    {
        return MemoryHub.StartAsync(new MemoryHubOptions
        {
            Args = ["--Scheduling:Enabled=true"],
            Configure = configure,
            BeforeStart = before,
            ExtraRoots = [new ExtraRoot("personal2", MemoryHub.PersonalOrg), .. extra],
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>>(StringComparer.Ordinal)
            {
                ["personal"] = [("kettle.md", Kettle)],
                ["personal2"] = [("notes.md", Notes)],
                ["work"] = [("rollout.md", Rollout)],
                ["notimp"] = [("later.md", Notes.Replace("notes", "later", StringComparison.Ordinal))],
                ["alias"] = [("alias.md", Notes.Replace("notes", "alias", StringComparison.Ordinal))],
                ["jtarget"] = [("linked.md", Notes.Replace("notes", "linked", StringComparison.Ordinal))]
            }
        });
    }

    internal static void NoErrors(JsonNode? body)
    {
        Assert.True(body?["errors"] is null, body?["errors"]?.ToJsonString());
    }

    internal static string? Code(JsonNode? body)
    {
        return body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>();
    }

    internal static string? Message(JsonNode? body)
    {
        return body?["errors"]?[0]?["message"]?.GetValue<string>();
    }

    internal static async Task<JsonArray> RowsAsync(MemoryHub h, SiteSession? session = null)
    {
        var body = await (session ?? h.Site).QueryAsync(Dirs);
        NoErrors(body);
        return body!["data"]!["memoryDirectories"]!["items"]!.AsArray();
    }

    internal static async Task<JsonNode> RowAsync(MemoryHub h, string folder)
    {
        return (await RowsAsync(h)).Single(r =>
            string.Equals(r!["key"]!.GetValue<string>(), MemoryActions.DirectoryKey(h.Root(folder)), StringComparison.Ordinal))!;
    }

    internal static string Id(JsonNode row)
    {
        return row["id"]!.GetValue<string>();
    }

    internal static string Key(JsonNode row)
    {
        return row["key"]!.GetValue<string>();
    }

    internal static string State(JsonNode row)
    {
        return row["state"]!.GetValue<string>();
    }

    /// <summary>A Relay id of the type of <paramref name="known" /> over another key, as a client could forge one.</summary>
    internal static string IdOver(string known, string key)
    {
        var text = Encoding.UTF8.GetString(Convert.FromBase64String(known));
        Assert.StartsWith("MemoryDirectory:", text, StringComparison.Ordinal);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes("MemoryDirectory:" + key));
    }

    /// <summary>A switch needs a memory rescan within the last 30 minutes.</summary>
    internal static async Task RescanAsync(MemoryHub h)
    {
        var run = await h.Services.GetRequiredService<IHubJobs>().RunNowAsync("memory-rescan", ChangeContext.Owner, Ct);
        Assert.True(run.Ok, run.Detail);
    }

    internal static Task<string> SwitchGrantAsync(MemoryHub h, JsonNode row, SiteSession? session = null)
    {
        return h.StepUpAsync(OwnerActions.SwitchDirectory, Key(row), session);
    }

    internal static async Task<JsonNode?> SwitchAsync(MemoryHub h, JsonNode row, string grant,
        SiteSession? session = null)
    {
        return await (session ?? h.Site).QueryAsync(Switch, new { id = Id(row), g = grant });
    }

    /// <summary>The flip's hold between its gate and its state change (internal to the Memory module).</summary>
    internal static void SetAfterGate(MemoryHub h, Func<CancellationToken, Task>? hold)
    {
        var directories = h.Services.GetRequiredService<IMemoryDirectories>();
        var property = directories.GetType().GetProperty("AfterGate", BindingFlags.Instance | BindingFlags.NonPublic)
                       ?? throw new InvalidOperationException("MemoryDirectories.AfterGate is gone");
        property.SetValue(directories, hold);
    }

    internal static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var last = default(T)!; // assigned by the first read below
        await Poll.UntilAsync(async () =>
        {
            last = await read();
            return done(last);
        }, "a read in the awaited state", TestTimeouts.Hang, Ct);
        return last;
    }

    internal static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in new[] { "/c", "mklink", "/J", link, target })
            start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"mklink /J failed: {p.StandardError.ReadToEnd()}");
    }

    internal static async Task<(long Org, long Project)> ProjectAsync(MemoryHub h, string key)
    {
        var p = (await h.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(x => string.Equals(x.Key, key, StringComparison.Ordinal));
        return (p.OrgId, p.Id);
    }

    internal static async Task<string> FactIdAsync(MemoryHub h, string displayId)
    {
        var body = await h.QueryAsync("query($d: String!) { fact(displayId: $d, scope: { project: \"DM\" }) { id } }",
            new { d = displayId });
        NoErrors(body);
        return body!["data"]!["fact"]!["id"]!.GetValue<string>();
    }

    internal static async Task<int> CreatedDuringAsync(string dir, Func<Task> act)
    {
        var created = 0;
        var marker = Path.Combine(dir, $"created-during-{Guid.NewGuid():N}.marker");
        var markerSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(dir) { IncludeSubdirectories = true, EnableRaisingEvents = true };
        watcher.Created += (_, e) =>
        {
            if (string.Equals(e.FullPath, marker, StringComparison.OrdinalIgnoreCase))
                markerSeen.TrySetResult();
            else
                Interlocked.Increment(ref created);
        };
        await act();
        // the watcher reports in order: once it reports a file made after the act, it has reported every earlier one
        await File.WriteAllBytesAsync(marker, [], Ct);
        await markerSeen.Task.WaitAsync(TestTimeouts.Hang, Ct);
        File.Delete(marker);
        return Volatile.Read(ref created);
    }

    internal static async Task<ClientWebSocket> SubscribeAsync(MemoryHub h, string id)
    {
        var (socket, status) = await h.Hub.WebSocketAsync(h.Site.Cookies);
        Assert.True(socket is not null, $"handshake {status}");
        await SendAsync(socket, new JsonObject { ["type"] = "connection_init", ["payload"] = new JsonObject() });
        Assert.Equal("connection_ack", (await NextAsync(socket))["type"]?.GetValue<string>());
        await SendAsync(socket, new JsonObject
        {
            ["id"] = "1", ["type"] = "subscribe",
            ["payload"] = new JsonObject
            {
                ["query"] = "subscription($id: ID!) { directorySwitch(id: $id) { directory step of name done error } }",
                ["variables"] = new JsonObject { ["id"] = id }
            }
        });
        return socket;
    }

    internal static async Task SendAsync(ClientWebSocket socket, JsonObject message)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text,
            true, Ct);
    }

    internal static async Task<JsonNode> NextAsync(ClientWebSocket socket)
    {
        // one deadline for the next message: a stream that only pings fails the test instead of hanging it
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TestTimeouts.Hang);
        while (true)
        {
            var buffer = new byte[64 * 1024];
            using var text = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, timeout.Token);
                await text.WriteAsync(buffer.AsMemory(0, result.Count), timeout.Token);
            } while (!result.EndOfMessage);

            var message = JsonNode.Parse(text.ToArray())!;
            if (!string.Equals(message["type"]?.GetValue<string>(), "ping", StringComparison.Ordinal))
                return message;
            await SendAsync(socket, new JsonObject { ["type"] = "pong" });
        }
    }

    internal static async Task<List<JsonNode>> StepsAsync(ClientWebSocket socket)
    {
        var steps = new List<JsonNode>();
        while (true)
        {
            var message = await NextAsync(socket);
            if (!string.Equals(message["type"]?.GetValue<string>(), "next", StringComparison.Ordinal))
                return string.Equals(message["type"]?.GetValue<string>(), "complete", StringComparison.Ordinal)
                    ? steps
                    : throw new InvalidOperationException(message.ToJsonString());
            steps.Add(message["payload"]!["data"]!["directorySwitch"]!);
        }
    }

    /// <summary>Read from the provenance of a write the session made.</summary>
    internal static async Task<string> SessionAsync(MemoryHub h)
    {
        var (org, pid) = await ProjectAsync(h, "DM");
        var fact = await h.Services.GetRequiredService<IMemoryService>()
            .AddFactAsync(new NewFact(org, pid, FactType.Project, "A session marker."), ChangeContext.Owner, Ct);
        NoErrors(await h.QueryAsync("mutation($id: ID!) { markFactVerified(id: $id) { displayId } }",
            new { id = await FactIdAsync(h, fact.DisplayId) }));
        var session =
            h.Hub.Text("SELECT Session FROM log_Change WHERE Session LIKE 'site:%' ORDER BY Seq DESC LIMIT 1")!;
        return session["site:".Length..];
    }
}
