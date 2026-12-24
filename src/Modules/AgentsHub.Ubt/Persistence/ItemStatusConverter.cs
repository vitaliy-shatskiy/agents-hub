using System.Collections.Frozen;
using System.Text.Json;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AgentsHub.Ubt.Persistence;

/// <summary>Stores <see cref="ItemStatus" /> as snake_case text: <c>open</c>, <c>in_progress</c>, ...</summary>
public sealed class ItemStatusConverter() : ValueConverter<ItemStatus, string>(v => ToText(v), v => FromText(v))
{
    private static readonly FrozenDictionary<ItemStatus, string> Texts =
        Enum.GetValues<ItemStatus>()
            .ToFrozenDictionary(s => s, s => JsonNamingPolicy.SnakeCaseLower.ConvertName(s.ToString()));

    private static readonly FrozenDictionary<string, ItemStatus> Statuses =
        Texts.ToFrozenDictionary(x => x.Value, x => x.Key, StringComparer.Ordinal);

    public static IReadOnlyList<string> AllTexts { get; } = [.. Enum.GetValues<ItemStatus>().Select(s => Texts[s])];

    public static string ToText(ItemStatus status)
    {
        return Texts[status];
    }

    public static ItemStatus FromText(string text)
    {
        return Statuses.TryGetValue(text, out var s)
            ? s
            : throw new InvalidOperationException($"unknown stored status '{text}'");
    }
}