using AgentsHub.Cli.Import;

namespace AgentsHub.Cli.Tests;

public class OpenThreadsReaderTests
{
    private static readonly string
        Sample = Path.Combine(AppContext.BaseDirectory, "Fixtures", "open-threads-sample.md");

    [Fact]
    public void StillOpen_BoldParagraphsOnly_UpToTheNextSection()
    {
        var threads = OpenThreadsReader.Read(Sample);

        Assert.Equal(
        [
            new OpenThread("First thread title.", "**First thread title.** The body continues\non a second line."),
            new OpenThread("Second thread spanning two lines.",
                "**Second thread\nspanning two lines.** Body of the second thread.")
        ], threads);
    }

    [Fact]
    public void OtherSection_IsReadByName()
    {
        Assert.Equal(["Closed thread."], OpenThreadsReader.Read(Sample, "Closed").Select(t => t.Title));
    }

    [Fact]
    public void MissingSection_Fails()
    {
        Assert.Contains("## Nowhere",
            Assert.Throws<InvalidDataException>(() => OpenThreadsReader.Read(Sample, "Nowhere")).Message);
    }
}