using System.Diagnostics;
using System.Reflection;
using AgentsHub.Hooks;

namespace AgentsHub.Architecture.Tests;

/// <summary>
/// A hook starts a child process only through <see cref="HookProcess" />, the default of <see cref="HookHost.RunProcess" />, so the git-start counter sees every start.
/// Read from the compiled IL: ArchUnitNET does not see a call inside an async state machine.
/// </summary>
public sealed class HookProcessStartTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                          BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>The metadata tables a method token points into: MethodDef, MemberRef, MethodSpec.</summary>
    private static readonly byte[] MethodTables = [0x06, 0x0A, 0x2B];

    [Fact]
    public void Types_OfHooks_StartAProcessOnlyThroughHookProcess()
    {
        var starts = ProcessStarts(typeof(HookProcess).Assembly)
            .Where(s => s.Owner != typeof(HookProcess))
            .Select(s => $"{s.Owner.FullName}.{s.Method}: {s.Target}")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(starts.Count == 0,
            "a process started outside HookProcess, unseen by the HookHost.RunProcess seam:\n" + string.Join('\n', starts));
    }

    [Fact]
    public void ProcessStarts_OfHooks_FindHookProcessItself()
    {
        // the positive control: the scan sees the one start there is, inside an async method
        Assert.Contains(ProcessStarts(typeof(HookProcess).Assembly), s => s.Owner == typeof(HookProcess));
    }

    private static IEnumerable<(Type Owner, string Method, string Target)> ProcessStarts(Assembly assembly)
    {
        return from type in assembly.GetTypes()
               from method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared))
               let il = method.GetMethodBody()?.GetILAsByteArray()
               where il is not null
               from target in Targets(type.Module, il, type, method)
               where IsProcessStart(target)
               select (Outermost(type), method.Name, target.ToString() ?? target.Name);
    }

    private static bool IsProcessStart(MethodBase target)
    {
        return target.DeclaringType == typeof(Process)
               && (target is ConstructorInfo || target.Name.StartsWith("Start", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Every method an IL body names: each 4-byte window whose top byte is a method table and that resolves. A window
    ///     that is not a token resolves to nothing or to a method the body does not call; only a <see cref="Process" />
    ///     start counts, so neither turns into a finding.
    /// </summary>
    private static IEnumerable<MethodBase> Targets(Module module, byte[] il, Type type, MethodBase method)
    {
        var typeArgs = type.IsGenericType ? type.GetGenericArguments() : null;
        var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (var i = 0; i + 4 <= il.Length; i++)
        {
            if (!MethodTables.Contains(il[i + 3]))
                continue;
            var token = BitConverter.ToInt32(il, i);
            MethodBase? target;
            try
            {
                target = module.ResolveMethod(token, typeArgs, methodArgs);
            }
            catch (Exception ex) when (ex is ArgumentException or BadImageFormatException or MissingMethodException
                                           or TypeLoadException or FileNotFoundException)
            {
                continue;
            }

            if (target is not null)
                yield return target;
        }
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer)
            type = outer;
        return type;
    }
}
