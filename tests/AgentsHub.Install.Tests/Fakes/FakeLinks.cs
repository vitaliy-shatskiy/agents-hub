using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>
///     Reparse points apart from <see cref="FakeFiles" />: a test that needs the directory entry too arranges both.
/// </summary>
internal sealed class FakeLinks(CallLog log) : ILinks
{
    private readonly Dictionary<string, string?> _finalPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LinkFacts> _links = new(StringComparer.OrdinalIgnoreCase);

    public LinkFacts? Read(string path)
    {
        log.Read($"link read {path}");
        return _links.GetValueOrDefault(path);
    }

    public string? FinalPath(string path)
    {
        log.Read($"link final-path {path}");
        return _finalPaths.TryGetValue(path, out var final) ? final : path;
    }

    public void CreateJunction(string link, string target)
    {
        log.Write($"link create-junction {link} {target}");
        if (!_links.TryAdd(link, new LinkFacts(link, LinkKind.Junction, target)))
            throw new IOException($"{link} exists");
    }

    public void ReplaceJunction(string replacement, string link)
    {
        log.Write($"link replace {replacement} {link}");
        var made = Get(replacement);
        _links.Remove(replacement);
        _links[link] = made with { Path = link };
    }

    public void Delete(string link)
    {
        log.Write($"link delete {link}");
        Get(link);
        _links.Remove(link);
    }

    /// <summary>Arranges without a recorded call.</summary>
    public void Set(LinkFacts link)
    {
        _links[link.Path] = link;
    }

    /// <summary>Arranges what the entry resolves to; null = unreadable.</summary>
    public void SetFinalPath(string path, string? final)
    {
        _finalPaths[path] = final;
    }

    private LinkFacts Get(string path)
    {
        return _links.TryGetValue(path, out var link) ? link : throw new FileNotFoundException("no such link", path);
    }
}
