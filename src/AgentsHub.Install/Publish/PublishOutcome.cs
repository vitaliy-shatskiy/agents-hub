namespace AgentsHub.Install.Publish;

/// <summary>A publish's end: <see cref="Published" />, or <see cref="PublishRefused" /> with the stage removed.</summary>
public abstract record PublishOutcome
{
    // closed set: no subtype outside this assembly
    private protected PublishOutcome()
    {
    }
}
