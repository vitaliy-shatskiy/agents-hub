using System.CommandLine;

namespace AgentsHub.Cli;

public sealed class GlobalOptions
{
    public Option<bool> Json { get; } = new("--json")
    { Description = "Print the hub's reply as proto JSON instead of TOON", Recursive = true };

    public Option<string> Cwd { get; } = new("--cwd")
    { Description = "The directory whose project bare numbers and defaults refer to", Recursive = true };

    /// <summary>
    ///     Applies a gated write: without it <c>memory merge|flip|unflip</c>, <c>atlas push</c> and the
    ///     two-step forms (see <see cref="Verbs.WriteVerbs" />) are dry runs (D45, D76); every other write is made at once
    ///     and accepts it.
    /// </summary>
    public Option<bool> Write { get; } = new("--write")
    {
        Description =
            "Apply a write: without it memory merge|flip|unflip, atlas push and add with --item or --context are a dry run; other writes need no --write",
        Recursive = true
    };

    /// <summary>Kept for older scripts: the value is ignored, the write becomes two-step (see <see cref="Verbs.WriteVerbs" />).</summary>
    public Option<bool> Stage { get; } = new("--stage") { Hidden = true, Recursive = true };

    /// <summary>Kept for older scripts: the value is ignored, the write becomes two-step (see <see cref="Verbs.WriteVerbs" />).</summary>
    public Option<string> Docs { get; } = new("--docs") { Hidden = true, Recursive = true };

    public IEnumerable<Option> All => [Json, Cwd, Write, Stage, Docs];
}
