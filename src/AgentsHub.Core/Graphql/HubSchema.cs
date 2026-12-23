using System.Text.Json;
using HotChocolate.Execution;
using HotChocolate.Execution.Configuration;
using HotChocolate.Language;
using HotChocolate.PersistedOperations;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The site's GraphQL schema (D111): queries and mutations over the modules' public services, Relay global object
///     identification,
///     persisted operations from the map the relay compiler writes (<c>{ "&lt;sha256&gt;": "&lt;text&gt;" }</c>), and text
///     queries only where
///     <c>Site:PersistedOnly</c> is false (unset: the Development environment).
/// </summary>
public static class HubSchema
{
    /// <param name="persistedOnly">Only a persisted operation's id runs; otherwise text queries too.</param>
    /// <param name="persistedMap">The persisted-operation map; a missing file holds no operation.</param>
    public static IRequestExecutorBuilder AddHubGraphql(this IServiceCollection services, bool persistedOnly,
        string persistedMap)
    {
        return services.AddGraphQLServer()
            .AddQueryType<HubQuery>()
            .AddMutationType<Mutation>()
            .AddSubscriptionType<ChangeSubscription>()
            .AddInMemorySubscriptions()
            .AddOneAtATimeReceiver()
            .AddSocketSessionInterceptor<SubscriptionsOnly>()
            .AddHttpRequestInterceptor<SingleResultOnly>()
            .AddType<ProjectNode>()
            .AddPasskeyTypes()
            .AddTaskListTypes()
            .AddTaskCardTypes()
            .AddTaskLiveTypes()
            .AddTaskMutationTypes()
            .AddProjectMutationTypes()
            .AddMemoryTypes()
            .AddFactMutationTypes()
            .AddDirectoryTypes()
            .AddGraphTypes()
            .AddAtlasTypes()
            .AddAgentUsageTypes()
            .AddUndoTypes()
            .AddGlobalObjectIdentification()
            .AddErrorFilter<ErrorFilter>()
            .AddSha256DocumentHashProvider(HashFormat.Hex)
            .ConfigureSchemaServices(s =>
                s.AddSingleton<IOperationDocumentStorage>(new MapDocumentStorage(persistedMap)))
            .UsePersistedOperationPipeline()
            .AddReadOnlyGate()
            .ModifyRequestOptions(o =>
            {
                o.PersistedOperations.OnlyAllowPersistedDocuments = persistedOnly;
                o.IncludeExceptionDetails = false;
            });
    }

    /// <summary>
    ///     Writes the schema's SDL to <paramref name="path" />: <c>AgentsHub.Core schema export --output &lt;file&gt;</c> (the
    ///     web build
    ///     compiles against the committed export).
    /// </summary>
    public static async Task ExportAsync(string path, CancellationToken ct)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHubGraphql(true, "");
        await using var provider = services.BuildServiceProvider();
        var executor = await provider.GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync(cancellationToken: ct).ConfigureAwait(false);
        // LF on every platform: the file is committed with eol=lf and compared byte for byte
        await File.WriteAllTextAsync(Path.GetFullPath(path), executor.Schema.ToString().ReplaceLineEndings("\n"), ct)
            .ConfigureAwait(false);
    }

    private sealed class MapDocumentStorage(string path) : IOperationDocumentStorage
    {
        private readonly Lazy<IReadOnlyDictionary<string, string>> _map = new(() => File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? []
            : new Dictionary<string, string>());

        public ValueTask<IOperationDocument?> TryReadAsync(OperationDocumentId documentId,
            CancellationToken cancellationToken)
        {
            return ValueTask.FromResult<IOperationDocument?>(
                _map.Value.TryGetValue(documentId.Value, out var text) ? new OperationDocumentSourceText(text) : null);
        }

        public ValueTask SaveAsync(OperationDocumentId documentId, IOperationDocument document,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException("persisted operations come from the build only");
        }
    }
}