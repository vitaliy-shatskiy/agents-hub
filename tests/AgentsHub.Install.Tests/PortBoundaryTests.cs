using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The install tests run unelevated on the fakes: the compiled assembly names no Windows adapter type, and each port
///     interface has one recording fake.
/// </summary>
public sealed class PortBoundaryTests
{
    private const string AdapterNamespace = "AgentsHub.Install.Windows";

    private static readonly Assembly Tests = typeof(PortBoundaryTests).Assembly;

    [Fact]
    public void InstallTests_ReferenceNoWindowsAdapter()
    {
        var adapters = ReferencedTypes(Tests)
            .Where(t => string.Equals(t.Namespace, AdapterNamespace, StringComparison.Ordinal) ||
                        t.Namespace.StartsWith(AdapterNamespace + ".", StringComparison.Ordinal))
            .Select(t => $"{t.Namespace}.{t.Name}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(adapters.Count == 0,
            "the install tests reference the Windows adapters; use the fakes in tests/AgentsHub.Install.Tests/Fakes:\n" +
            string.Join('\n', adapters));
    }

    [Fact]
    public void ReferencedTypes_OfInstallTests_SeeThePort()
    {
        // the positive control: the scan sees the port types the fakes implement
        Assert.Contains(ReferencedTypes(Tests), t => string.Equals(t.Namespace, typeof(IServiceControl).Namespace, StringComparison.Ordinal) &&
                                                      string.Equals(t.Name, nameof(IServiceControl), StringComparison.Ordinal));
    }

    [Fact]
    public void PortInterfaces_EachOne_HasOneFake()
    {
        var ports = typeof(InstallMachine).Assembly.GetExportedTypes()
            .Where(t => t.IsInterface && string.Equals(t.Namespace, typeof(InstallMachine).Namespace, StringComparison.Ordinal));

        var unfaked = ports
            .Select(p => (Port: p.Name, Fakes: Tests.GetTypes().Count(t => t.IsClass && p.IsAssignableFrom(t))))
            .Where(p => p.Fakes != 1)
            .Select(p => $"{p.Port}: {p.Fakes} fakes")
            .ToList();

        Assert.Empty(unfaked);
    }

    /// <summary>Every type the assembly references from another assembly, a nested type by its outermost type's namespace.</summary>
    private static IReadOnlyList<(string Namespace, string Name)> ReferencedTypes(Assembly assembly)
    {
        using var pe = new PEReader(File.OpenRead(assembly.Location));
        var md = pe.GetMetadataReader();
        return
        [
            .. md.TypeReferences.Select(h =>
            {
                var type = md.GetTypeReference(h);
                var outer = type;
                while (outer.ResolutionScope.Kind == HandleKind.TypeReference)
                    outer = md.GetTypeReference((TypeReferenceHandle)outer.ResolutionScope);
                return (md.GetString(outer.Namespace), md.GetString(type.Name));
            }),
        ];
    }
}
