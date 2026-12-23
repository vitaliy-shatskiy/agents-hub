namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
///     The declared inputs the code does not let a parser derive; a parser without its input reads nothing.
/// </summary>
/// <param name="Repos">The repositories the ProjectCatalog lists.</param>
/// <param name="TestsDirs">Repository-relative folders of test projects.</param>
/// <param name="LogEntityAttribute">The attribute marking a logged entity.</param>
/// <param name="ChangeLogTable">The change-log table.</param>
/// <param name="HookRunType">The parameter type of a hook verb's handler.</param>
/// <param name="DecisionLetter">What a decision citation starts with.</param>
/// <param name="SpecFile">The repository-relative spec that defines the decisions.</param>
/// <param name="DecisionHeading">The word of the spec heading over the numbered decisions.</param>
/// <param name="DecisionSuperseded">Annotation words that mark a decision superseded.</param>
/// <param name="DecisionAmended">Annotation words that mark it amended.</param>
/// <param name="InstallScript">The repository-relative install script.</param>
/// <param name="PipeSetting">The service setting carrying the pipe name.</param>
/// <param name="PlannedFile">The planned file.</param>
/// <param name="ScenariosFile">The scenarios file.</param>
/// <param name="Stores">The declared store classes.</param>
/// <param name="Access">The declared database access classes.</param>
/// <param name="Root">The repository the planned and scenarios files describe; none: the one holding them.</param>
/// <param name="SessionSources">Full-path globs of past sessions' texts; a file must also lie in an indexed tree,
///     whose organisation it takes.</param>
public sealed record ProjectOptions(
    IReadOnlyList<string>? Repos = null,
    IReadOnlyList<string>? TestsDirs = null,
    string? LogEntityAttribute = null,
    string? ChangeLogTable = null,
    string? HookRunType = null,
    string? DecisionLetter = null,
    string? SpecFile = null,
    string? DecisionHeading = null,
    IReadOnlyList<string>? DecisionSuperseded = null,
    IReadOnlyList<string>? DecisionAmended = null,
    string? InstallScript = null,
    string? PipeSetting = null,
    string? PlannedFile = null,
    string? ScenariosFile = null,
    IReadOnlyList<DeclaredStore>? Stores = null,
    IReadOnlyList<DeclaredAccess>? Access = null,
    string? Root = null,
    IReadOnlyList<string>? SessionSources = null);

/// <summary>A class standing for a store on disk, and the classes that work on its files.</summary>
public sealed record DeclaredStore(
    string Id,
    string Label,
    string? Sub,
    IReadOnlyList<string> Classes,
    IReadOnlyList<string>? FileUsers = null);

/// <summary>A class every database read or write goes through.</summary>
public sealed record DeclaredAccess(string Class, string Kind);