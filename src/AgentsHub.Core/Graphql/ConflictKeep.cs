namespace AgentsHub.Core.Graphql;

/// <summary>A back-flow conflict's choices (D149): keep the file edit, use the database edit, retire the fact again.</summary>
public enum ConflictKeep
{
    File,
    Database,
    RetireAgain
}
