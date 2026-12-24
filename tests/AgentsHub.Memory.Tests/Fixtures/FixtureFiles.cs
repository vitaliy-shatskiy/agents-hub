using AgentsHub.Memory.Cards;

namespace AgentsHub.Memory.Tests.Fixtures;

public static class FixtureFiles
{
    public static string Directory => Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in System.IO.Directory.GetFiles(Directory, "*.md").Select(Path.GetFileName)
                     .Order(StringComparer.Ordinal))
            data.Add(name!);
        return data;
    }

    public static byte[] Bytes(string name)
    {
        return File.ReadAllBytes(Path.Combine(Directory, name));
    }

    public static CardSource Source(string name)
    {
        return CardParser.TryDecode(name, Bytes(name), out var source)
            ? source!
            : throw new InvalidOperationException($"{name} is not UTF-8");
    }

    public static CardDocument Parse(string name)
    {
        return new CardParser().Parse(Source(name));
    }

    public static CutCard Cut(string name)
    {
        return new FactCutter().Cut(Parse(name));
    }
}