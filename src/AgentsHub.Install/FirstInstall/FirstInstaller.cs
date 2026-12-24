using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.PathEntry;
using AgentsHub.Install.Retention;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     Applies a first install: each step is written ahead to the journal, and a failed step undoes what the run created.
///     A kill or a cancellation leaves the journal; the next run undoes it before it plans.
/// </summary>
public sealed class FirstInstaller(InstallMachine machine)
{
    public static IReadOnlyList<string> StepNames { get; } = [.. FirstInstallSteps.Order.Select(s => s.Name)];

    /// <summary>
    ///     Null when no journal is left. Else the undo of the cut run (exit 1), or exit 2 with nothing changed when the journal
    ///     cannot be read or cannot be trusted. The undo touches only what <paramref name="scope" /> allows.
    /// </summary>
    public async Task<FirstInstallOutcome?> FinishCutRunAsync(string journalPath, GrantPlaces places, FirstInstallScope scope)
    {
        switch (FirstInstallJournal.Read(machine.Files, machine.AccessControl, journalPath))
        {
            case JournalUntrusted untrusted:
                return new FirstInstallOutcome(
                    [$"blocked: the first-install journal {journalPath} cannot be trusted ({untrusted.Reason}): nothing was changed; inspect it, undo what it names by hand, then remove it"],
                    2);
            case JournalUnreadable unreadable:
                return new FirstInstallOutcome(
                    [$"blocked: the first-install journal {journalPath} cannot be read ({unreadable.Reason}): nothing was changed; inspect it, undo what it names by hand, then remove it"],
                    2);
            case JournalFound found when IsFinished(found.Journal):
                return DeleteFinished(found.Journal);
            case JournalFound found:
                List<string> lines = [$"a first install was cut: undoing what its journal {journalPath} says it created"];
                lines.AddRange(await new FirstInstallUndo(machine, places, found.Journal) { Scope = scope }.RunAsync().ConfigureAwait(false));
                lines.Add("run the install again");
                return new FirstInstallOutcome(lines, 1);
            default:
                return null;
        }
    }

    public async Task<FirstInstallOutcome> RunAsync(FirstInstallRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await FinishCutRunAsync(request.JournalPath, request.Places, FirstInstallScope.Of(request.Plan.Options)).ConfigureAwait(false) is { } cut)
            return cut;
        // a plan made before an earlier run finished: that install stands, and a first install never runs over it
        if (machine.Services.Query(Plan.RegisteredService.Name) is not null)
            return new FirstInstallOutcome(
                [$"blocked: service {Plan.RegisteredService.Name} is installed: nothing was changed; run the install again, it plans an upgrade"], 2);
        var run = new FirstInstallRun(machine, request, FirstInstallJournal.Begin(machine.Files, machine.AccessControl, request.JournalPath));
        try
        {
            foreach (var step in FirstInstallSteps.Order)
                if (await StepAsync(run, step, ct).ConfigureAwait(false) is { } failed)
                    return await UndoAsync(run, step, failed).ConfigureAwait(false);
        }
        finally
        {
            run.Password?.Dispose();
        }

        return Installed(run);
    }

    /// <summary>Null when the step held; else why it failed. A cancellation is a kill: it is rethrown, the journal stays.</summary>
    private static async Task<string?> StepAsync(FirstInstallRun run, FirstInstallStep step, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            run.Journal.Intent(step.Name, step.Probe(run));
            if (await step.RunAsync(run, ct).ConfigureAwait(false) is { } refused)
                return refused;
            run.Journal.Done();
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // any failure of the machine is the step's failure, and the undo takes back what it made
            return e.GetBaseException().Message.Trim();
        }
    }

    private async Task<FirstInstallOutcome> UndoAsync(FirstInstallRun run, FirstInstallStep step, string failure)
    {
        run.Lines.Add($"FAILED step '{step.Name}': {failure}");
        run.Lines.Add("undoing what this run created, newest first; what it found stays");
        var undo = await new FirstInstallUndo(machine, run.Request.Places, run.Journal) { Scope = FirstInstallScope.Of(run.Options) }.RunAsync()
            .ConfigureAwait(false);
        run.Lines.AddRange(undo);
        return new FirstInstallOutcome(run.Lines, 1);
    }

    /// <summary>Every step done: the install finished and only the journal's delete was cut, so nothing is undone.</summary>
    private static bool IsFinished(FirstInstallJournal journal)
    {
        return journal.Steps.All(s => s.Done) && journal.Steps.Select(s => s.Step).SequenceEqual(StepNames, StringComparer.Ordinal);
    }

    /// <summary>Null when the finished run's journal is gone (the run goes on); a delete that fails is a REMAINS line, exit 1.</summary>
    private static FirstInstallOutcome? DeleteFinished(FirstInstallJournal journal)
    {
        return DeleteFailure(journal) is { } failure
            ? new FirstInstallOutcome(
                [$"REMAINS: the journal {journal.Path} of a finished first install could not be deleted ({failure}): delete it, then run again"], 1)
            : null;
    }

    /// <summary>Null when the journal is gone; else why its delete failed.</summary>
    private static string? DeleteFailure(FirstInstallJournal journal)
    {
        try
        {
            journal.Delete();
            return null;
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return e.GetBaseException().Message.Trim();
        }
    }

    /// <summary>After the last step and never undone: without the entry the install stands, and the line says what to add by hand.</summary>
    private string CliOnPath(FirstInstallRun run)
    {
        var cli = CurrentLink.CliIn(run.Options.BinRoot);
        if (run.Options.Given.NoPath)
            return $@"CLI: {cli}\aghub.exe; the machine Path stays as it was ({run.Request.Commands.Flag("NoPath")}): add {cli} to it by hand to run aghub by name";
        return new MachinePath(machine.Registry).Add(cli) is { } problem
            ? $"warning: the machine Path is not changed ({problem}): add {cli} to it by hand"
            : $@"CLI: {cli}\aghub.exe, on the machine Path: open a new terminal to run aghub";
    }

    private FirstInstallOutcome Installed(FirstInstallRun run)
    {
        var o = run.Options;
        if (DeleteFailure(run.Journal) is { } failure)
            run.Lines.Add($"warning: the journal {run.Journal.Path} could not be deleted ({failure}); the install stands - the next run removes it");
        // best effort: a version in use stays for a later run
        run.Lines.AddRange(new BinRetention(machine).AfterFirstInstall(o.BinRoot, o.Version, run.Stage));
        run.Lines.Add(CliOnPath(run));
        run.Lines.Add(
            $"installed: service {Plan.RegisteredService.Name} {o.Version}, pipe {Settings.HubLines.PipeName}, data {o.DataDir}, queue {o.QueueDir}, backups {o.BackupDir}; every feature switch off");
        run.Lines.Add($@"account: .\{o.Account}");
        run.Lines.Add($"sid: {run.AccountSid}");
        return new FirstInstallOutcome(run.Lines, 0);
    }
}
