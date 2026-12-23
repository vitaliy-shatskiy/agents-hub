using AgentsHub.Search.Embeddings;

namespace AgentsHub.Core.Embedding;

/// <summary>
///     A prompt's <c>Push</c> and a session registration warm the worker up, so the next <c>find</c> gets vectors within
///     <see cref="EmbeddingConfig.QueryTimeout" />. The rpc never waits or fails on it. While the eco signal pauses (D97)
///     nothing happens, and the activity does not count against the idle stop.
/// </summary>
public sealed class EmbeddingPrewarm(WorkerActivator activator, IEcoSignal eco)
{
    public void OwnerActive()
    {
        if (eco.Paused)
            return;
        activator.Prewarm();
    }
}