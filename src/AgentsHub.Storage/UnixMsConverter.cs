using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AgentsHub.Storage;

/// <summary>Stores a UTC instant as INTEGER unix milliseconds.</summary>
public sealed class UnixMsConverter() : ValueConverter<DateTimeOffset, long>(
    v => v.ToUnixTimeMilliseconds(),
    v => DateTimeOffset.FromUnixTimeMilliseconds(v));

public static class HubConventions
{
    /// <summary>The model conventions every hub context applies in <c>ConfigureConventions</c>.</summary>
    public static ModelConfigurationBuilder UseHubConventions(this ModelConfigurationBuilder builder)
    {
        builder.Properties<DateTimeOffset>().HaveConversion<UnixMsConverter>();
        return builder;
    }
}