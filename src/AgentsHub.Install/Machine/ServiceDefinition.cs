namespace AgentsHub.Install.Machine;

/// <summary>What a first install registers; the account is a local one (<c>.\name</c>).</summary>
public sealed record ServiceDefinition(string Name, string DisplayName, string Description, string ImagePath, string Account);
