namespace AgentsHub.Cli.Tests;

/// <summary>These tests run alone: a verb's budget is wall-clock from the exe's entry, and the pipe hub answering it lives in this test process.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HookExeRunsAlone : ICollectionFixture<HookExeFirstStart>
{
    public const string Name = "aghub-hook.exe";
}