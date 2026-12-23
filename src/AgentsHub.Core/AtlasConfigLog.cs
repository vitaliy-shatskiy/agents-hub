namespace AgentsHub.Core;

/// <summary>
///     A class of its own: declared inside the record, the logging source generator left the partial method
///     unimplemented (S3251) and C# silently dropped the calls.
/// </summary>
internal static partial class AtlasConfigLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "no Atlas sources from {File}: the Indexer runs without the Atlas's parsers")]
    public static partial void NoSources(ILogger logger, string file, Exception exception);
}
