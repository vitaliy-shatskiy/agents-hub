namespace AgentsHub.Install.Grants;

/// <summary>
///     How the grant plan's lines name an install option and the flip grant; an interface so that the grants never depend
///     on the plan.
/// </summary>
public interface IOptionNames
{
    /// <summary>As a message names it: <c>-FlipGrant</c> or <c>aghub install flip-grant</c>.</summary>
    string FlipGrant { get; }

    /// <summary><paramref name="name" /> is PascalCase (<c>GitPath</c>); returns the running verb's spelling.</summary>
    string Flag(string name);
}
