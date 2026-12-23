using System.Reflection;
using ArchUnitNET.Loader;
using ArchModel = ArchUnitNET.Domain.Architecture;

namespace AgentsHub.Architecture.Tests;

public sealed class ProductArchitecture
{
    public ArchModel Model { get; } = new ArchLoader()
        .LoadAssemblies([.. DeclaredDependencies.Rows.Select(r => Assembly.Load(new AssemblyName(r.AssemblyName)))])
        .Build();
}
