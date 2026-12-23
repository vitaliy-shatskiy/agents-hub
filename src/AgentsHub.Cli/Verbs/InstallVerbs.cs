using System.CommandLine;
using System.CommandLine.Parsing;
using AgentsHub.Cli.Verbs.Installer;
using AgentsHub.Install;
using AgentsHub.Install.Plan;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     <c>install</c> and its verbs. Every verb but <c>package</c> checks elevation first, before the machine port exists, and
///     every one takes only its own options (anything else exits 2 before any read). Exit 0 done or a dry run, 1 a step failed or something
///     remains, 2 not elevated, blocked or the lock held.
/// </summary>
public static class InstallVerbs
{
    private const string NotElevated = "not elevated: run from an elevated terminal; nothing was changed";

    public static Command Install(CliHost host, InstallHost install)
    {
        var o = new InstallOptionSet();
        var command = new Command("install",
            "Install or upgrade the hub's Windows service from the package this aghub lies in, or from a checkout; a dry run prints the plan and changes nothing, --apply runs it (elevated)");
        o.AddTo(command);
        Act(command, host, install, (parse, context, ct) => InstallRun.RunAsync(context, o.Read(parse), ct));
        foreach (var verb in (Command[])
                 [
                     Uninstall(host, install), Restart(host, install),
                     Flip("flip-grant", "dir", "Grant the hub account Modify on a memory directory before memory flip (dry run; --apply; elevated)", host, install,
                         FlipRuns.GrantAsync),
                     Flip("flip-revoke", "dir", "Remove the flip grant once the hub proves the directory unflipped (dry run; --apply; elevated)", host, install,
                         FlipRuns.RevokeAsync),
                     Flip("restore-access", "entry", "Write back the access list the install log recorded for an entry before its flip grant (dry run; --apply; elevated)",
                         host, install, FlipRuns.RestoreAsync),
                     Flip("flip-accept", "entry", "Keep an owner's change made while flipped: its list as it is now becomes the record (dry run; --apply; elevated)",
                         host, install, FlipRuns.AcceptAsync),
                     Package(host, install),
                 ])
            command.Subcommands.Add(verb);
        return command;
    }

    private static Command Uninstall(CliHost host, InstallHost install)
    {
        var apply = Flag("--apply", "Remove; without it a dry run names what it would remove");
        var account = Text("--account", "The hub account (default aghub)");
        var dataDir = Text("--data-dir", "The data directory (default: the registered one)");
        var queueDir = Text("--queue-dir", "The offline queue directory (default: the registered one)");
        var hookJournalDir = Text("--hook-journal-dir", "The hook journal directory (default: the registered one)");
        var removeAccount = Flag("--remove-account", "Also the account's queue access, hook journal grant, rights, profile and user");
        var removeData = Flag("--remove-data", "Also the data directory; a backup directory outside it stays");
        var keepFlipGrants = Flag("--keep-flip-grants", "Keep every flip grant and the grants on its directory and above");
        var command = new Command("uninstall", "Remove the service, its event source, bin\\current with its machine Path entry and exactly the logged grants (dry run; --apply; elevated)")
        {
            apply, account, dataDir, queueDir, hookJournalDir, removeAccount, removeData, keepFlipGrants,
        };
        Act(command, host, install, (parse, context, ct) => ServiceRuns.UninstallAsync(context, new InstallOptions
        {
            Account = parse.GetValue(account) ?? "aghub", DataDir = parse.GetValue(dataDir), QueueDir = parse.GetValue(queueDir),
            HookJournalDir = parse.GetValue(hookJournalDir), RemoveAccount = parse.GetValue(removeAccount), RemoveData = parse.GetValue(removeData),
            KeepFlipGrants = parse.GetValue(keepFlipGrants), Apply = parse.GetValue(apply),
        }, ct));
        return command;
    }

    private static Command Restart(CliHost host, InstallHost install)
    {
        var wipe = Flag("--wipe-data", "Start on an empty database: a verified copy first, then exactly the database files are deleted");
        var confirm = Flag("--i-understand-this-deletes-the-database", "The confirmation --wipe-data requires");
        var noBackup = Flag("--no-backup", "With --wipe-data: no verified copy first");
        var aghub = Text("--aghub", "With --wipe-data: the CLI that asks the hub for the copy, a full path under <DataDir>\\bin");
        var command = new Command("restart", "Restart the service and check it serves its pipe again; it writes at once, no dry run (elevated)") { wipe, confirm, noBackup, aghub };
        Act(command, host, install, (parse, context, ct) => ServiceRuns.RestartAsync(context, new InstallOptions
        {
            WipeData = parse.GetValue(wipe), ConfirmWipeData = parse.GetValue(confirm), NoBackup = parse.GetValue(noBackup), Aghub = parse.GetValue(aghub),
        }, ct));
        return command;
    }

    private static Command Package(CliHost host, InstallHost install)
    {
        var version = new Option<string>("--version") { Description = "What the programs in it report (<major>.<minor>.<patch>)", Required = true };
        var output = new Option<string>("--out") { Description = "The directory the zip goes into", Required = true };
        var command = new Command("package", "Build the clean checkout into a zip others install from, with its sha256 file; it writes at once, no dry run (no administrator rights)")
            { version, output };
        Act(command, host, install, (parse, context, ct) => PackageRun.RunAsync(context, parse.GetRequiredValue(version), parse.GetRequiredValue(output), ct), false);
        return command;
    }

    private static Command Flip(string name, string what, string description, CliHost host, InstallHost install,
        Func<InstallContext, string, bool, CancellationToken, Task<VerbRun>> run)
    {
        var path = new Argument<string>(what) { Description = "A full path" };
        var apply = Flag("--apply", "Change the machine; without it a dry run");
        var command = new Command(name, description) { path, apply };
        Act(command, host, install, (parse, context, ct) => run(context, parse.GetValue(path) ?? "", parse.GetValue(apply), ct));
        return command;
    }

    private static void Act(Command command, CliHost host, InstallHost install, Func<ParseResult, InstallContext, CancellationToken, Task<VerbRun>> body,
        bool elevated = true)
    {
        command.SetAction(async (parse, ct) =>
        {
            if (Foreign(parse) is { Count: > 0 } foreign)
            {
                foreach (var name in foreign)
                    await host.Error.WriteLineAsync($"error: {VerbPath(parse.CommandResult)} does not take {name}: nothing was read or changed", CancellationToken.None).ConfigureAwait(false);
                return Exit.CouldNotRun;
            }

            if (elevated && !install.IsElevated())
            {
                await host.Error.WriteLineAsync(NotElevated, CancellationToken.None).ConfigureAwait(false);
                return Exit.CouldNotRun;
            }

            VerbRun run;
            try
            {
                run = await body(parse, InstallContext.Of(install.Machine(), host), ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // the verb's boundary: a port call that threw ends the run as a line
                run = new VerbRun(VerbRun.Remains, [$"FAILED: {e.GetBaseException().Message.Trim()}"]);
            }

            // the machine may be changed by now: a cancelled run still says what was done
            foreach (var line in run.Lines)
                await host.Out.WriteLineAsync(line, CancellationToken.None).ConfigureAwait(false);
            return run.Exit;
        });
    }

    /// <summary>Options the running verb does not take: the parser accepts them, and the verb would run without them.</summary>
    private static List<string> Foreign(ParseResult parse)
    {
        var own = parse.CommandResult.Command.Options;
        List<string> foreign = [];
        for (var result = parse.CommandResult; result is not null; result = result.Parent as CommandResult)
            foreign.AddRange(result.Children.OfType<OptionResult>().Where(o => !o.Implicit && !own.Contains(o.Option))
                .Select(o => o.IdentifierToken?.Value ?? o.Option.Name));
        return foreign;
    }

    private static string VerbPath(CommandResult result)
    {
        return result.Parent is CommandResult { Parent: CommandResult } parent ? $"{VerbPath(parent)} {result.Command.Name}" : result.Command.Name;
    }

    internal static Option<string> Text(string name, string description)
    {
        return new Option<string>(name) { Description = description };
    }

    internal static Option<bool> Flag(string name, string description)
    {
        return new Option<bool>(name) { Description = description };
    }
}
