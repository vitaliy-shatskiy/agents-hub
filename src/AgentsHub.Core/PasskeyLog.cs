namespace AgentsHub.Core;

internal static partial class PasskeyLog
{
    [LoggerMessage(Level = LogLevel.Error,
        Message = "the passkey attestation failed with a server fault: nothing was added")]
    public static partial void AttestationFault(ILogger logger, Exception exception);
}
