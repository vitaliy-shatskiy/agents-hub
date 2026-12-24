using System.Text;
using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Tests.Fakes.Grants;

namespace AgentsHub.Install.Tests.Fakes.Flip;

/// <summary>
///     A fake machine for the flip tests: entries carry SDDL as Windows renders it. The fake access control propagates
///     nothing, so <see cref="Make" /> and <see cref="Propagate" /> derive inherited entries where Windows would.
/// </summary>
internal sealed class FlipWorld
{
    public const string Account = GrantWorld.Account;
    public const string Owner = GrantWorld.Owner;
    public const string Root = GrantWorld.Root0;

    /// <summary>Before any flip: the account's read grant, the rest inherited from the profile.</summary>
    public const string RootAccess = "D:AI(A;OICI;FR;;;" + Account + ")(A;OICIID;FA;;;SY)(A;OICIID;FA;;;BA)(A;OICIID;FA;;;" + Owner + ")";

    private readonly List<string> _made = [];

    public FlipWorld()
    {
        Put(Root, Owner, RootAccess, true);
        // the install lock records this process and its start
        Fake.Processes.Add(new ProcessFacts(Fake.Processes.Self.Id, FakeMachine.Start, Fake.Processes.Self.ImagePath));
    }

    public GrantWorld Grants { get; } = new();

    public FakeMachine Fake => Grants.Fake;

    public FlipSetup Setup => new(Grants.Guard, GrantWorld.DataDir, Account, [Account]);

    public List<string> Asked { get; } = [];

    public static IReadOnlyList<MemoryRoot> Roots => [new MemoryRoot(0, Root, "personal", null), new MemoryRoot(1, GrantWorld.Root1, "work-org", null)];

    public IReadOnlyList<string> Writes => Fake.Log.Writes;

    /// <summary>Arranges without a recorded call.</summary>
    public void Put(string path, string owner, string access, bool isDirectory)
    {
        if (isDirectory)
            Fake.Files.AddDirectory(path);
        else
            Fake.Files.AddFile(path, [1]);
        Fake.AccessControl.Set(path, new SecurityFacts(owner, access.StartsWith("D:P", StringComparison.Ordinal), [], $"O:{owner}{access}"));
        if (!_made.Contains(path, StringComparer.OrdinalIgnoreCase))
            _made.Add(path);
    }

    /// <summary>Made under its parent, it gets the parent's inheritable entries.</summary>
    public void Make(string path, bool isDirectory = false, string owner = Owner, string own = "")
    {
        Put(path, owner, "D:AI" + own + Inherited(Access(Path.GetDirectoryName(path)!), isDirectory), isDirectory); // a made entry has a parent
    }

    /// <summary>Every unprotected entry made under <paramref name="directory" /> inherits again, top down.</summary>
    public void Propagate(string directory)
    {
        foreach (var path in _made.Where(p => p.StartsWith(directory + "\\", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(p => p.Count(c => c == '\\')).ToList())
        {
            var access = Access(path);
            if (access.StartsWith("D:P", StringComparison.Ordinal))
                continue;
            var own = string.Concat(Aces(access).Where(a => !Flags(a).Contains("ID", StringComparison.Ordinal)));
            var isDirectory = Fake.Files.Stat(path) is { IsDirectory: true };
            Put(path, OwnerOf(path), "D:AI" + own + Inherited(Access(Path.GetDirectoryName(path)!), isDirectory), isDirectory); // below a directory: has a parent
        }
    }

    /// <summary>The owner protects the entry: inherited entries become its own.</summary>
    public void Protect(string path)
    {
        var own = string.Concat(Aces(Access(path)).Select(a =>
        {
            var parts = a[1..^1].Split(';');
            parts[1] = parts[1].Replace("ID", "", StringComparison.Ordinal);
            return "(" + string.Join(';', parts) + ")";
        }));
        Put(path, OwnerOf(path), "D:PAI" + own, Fake.Files.Stat(path) is { IsDirectory: true });
    }

    public string Access(string path)
    {
        var sddl = Fake.AccessControl.Read(path)!.Sddl; // every arranged entry has a descriptor
        return sddl[sddl.IndexOf("D:", StringComparison.Ordinal)..];
    }

    public string OwnerOf(string path)
    {
        return Fake.AccessControl.Read(path)!.Owner; // every arranged entry has a descriptor
    }

    /// <summary>The hub's answer to <c>aghub memory flipped</c>: this exit for every directory.</summary>
    public FlipAsk Ask(int exit)
    {
        return (directory, _) =>
        {
            Asked.Add(directory);
            return Task.FromResult(new ProcessResult(exit, "", exit == 0 ? "" : "said no", false));
        };
    }

    public static IEnumerable<string> Aces(string access)
    {
        var at = access.IndexOf('(', StringComparison.Ordinal);
        while (at >= 0)
        {
            var close = access.IndexOf(')', at);
            yield return access[at..(close + 1)];
            at = access.IndexOf('(', close);
        }
    }

    private static string Flags(string ace)
    {
        return ace.Split(';')[1];
    }

    /// <summary>A file gets what files inherit, a directory what directories do.</summary>
    private static string Inherited(string parent, bool isDirectory)
    {
        var text = new StringBuilder();
        foreach (var ace in Aces(parent))
        {
            var parts = ace[1..^1].Split(';');
            if (ChildFlags(parts[1], isDirectory) is { } child)
                text.Append('(').Append(parts[0]).Append(';').Append(child).Append(';').Append(parts[2]).Append(";;;").Append(parts[5]).Append(')');
        }

        return text.ToString();
    }

    private static string? ChildFlags(string flags, bool isDirectory)
    {
        var oi = flags.Contains("OI", StringComparison.Ordinal);
        var ci = flags.Contains("CI", StringComparison.Ordinal);
        var np = flags.Contains("NP", StringComparison.Ordinal);
        if (!isDirectory)
            return oi ? "ID" : null;
        if (ci && np)
            return "ID";
        if (ci)
            return (oi ? "OI" : "") + "CIID";
        return oi && !np ? "OIIOID" : null;
    }
}
