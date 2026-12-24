using System.CommandLine;
using AgentsHub.Cli.Verbs;

namespace AgentsHub.Cli;

/// <summary>Registers a verb's body as its action: <paramref name="write" /> decides how an unreachable hub is reported.</summary>
public delegate void Bind(Command command, bool write, Func<Invocation, Task<int>> body);
