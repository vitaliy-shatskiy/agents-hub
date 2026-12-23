using System.CommandLine;
using System.Numerics;

namespace AgentsHub.Cli.Tests;

/// <summary>A numeric option refuses what is no number of its range: a message and exit 2, never a stack trace.</summary>
public sealed class NumericOptionTests
{
    private const string Usage = "usage: aghub <verb> [options]; aghub <verb> --help lists them";

    /// <summary>Every option with a range: its command line, name and maximum (the minimum is 1).</summary>
    private static readonly (string Command, string Option, int Max)[] Ranged =
    [
        ("list", "--limit", 200), ("find x", "--limit", 50), ("history DM-1", "--limit", 100),
        ("fact list", "--limit", 200), ("graph show fact:F-1", "--limit", 200), ("graph show fact:F-1", "--hops", 3),
        ("atlas runs skill:brew", "--limit", 200), ("atlas view landscape", "--limit", 2000),
        ("site signin-link", "--minutes", 480),
    ];

    public static TheoryData<string, string, string> NoInt
    {
        get
        {
            var rows = new TheoryData<string, string, string>();
            foreach (var (command, option, _) in Ranged)
                foreach (var value in (string[])["abc", "1.5", "", "99999999999"])
                    rows.Add(command, option, value);
            return rows;
        }
    }

    public static TheoryData<string, string, int, int> OutOfRange
    {
        get
        {
            var rows = new TheoryData<string, string, int, int>();
            foreach (var (command, option, max) in Ranged)
                foreach (var value in (int[])[-1, 0, max + 1])
                    rows.Add(command, option, max, value);
            return rows;
        }
    }

    public static TheoryData<string, string> EveryNumericOption
    {
        get
        {
            var tree = Aghub.Tree(new CliHost(TextWriter.Null, TextWriter.Null, _ => null, FakeHub.Repo, () => new FakeHub()));
            var rows = new TheoryData<string, string>();
            foreach (var (path, option) in Options(tree, "").Where(o => IsNumber(o.Option.ValueType)))
                rows.Add(path, option.Name);
            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(NoInt))]
    public async Task RangedOption_NoInt_ParsersMessageExit2(string command, string option, string value)
    {
        Assert.Equal($"error: Cannot parse argument '{value}' for option '{option}' as expected type 'System.Int32'.\n{Usage}\n",
            await RefusedAsync([.. command.Split(' '), option, value]));
    }

    [Theory]
    [MemberData(nameof(OutOfRange))]
    public async Task RangedOption_OutOfRange_RangeMessageExit2(string command, string option, int max, int value)
    {
        Assert.Equal($"error: {option} must be 1 to {max}, not {value}\n{Usage}\n",
            await RefusedAsync([.. command.Split(' '), option, $"{value}"]));
    }

    /// <summary>Walks the command tree, so an option added later is in it.</summary>
    [Theory]
    [MemberData(nameof(EveryNumericOption))]
    public async Task NumericOption_Word_RefusedByName(string path, string option)
    {
        Assert.Contains($"Cannot parse argument 'abc' for option '{option}'",
            await RefusedAsync([.. path.Split(' ', StringSplitOptions.RemoveEmptyEntries), option, "abc"]), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryNumericOption_HoldsEveryRangedOne()
    {
        var found = EveryNumericOption.Select(r => r.Data).ToList();

        Assert.All(Ranged, r => Assert.Contains(found, f =>
            string.Equals(f.Item2, r.Option, StringComparison.Ordinal) &&
            (r.Command + " ").StartsWith(f.Item1 + " ", StringComparison.Ordinal)));
    }

    /// <summary>The refusal's stderr; nothing was printed or sent.</summary>
    private static async Task<string> RefusedAsync(string[] args)
    {
        var hub = new FakeHub();

        var (exit, output, error) = await hub.RunAsync(args);

        Assert.Equal((2, ""), (exit, output));
        Assert.Empty(hub.Calls);
        return error;
    }

    private static IEnumerable<(string Path, Option Option)> Options(Command command, string path)
    {
        return command.Options.Select(o => (path, o))
            .Concat(command.Subcommands.SelectMany(c => Options(c, path.Length == 0 ? c.Name : $"{path} {c.Name}")));
    }

    private static bool IsNumber(Type type)
    {
        return (Nullable.GetUnderlyingType(type) ?? type).GetInterfaces()
            .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(INumberBase<>));
    }
}
