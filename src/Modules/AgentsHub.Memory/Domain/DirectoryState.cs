namespace AgentsHub.Memory.Domain;

/// <summary>Who holds the truth for a memory directory (D92).</summary>
public enum DirectoryState
{
    /// <summary>The files are hand-edited and the truth; the hub re-reads each changed file.</summary>
    Shadow,

    /// <summary>The database is the truth (D31); the files are generated and edits flow back.</summary>
    Flipped
}