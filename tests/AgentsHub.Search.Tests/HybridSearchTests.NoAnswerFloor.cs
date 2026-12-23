namespace AgentsHub.Search.Tests;

public sealed partial class HybridSearchTests
{
    [Fact]
    public async Task NoAnswerFloor_BestBelowAndNoFtsHit_Empty()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Personal, h.Home,
            "Light dog dog dog."); // cosine 0.32 with 'lamp': over the vector floor, under the no-answer floor
        var model = new TopicModel("lamp|light", "dog");
        await h.EmbedAsync(model);
        var page = await h.Search(model).FindAsync(Q("lamp", "HOME"), None);
        Assert.Empty(page.Hits);
        Assert.Equal((0, true), (page.Remaining, page.VectorsUsed));
    }

    [Fact]
    public async Task NoAnswerFloor_BestBelowWithFtsHit_Results()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var task = await h.TaskAsync("HOME", "Fix the lamp switch");
        var fact = await h.FactAsync(h.Personal, h.Home, "Light dog dog dog."); // cosine 0.32
        var model = new TopicModel("lamp|light", "dog");
        await h.EmbedAsync(model);
        var ids = (await h.Search(model).FindAsync(Q("lamp", "HOME"), None)).Hits.Select(x => x.Id);
        Assert.Equal(new[] { task.DisplayId, fact.DisplayId }.Order(StringComparer.Ordinal),
            ids.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task NoAnswerFloor_BestAbove_Results()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var fact = await h.FactAsync(h.Personal, h.Home,
            "Light dog dog."); // cosine 0.45: over the default floor of 0.35
        var low = await h.FactAsync(h.Personal, h.Home, "Light dog dog dog."); // cosine 0.32
        var model = new TopicModel("lamp|light", "dog");
        await h.EmbedAsync(model);
        var page = await h.Search(model).FindAsync(Q("lamp", "HOME"), None);
        Assert.Equal([fact.DisplayId, low.DisplayId],
            page.Hits.Select(x => x.Id), StringComparer.Ordinal);
        var raised = await h.Search(model, options: new HybridSearchOptions(NoAnswerFloor: 0.5))
            .FindAsync(Q("lamp", "HOME"), None);
        Assert.Empty(raised.Hits);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            h.Search(model, options: new HybridSearchOptions(NoAnswerFloor: double.NaN)));
    }

    [Fact]
    public async Task NoAnswerFloor_VectorsUnavailable_Results()
    {
        await using var h = await SearchTestHost.CreateAsync();
        // no full-text match for 'lamp' and, were the vectors up, a cosine of 0.32 under the floor: only the gate could decide the reply
        await h.FactAsync(h.Personal, h.Home, "Light dog dog dog.");
        var model = new TopicModel("lamp|light", "dog");
        await h.EmbedAsync(model);
        var up = await h.Search(model).FindAsync(Q("lamp", "HOME"), None);
        Assert.Equal((0, true), (up.Hits.Count, up.VectorsUsed));
        model.Down = true;
        var page = await h.Search(model)
            .FindAsync(Q("lamp", "HOME"), None);
        Assert.False(page.VectorsUsed);
        Assert.NotNull(page.NoVectorsReason);
        Assert.Empty(page.Hits);
        var task = await h.TaskAsync("HOME", "Fix the lamp switch");
        var withTask = await h.Search(model, options: new HybridSearchOptions(NoAnswerFloor: 1))
            .FindAsync(Q("lamp", "HOME"), None);
        Assert.Equal([task.DisplayId], withTask.Hits.Select(x => x.Id), StringComparer.Ordinal);
    }

    [Fact]
    public async Task NoAnswerFloor_CloseFactOfAnotherOrganisation_DoesNotKeepTheReplyAlive()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Work, h.Acme, "Lamp lamp lamp."); // cosine 1, but not visible from HOME
        await h.FactAsync(h.Personal, h.Home, "Light dog dog dog."); // cosine 0.32: in scope, under the no-answer floor
        var model = new TopicModel("lamp|light", "dog");
        await h.EmbedAsync(model);
        var page = await h.Search(model).FindAsync(Q("lamp", "HOME"), None);
        Assert.Empty(page.Hits);
        Assert.True(page.VectorsUsed);
    }
}
