using System.Diagnostics.CodeAnalysis;
using AgentsHub.Core;
using static AgentsHub.EndToEnd.Tests.GraphqlDirectoryKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The switch screen: import, switch and switch back need a fresh passkey for that action on that directory in this
///     session, used once.
/// </summary>
public sealed class GraphqlDirectoryTests
{
    [Fact]
    public async Task Directories_ListRootsAndStates_PersonalFirst()
    {
        await using var h = await StartAsync(extra: new ExtraRoot("notimp", MemoryHub.PersonalOrg, Import: false));

        var rows = await RowsAsync(h);

        Assert.Equal(4, rows.Count);
        Assert.Equal("NOT_IMPORTED", State(await RowAsync(h, "notimp")));
        // the memory rescan reads every configured root: the switch's gate needs one, and it imports the root
        await RescanAsync(h);
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
        Assert.True((await RowAsync(h, "personal2"))["noProject"]!.GetValue<bool>());
        Assert.Equal(1, (await RowAsync(h, "personal"))["facts"]!.GetValue<int>());
        Assert.True(rows[^1]!["work"]!.GetValue<bool>());
        Assert.All(rows.Take(3), r => Assert.False(r!["work"]!.GetValue<bool>()));
        var personal = await RowAsync(h, "personal");
        Assert.Equal(("switch-directory", Key(personal)),
            (personal["switchStepUp"]!["action"]!.GetValue<string>(),
                personal["switchStepUp"]!["subject"]!.GetValue<string>()));

        NoErrors(await SwitchAsync(h, personal, await SwitchGrantAsync(h, personal)));
        Assert.Equal("SWITCHED", State(await RowAsync(h, "personal")));
    }

    [Fact]
    public async Task Switch_WithoutGrant_Refused()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");

        var body = await SwitchAsync(h, row, "x");

        Assert.Equal(OwnerRule.StepUpRequired, Code(body));
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
    }

    [Fact]
    public async Task Switch_GrantForOtherDirectory_Refused()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var other = await SwitchGrantAsync(h, await RowAsync(h, "personal2"));

        Assert.Equal(OwnerRule.StepUpRequired, Code(await SwitchAsync(h, await RowAsync(h, "personal"), other)));
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
        // the grant was not spent on the wrong directory: it still switches its own
        NoErrors(await SwitchAsync(h, await RowAsync(h, "personal2"), other));
    }

    [Fact]
    public async Task Switch_GrantForSwitchBack_Refused()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        var back = await h.StepUpAsync(OwnerActions.SwitchBackDirectory, Key(row));

        Assert.Equal(OwnerRule.StepUpRequired, Code(await SwitchAsync(h, row, back)));
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
    }

    [Fact]
    public async Task Switch_GrantFromOtherSession_Refused()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        using var second = await SiteSession.SignInAsync(h.Hub);
        var row = await RowAsync(h, "personal");
        var grant = await SwitchGrantAsync(h, row);

        Assert.Equal(OwnerRule.StepUpRequired, Code(await SwitchAsync(h, row, grant, second)));
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
        NoErrors(await SwitchAsync(h, row, grant));
    }

    [Fact]
    public async Task Switch_GrantReused_Refused()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        var first = await SwitchGrantAsync(h, row);
        NoErrors(await SwitchAsync(h, row, first));
        NoErrors(await h.QueryAsync(SwitchBack,
            new { id = Id(row), g = await h.StepUpAsync(OwnerActions.SwitchBackDirectory, Key(row)) }));
        await RescanAsync(h);

        Assert.Equal(OwnerRule.StepUpRequired, Code(await SwitchAsync(h, row, first)));
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
    }

    [Fact]
    [SuppressMessage("Globalization", "CA1308",
        Justification = "the root's lower-case spelling is the alias under test")]
    public async Task Switch_PathAlias_SameKey()
    {
        await using var h = await StartAsync(extra: new ExtraRoot("alias", MemoryHub.PersonalOrg,
            Configured: folder => folder.ToUpperInvariant() + Path.DirectorySeparatorChar));
        await RescanAsync(h);
        var lower = h.Root("alias").ToLowerInvariant();

        var row = (await RowsAsync(h)).Single(r => Key(r!) == MemoryActions.DirectoryKey(lower))!;

        Assert.Equal(MemoryActions.DirectoryKey(h.ConfiguredPath(new ExtraRoot("alias", MemoryHub.PersonalOrg,
            Configured: folder => folder.ToUpperInvariant() + Path.DirectorySeparatorChar))), Key(row));
        Assert.Equal(IdOver(Id(row), MemoryActions.DirectoryKey(lower)), Id(row));
        Assert.Equal("SHADOW", State(row));
        var body = await SwitchAsync(h, row,
            await h.StepUpAsync(OwnerActions.SwitchDirectory, MemoryActions.DirectoryKey(lower)));
        NoErrors(body);
        Assert.Equal("SWITCHED", body!["data"]!["switchDirectory"]!["state"]!.GetValue<string>());
    }
}
