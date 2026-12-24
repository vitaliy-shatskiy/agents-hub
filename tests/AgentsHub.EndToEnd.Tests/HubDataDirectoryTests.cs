namespace AgentsHub.EndToEnd.Tests;

public class HubDataDirectoryTests
{
    [Fact]
    public async Task Start_DataDirectoryMissing_IsCreated()
    {
        var root = Path.Combine(Path.GetTempPath(), "aghub-tests", $"{Guid.NewGuid():N}");
        var path = Path.Combine(root, "dev", "hub.db");
        try
        {
            await using var hub = await TestHub.StartAsync(dataPath: path, args: TestHub.AllFeatures);

            Assert.True(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
