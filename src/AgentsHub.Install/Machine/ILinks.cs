namespace AgentsHub.Install.Machine;

/// <summary>Reparse points, among them the <c>bin\current</c> junction. A target is never read or written through a link.</summary>
public interface ILinks
{
    /// <summary>Null when the entry is no reparse point or does not exist.</summary>
    LinkFacts? Read(string path);

    /// <summary>Resolves subst drives, short names and links on the way; null when unreadable.</summary>
    string? FinalPath(string path);

    void CreateJunction(string link, string target);

    /// <summary>Renames over <paramref name="link" /> in one step (replace if it exists, POSIX semantics).</summary>
    void ReplaceJunction(string replacement, string link);

    /// <summary>The target stays.</summary>
    void Delete(string link);
}
