using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using AgentsHub.Contracts.Windows;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests;

/// <summary>
///     What the Windows adapters may hold, read from the compiled assemblies (no adapter type is named here, see
///     <see cref="PortBoundaryTests" />): only the process adapter starts a process, no Windows code names an ACL tool, no
///     account or service call takes a password as a managed string.
/// </summary>
public sealed class AclArchitectureTests
{
    private const string AdapterNamespace = "AgentsHub.Install.Windows";
    private const string ProcessAdapter = "WindowsProcesses";

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                          BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Assembly Install = typeof(InstallMachine).Assembly;

    private static readonly Regex AclTool = new(@"\b(icacls|takeown)(\.exe)?\b",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    [Fact]
    public void OnlyTheProcessAdapterStartsProcesses()
    {
        var starters = Adapters()
            .Where(t => !string.Equals(Outermost(t).Name, ProcessAdapter, StringComparison.Ordinal))
            .SelectMany(t => ProcessTypesUsed(t).Select(p => $"{t.FullName} uses {p}"))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(starters.Count == 0,
            $"only {AdapterNamespace}.{ProcessAdapter} may start a process; make the ACL or service change with the Windows API:\n" +
            string.Join('\n', starters));
    }

    /// <summary>
    ///     The plan's printed lines may name icacls: they show its command form, and the fake process port refuses to start
    ///     one (<see cref="Fakes.FakeMachineTests" />).
    /// </summary>
    [Fact]
    public void WindowsCode_NamesNoAclTool()
    {
        var tools = Adapters()
            .Concat(typeof(LocalUsers).Assembly.GetTypes().Where(t =>
                string.Equals(Outermost(t).Namespace, typeof(LocalUsers).Namespace, StringComparison.Ordinal)))
            .SelectMany(t => Strings(t).Where(NamesAclTool).Select(s => $"{t.FullName} names \"{s}\""))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(tools.Count == 0,
            "no Windows code starts icacls or takeown: write the access list or owner through IAccessControl:\n" +
            string.Join('\n', tools));
    }

    [Fact]
    public void ProcessTypesUsed_OfTheProcessAdapter_SeeProcess()
    {
        // the positive control: the scan sees the process adapter's own use of System.Diagnostics.Process
        var adapter = Adapters().Where(t => string.Equals(Outermost(t).Name, ProcessAdapter, StringComparison.Ordinal));

        Assert.Contains("System.Diagnostics.Process", adapter.SelectMany(ProcessTypesUsed), StringComparer.Ordinal);
    }

    [Fact]
    public void Password_NeverAManagedString()
    {
        var holders = Adapters().Append(typeof(LocalUsers)).ToList();
        var slots = holders.SelectMany(t => PasswordSlots(t).Select(s => (t, s.Where, s.Type))).ToList();
        var managed = slots.Where(s => IsManagedText(s.Type)).Select(s => $"{s.t.FullName}.{s.Where}").ToList();
        var spans = slots.Count(s => s.Type == typeof(ReadOnlySpan<char>));

        Assert.True(managed.Count == 0,
            "a password is never a string, char[] or SecureString: take a ReadOnlySpan<char> and copy it into a PasswordBuffer:\n" +
            string.Join('\n', managed));
        // the positive control: the account create and reset and the service create take the password as a span
        Assert.True(spans >= 3, $"the scan saw {spans} password spans in {holders.Count} types");
    }

    private static IEnumerable<Type> Adapters()
    {
        return Install.GetTypes().Where(t =>
            string.Equals(Outermost(t).Namespace, AdapterNamespace, StringComparison.Ordinal));
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer)
            type = outer;
        return type;
    }

    /// <summary>The tool as a word, so a privilege name such as SeTakeOwnershipPrivilege is none.</summary>
    private static bool NamesAclTool(string text)
    {
        return AclTool.IsMatch(text);
    }

    private static bool IsManagedText(Type type)
    {
        var bare = type.IsByRef ? type.GetElementType()! : type;
        return bare == typeof(string) || bare == typeof(char[]) ||
               string.Equals(bare.Name, "SecureString", StringComparison.Ordinal);
    }

    private static bool IsProcessType(Type? type)
    {
        return type is not null && string.Equals(type.Namespace, "System.Diagnostics", StringComparison.Ordinal) &&
               type.Name.StartsWith("Process", StringComparison.Ordinal);
    }

    private static IEnumerable<(string Where, Type Type)> PasswordSlots(Type type)
    {
        foreach (var method in type.GetMethods(Declared))
        {
            foreach (var parameter in method.GetParameters())
                if (parameter.Name?.Contains("password", StringComparison.OrdinalIgnoreCase) == true)
                    yield return ($"{method.Name}({parameter.Name})", parameter.ParameterType);
            if (method.Name.Contains("password", StringComparison.OrdinalIgnoreCase))
                yield return ($"{method.Name} returns", method.ReturnType);
        }

        foreach (var field in type.GetFields(Declared)
                     .Where(f => f.Name.Contains("password", StringComparison.OrdinalIgnoreCase)))
            yield return (field.Name, field.FieldType);
        foreach (var property in type.GetProperties(Declared)
                     .Where(p => p.Name.Contains("password", StringComparison.OrdinalIgnoreCase)))
            yield return (property.Name, property.PropertyType);
    }

    private static IEnumerable<string> ProcessTypesUsed(Type type)
    {
        var used = type.GetFields(Declared).Select(f => (Type?)f.FieldType).ToList();
        foreach (var method in Bodies(type))
        {
            used.AddRange(method.GetParameters().Select(p => p.ParameterType));
            if (method is MethodInfo info)
                used.Add(info.ReturnType);
            if (method.GetMethodBody() is not { } body)
                continue;
            used.AddRange(body.LocalVariables.Select(l => l.LocalType));
            used.AddRange(Tokens(body.GetILAsByteArray() ?? [], OperandType.InlineMethod, OperandType.InlineField,
                    OperandType.InlineType, OperandType.InlineTok)
                .Select(t => Resolve(type.Module, t, method)));
        }

        return used.Where(IsProcessType).Select(t => t!.FullName ?? t.Name).Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<string> Strings(Type type)
    {
        return Bodies(type)
            .Select(m => m.GetMethodBody()?.GetILAsByteArray())
            .OfType<byte[]>()
            .SelectMany(il => Tokens(il, OperandType.InlineString))
            .Select(type.Module.ResolveString);
    }

    private static IEnumerable<MethodBase> Bodies(Type type)
    {
        return type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
    }

    private static Type? Resolve(Module module, int token, MethodBase method)
    {
        var typeArguments = method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null;
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        return module.ResolveMember(token, typeArguments, methodArguments) switch
        {
            Type t => t,
            { } m => m.DeclaringType,
            _ => null,
        };
    }

    /// <summary>The metadata tokens of the IL's operands of the given kinds.</summary>
    private static IEnumerable<int> Tokens(byte[] il, params OperandType[] kinds)
    {
        var at = 0;
        while (at < il.Length)
        {
            var twoByte = il[at] == 0xFE;
            var value = twoByte ? unchecked((short)(0xFE00 | il[at + 1])) : il[at];
            at += twoByte ? 2 : 1;
            var code = OpCodesByValue[value];
            if (kinds.Contains(code.OperandType))
                yield return BitConverter.ToInt32(il, at);
            at += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, at)),
                _ => 4,
            };
        }
    }
}
