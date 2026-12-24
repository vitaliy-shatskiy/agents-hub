using System.Globalization;
using AgentsHub.Storage;

namespace AgentsHub.Memory;

/// <summary>A fact reference such as <c>F-311</c>.</summary>
public readonly record struct FactRef(long Id)
{
    public override string ToString()
    {
        return $"F-{Id.ToString(CultureInfo.InvariantCulture)}";
    }

    public static bool TryParse(string? s, out FactRef fact)
    {
        fact = default;
        if (s is null || s.Length <= 2 || !s.StartsWith("F-", StringComparison.Ordinal)
            || !long.TryParse(s.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return false;
        fact = new FactRef(id);
        return true;
    }

    /// <exception cref="RefusedException">Not <c>F-</c> followed by a positive number.</exception>
    public static FactRef Parse(string s)
    {
        return s.Length > 2 && s.StartsWith("F-", StringComparison.Ordinal)
                            && long.TryParse(s.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture,
                                out var id) && id > 0
            ? new FactRef(id)
            : throw new RefusedException($"'{s}' is not a fact id (F-<number>)");
    }
}