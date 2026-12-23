using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using Assembly = System.Reflection.Assembly;
using AssemblyName = System.Reflection.AssemblyName;

namespace AgentsHub.Architecture.Tests;

/// <summary>Type-level dependencies between the src assemblies follow <see cref="DeclaredDependencies" />; a failure names the offending types.</summary>
/// <remarks>
///     ArchUnitNET does not see the body of an async top-level <c>Main</c> (aghub-hook's Program):
///     <see cref="CompiledReferenceTests" /> covers that assembly.
/// </remarks>
public sealed class LayerTests(ProductArchitecture arch) : IClassFixture<ProductArchitecture>
{
    [Theory]
    [MemberData(nameof(DeclaredDependencies.Projects), MemberType = typeof(DeclaredDependencies))]
    public void Types_OfProject_UseOnlyDeclaredProjects(string project)
    {
        var row = DeclaredDependencies.Row(project);
        Assembly[] forbidden =
        [
            .. DeclaredDependencies.Rows
                .Where(r => !string.Equals(r.Project, project, StringComparison.Ordinal)
                            && !row.MayUse.Contains(r.Project, StringComparer.Ordinal))
                .Select(r => Load(r.AssemblyName)),
        ];

        Types().That().ResideInAssembly(Load(row.AssemblyName))
            .Should().NotDependOnAny(Types().That().ResideInAssembly(forbidden[0], forbidden[1..]))
            .Check(arch.Model);
    }

    /// <summary>The CLI is a client of the hub's wire contracts, never of its database layer.</summary>
    [Fact]
    public void Types_OfCli_NeverUseStorage()
    {
        Types().That().ResideInAssembly(Load("aghub"))
            .Should().NotDependOnAny(Types().That().ResideInAssembly(Load("AgentsHub.Storage")))
            .Check(arch.Model);
    }

    private static Assembly Load(string name)
    {
        return Assembly.Load(new AssemblyName(name));
    }
}
