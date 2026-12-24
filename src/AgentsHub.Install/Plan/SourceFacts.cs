namespace AgentsHub.Install.Plan;

/// <summary>Where a run's build comes from, as found, and what the plan prints about it.</summary>
public abstract record SourceFacts
{
    // closed set: no subtype outside this assembly
    private protected SourceFacts()
    {
    }

    /// <summary>Its directory.</summary>
    public abstract string Root { get; }

    /// <summary>The default version of the install.</summary>
    public abstract string Version { get; }

    /// <summary>After "from".</summary>
    public abstract string Name { get; }

    /// <summary>A first install's line of how the site gets into the version directory.</summary>
    public abstract string FirstSite { get; }

    /// <summary>An upgrade's.</summary>
    public abstract string UpgradeSite { get; }

    /// <summary>What an upgrade cannot build without.</summary>
    public virtual IReadOnlyList<string> Blocked()
    {
        return [];
    }

    /// <summary>Added to an upgrade's "to install" line; <paramref name="installed" /> is the installed version directory's name.</summary>
    public abstract string Note(string installed);
}
