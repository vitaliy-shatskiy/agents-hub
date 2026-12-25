namespace AgentsHub.Storage.Tests;

public sealed class DbTemplatesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aghub-templates-").FullName;

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    // the seam: the template is a SQLite file, copied by the file system
    [Fact]
    [Trait("Category", "Integration")]
    public async Task CopyTo_CallersAtOnce_OneBuild_EachItsOwnCopy()
    {
        var builds = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var key = new object();
        var copies = Enumerable.Range(0, 8).Select(i => Path.Combine(_dir, $"{i}.db")).ToList();

        var calls = copies.Select(path => DbTemplates.CopyToAsync(path, key, _ =>
        {
            Interlocked.Increment(ref builds);
            return gate.Task;
        })).ToList();
        gate.SetResult();
        await Task.WhenAll(calls);

        Assert.Equal(1, builds);
        Assert.All(copies, path => Assert.True(File.Exists(path), path));
    }

    // the seam's failure: a build that failed is not kept for the callers after it
    [Fact]
    [Trait("Category", "Integration")]
    public async Task CopyTo_BuildFailed_TheNextCallBuildsAgain()
    {
        var key = new object();
        var path = Path.Combine(_dir, "a.db");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DbTemplates.CopyToAsync(path, key, _ => throw new InvalidOperationException("no migration")));
        await DbTemplates.CopyToAsync(path, key, _ => Task.CompletedTask);

        Assert.True(File.Exists(path));
    }
}
