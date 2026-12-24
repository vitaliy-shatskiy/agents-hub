using AgentsHub.Hooks;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Tests.Fakes.Upgrade;

/// <summary>
///     The journal state judged by <see cref="SwapJournal.Read" /> itself, never a second reader: the fake journal and mark
///     are written into a temporary bin directory for it to read.
/// </summary>
internal sealed class JournalStateOnDisk(FakeMachine fake) : IPlanReads, IDisposable
{
    private readonly string _root = Path.Join(Path.GetTempPath(), "aghub-install-tests", Guid.NewGuid().ToString("N"));

    public SwapJournalState SwapJournal(string binDir)
    {
        fake.Log.Read($"journal state {binDir}");
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
        Directory.CreateDirectory(_root);
        var journal = Path.Join(binDir, Hooks.SwapJournal.FileName);
        foreach (var (from, name) in new[] { (journal, Hooks.SwapJournal.FileName), (journal + ".finished", Hooks.SwapJournal.FileName + ".finished") })
        {
            var to = Path.Join(_root, name);
            if (fake.Files.Stat(from) is not { } facts)
                continue;
            if (facts.IsDirectory)
                Directory.CreateDirectory(to);
            else
                File.WriteAllBytes(to, fake.Files.Read(from));
        }

        return Hooks.SwapJournal.Read(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }
}
