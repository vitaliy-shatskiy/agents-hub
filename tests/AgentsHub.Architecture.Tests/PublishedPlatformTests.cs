using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace AgentsHub.Architecture.Tests;

/// <summary>
///     What a publish takes from <c>runtimes\</c> (<c>Directory.Build.targets</c>), asked of MSBuild without publishing, in the
///     configuration these tests were built in.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PublishedPlatformTests
{
    private static readonly string Configuration =
        typeof(PublishedPlatformTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration; // the SDK writes it

    [Theory]
    [InlineData(@"src\AgentsHub.Core\AgentsHub.Core.csproj", @"runtimes\win\lib\net11.0\System.ServiceProcess.ServiceController.dll")]
    [InlineData(@"src\Workers\AgentsHub.Worker.Indexer\AgentsHub.Worker.Indexer.csproj", @"runtimes\win-x64\native\onnxruntime.dll")]
    public async Task Publish_Runtimes_WindowsX64OnlyNoImportLibraries(string project, string needed)
    {
        var published = await PublishedAsync(project);

        Assert.Contains(needed, published, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(published, f => f.EndsWith(".lib", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(published.Where(f => f.StartsWith(@"runtimes\", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Split('\\')[1]).Distinct(StringComparer.OrdinalIgnoreCase).Except(["win", "win-x64"], StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The files a publish would copy, relative to its output.</summary>
    private static async Task<IReadOnlyList<string>> PublishedAsync(string project)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = RepoRoot.Find(), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            // no node outlives the call: it would hold the pipes open
            ArgumentList =
            {
                "msbuild", project, "-t:ComputeResolvedFilesToPublishList", "-p:NoBuild=true", $"-p:Configuration={Configuration}",
                "-nodeReuse:false", "-getItem:ResolvedFileToPublish",
            },
        };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TestTimeouts.Hang);
        var run = await Process.RunAndCaptureTextAsync(start, limit.Token);
        Assert.True(run.ExitStatus.ExitCode == 0, run.StandardOutput + run.StandardError);
        using var json = JsonDocument.Parse(run.StandardOutput);
        return
        [
            .. json.RootElement.GetProperty("Items").GetProperty("ResolvedFileToPublish").EnumerateArray()
                .Select(i => i.GetProperty("RelativePath").GetString()!.Replace('/', '\\')), // every publish item has one
        ];
    }
}
