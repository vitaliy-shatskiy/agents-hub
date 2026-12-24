using AgentsHub.Site;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;

// SiteTokenSeed <count> <hub config arguments...>: starts the hub core over the given database with no site port, prints <count> enrolment tokens, one per line, each live 10 minutes, and stops.
// The web smoke runs it before it starts the hub itself, so the hub gets no test endpoint and no test switch.
if (args.Length < 1 || !int.TryParse(args[0], out var count) || count < 1)
{
    await Console.Error.WriteLineAsync("usage: SiteTokenSeed <count> <hub config arguments...>");
    return 2;
}

// never the installed hub's database: without a data path the core would open (and migrate) the machine's default one
if (!args.Where((a, i) => a.StartsWith("--Hub:DataPath=", StringComparison.OrdinalIgnoreCase)
        ? a.Length > "--Hub:DataPath=".Length
        : string.Equals(a, "--Hub:DataPath", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
          args[i + 1].Length > 0).Any())
{
    await Console.Error.WriteLineAsync(
        "SiteTokenSeed: refused - pass --Hub:DataPath=<test database>; it never runs over the default database");
    return 2;
}

var app = AgentsHub.Core.Program.Build([.. args[1..], "--Hub:SitePort=0"],
    b => b.Services.AddGraphQLServer().ModifyOptions(o => o.LazyInitialization = true));
await app.StartAsync();
try
{
    var site = app.Services.GetRequiredService<ISiteService>();
    for (var i = 0; i < count; i++)
        await Console.Out.WriteLineAsync((await site.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10),
            ChangeContext.Owner, CancellationToken.None)).Token);
}
finally
{
    await app.StopAsync();
    await app.DisposeAsync();
}

return 0;