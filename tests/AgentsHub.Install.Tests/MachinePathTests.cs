using AgentsHub.Install.Machine;
using AgentsHub.Install.PathEntry;
using AgentsHub.Install.Tests.Fakes;

namespace AgentsHub.Install.Tests;

/// <summary>One entry of the machine Path added at the end and removed, the rest of the value as it was.</summary>
public sealed class MachinePathTests
{
    private const string Entry = @"C:\ProgramData\AgentsHub\bin\current\cli";
    private const string Read = $"registry read {MachineEnvironment.Key} Path";

    private readonly FakeMachine _fake = new();

    private MachinePath MachinePath => new(_fake.Registry);

    /// <summary>Add puts the entry at the end once, Remove takes it out, however it is spelled; every other entry stays as it is written.</summary>
    [Theory]
    [InlineData("Add", @"C:\a;%SystemRoot%\b", @"C:\a;%SystemRoot%\b;" + Entry)]
    [InlineData("Add", @"C:\a;", @"C:\a;" + Entry)]
    [InlineData("Add", @"C:\a;;C:\b", @"C:\a;;C:\b;" + Entry)]
    [InlineData("Add", "", Entry)]
    [InlineData("Add", "C:\\a;\"C:\\x;y\"", "C:\\a;\"C:\\x;y\";" + Entry)]
    [InlineData("Add", @"C:\a;c:\programdata\AGENTSHUB\bin\current\cli\;C:\b", @"C:\a;C:\b;" + Entry)]
    [InlineData("Add", Entry + ";" + Entry, Entry)]
    [InlineData("Add", @"C:\a;" + Entry + @"\sub", @"C:\a;" + Entry + @"\sub;" + Entry)]
    [InlineData("Add", @"%ProgramData%\AgentsHub\bin\current\cli;C:\a", @"C:\a;" + Entry)]
    [InlineData("Remove", @"C:\a;" + Entry, @"C:\a")]
    [InlineData("Remove", @"C:\a;" + Entry + @";%SystemRoot%\b;", @"C:\a;%SystemRoot%\b;")]
    [InlineData("Remove", @"c:\programdata\agentshub\BIN\current\cli\;C:\a;;C:\b", @"C:\a;;C:\b")]
    [InlineData("Remove", Entry, "")]
    [InlineData("Remove", @"C:\x\..\a;%programdata%\AgentsHub\bin\current\cli;%SystemRoot%/b", @"C:\x\..\a;%SystemRoot%/b")]
    [InlineData("Remove", @"C:\a;C:\ProgramData\x\..\AgentsHub\bin\.\current\cli", @"C:\a")]
    [InlineData("Remove", @"C:\a;C:/ProgramData/AgentsHub//bin/current/cli/", @"C:\a")]
    [InlineData("Remove", "C:\\a; \"%ProgramData%\\AgentsHub\"\\bin\\current\\cli\\ ", @"C:\a")]
    public void Change_OnlyThatEntry_RestUnchanged(string verb, string before, string after)
    {
        Set(before);

        Assert.Null(Change(verb));

        Assert.Equal(new RegistryText(RegistryTextKind.Expandable, after), Value());
        Assert.Equal("registry announce-environment", _fake.Log.Writes[^1]);
    }

    [Theory]
    [InlineData("Add", @"C:\a;" + Entry)]
    [InlineData("Add", @"C:\a;c:\programdata\AgentsHub\bin\current\cli\;")]
    [InlineData("Add", "\"" + Entry + "\"")]
    [InlineData("Add", @"%ProgramData%\AgentsHub\bin\current\cli")]
    [InlineData("Remove", "")]
    [InlineData("Remove", @"C:\a;" + Entry + @"\sub;C:\ProgramData\AgentsHub\bin\current;")]
    [InlineData("Remove", @"%Unknown%\AgentsHub\bin\current\cli;ProgramData\AgentsHub\bin\current\cli;C:ProgramData\AgentsHub\bin\current\cli")]
    [InlineData("Remove", "C:\\ProgramData\\AgentsHub\\bin\\current\\cli\0")]
    public void Change_NothingToDo_NothingWritten(string verb, string before)
    {
        Set(before);

        Assert.Null(Change(verb));

        Assert.Empty(_fake.Log.Writes);
    }

    [Fact]
    public void Add_PlainText_StaysPlain()
    {
        _fake.Registry.Set(MachineEnvironment.Key, "Path", @"C:\a");

        Assert.Null(MachinePath.Add(Entry));

        Assert.Equal(new RegistryText(RegistryTextKind.Plain, @"C:\a;" + Entry), Value());
    }

    [Fact]
    public void Add_MissingValue_BecomesExpandable()
    {
        Assert.Null(MachinePath.Add(Entry));

        Assert.Equal(new RegistryText(RegistryTextKind.Expandable, Entry), Value());
    }

    /// <summary>Windows expands no variable of a REG_SZ value, so such an entry names no directory.</summary>
    [Fact]
    public void Add_PlainTextWithAVariable_NotTakenForTheEntry()
    {
        const string before = @"%ProgramData%\AgentsHub\bin\current\cli";
        _fake.Registry.Set(MachineEnvironment.Key, "Path", before);

        Assert.Null(MachinePath.Add(Entry));

        Assert.Equal(new RegistryText(RegistryTextKind.Plain, $"{before};{Entry}"), Value());
    }

    [Fact]
    public void Add_DirectoryWithASemicolon_RefusedNothingWritten()
    {
        Set(@"C:\a");

        Assert.Contains("semicolon", MachinePath.Add(@"D:\a;b\bin\current\cli"), StringComparison.Ordinal);

        Assert.Empty(_fake.Log.Writes);
    }

    [Fact]
    public void AnotherKindOrUnreadable_AProblem_NothingWritten()
    {
        _fake.Registry.Set(MachineEnvironment.Key, "Path", new[] { @"C:\a", Entry });
        Assert.NotNull(MachinePath.Add(Entry));
        Assert.NotNull(MachinePath.Remove(Entry));
        Assert.NotNull(MachinePath.Find(Entry).Problem);

        _fake.Log.Fail(Read);
        Assert.Contains("injected failure", MachinePath.Add(Entry), StringComparison.Ordinal);
        Assert.Contains("injected failure", MachinePath.Remove(Entry), StringComparison.Ordinal);
        Assert.Contains("injected failure", MachinePath.Find(Entry).Problem, StringComparison.Ordinal);
        Assert.Empty(_fake.Log.Writes);
    }

    private string? Change(string verb)
    {
        return string.Equals(verb, "Add", StringComparison.Ordinal) ? MachinePath.Add(Entry) : MachinePath.Remove(Entry);
    }

    private void Set(string text)
    {
        _fake.Registry.Set(MachineEnvironment.Key, "Path", new RegistryText(RegistryTextKind.Expandable, text));
    }

    private RegistryText Value()
    {
        return _fake.Registry.ReadText(MachineEnvironment.Key, "Path");
    }
}
