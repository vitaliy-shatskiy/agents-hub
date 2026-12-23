using System.CommandLine;
using System.Globalization;

namespace AgentsHub.Cli.Verbs;

/// <summary>The range check of a numeric option.</summary>
internal static class OptionRange
{
    /// <summary>
    ///     A number from 1 to <paramref name="max" />. A token that is no int is left to the parser's own message, which comes
    ///     after the validators; reading the value here (<c>GetValueOrDefault</c>) would throw on it.
    /// </summary>
    public static Option<int> UpTo(this Option<int> option, int max)
    {
        option.Validators.Add(r =>
        {
            // the parser's own conversion; no token: the default
            if (r.Tokens is [{ Value: var token }] && int.TryParse(token, CultureInfo.CurrentCulture, out var n) && (n < 1 || n > max))
                r.AddError(string.Create(CultureInfo.InvariantCulture, $"{option.Name} must be 1 to {max}, not {n}"));
        });
        return option;
    }
}
