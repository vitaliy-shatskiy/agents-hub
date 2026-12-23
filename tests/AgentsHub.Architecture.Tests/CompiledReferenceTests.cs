using System.Reflection;

namespace AgentsHub.Architecture.Tests;

/// <summary>
///     The compiler writes an assembly reference only for an assembly the code uses: the references of each src assembly
///     stay inside <see cref="DeclaredDependencies" />, top-level statements included.
/// </summary>
public sealed class CompiledReferenceTests
{
    [Theory]
    [MemberData(nameof(DeclaredDependencies.Projects), MemberType = typeof(DeclaredDependencies))]
    public void References_OfProject_StayInsideDeclaredProjects(string project)
    {
        var row = DeclaredDependencies.Row(project);
        var byAssembly = DeclaredDependencies.Rows.ToDictionary(r => r.AssemblyName, r => r.Project, StringComparer.Ordinal);

        var undeclared = Assembly.Load(new AssemblyName(row.AssemblyName)).GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(byAssembly.ContainsKey)
            .Select(a => byAssembly[a])
            .Where(p => !row.MayUse.Contains(p))
            .Order(StringComparer.Ordinal);

        Assert.Empty(undeclared);
    }
}
