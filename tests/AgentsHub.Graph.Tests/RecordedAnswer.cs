namespace AgentsHub.Graph.Tests;

/// <summary>One answer of git: its standard output, exit code and error output.</summary>
internal sealed record RecordedAnswer(string Output, int Code = 0, string Error = "");
