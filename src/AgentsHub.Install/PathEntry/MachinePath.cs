using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.PathEntry;

/// <summary>
///     One directory on the machine Path. The value is read and written in one step through the registry port, its kind and
///     its other entries as they were. A failure is a reason, never an exception: neither verb ends on it.
/// </summary>
public sealed class MachinePath(IRegistry registry, string key = MachineEnvironment.Key)
{
    private const string Name = "Path";

    public PathFound Find(string directory)
    {
        var held = false;
        var problem = Guarded(value =>
        {
            held = value.Text.Split(';').Any(e => IsEntry(value.Kind, e, directory));
            return null;
        });
        return new PathFound(held, problem);
    }

    /// <summary>Null when Path can hold the directory as one entry; else why not.</summary>
    public static string? Refusal(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return directory.Contains(';', StringComparison.Ordinal)
            ? $"the semicolon in {directory} would make two entries of it on the machine Path"
            : null;
    }

    /// <summary>Puts the directory at the end, once. Null when it is there; else why nothing was written.</summary>
    public string? Add(string directory)
    {
        return Refusal(directory) ?? Guarded(value =>
        {
            // a semicolon at the end closes the last entry, it starts none
            var entries = value.Text.TrimEnd(';').Split(';');
            var others = entries.Where(e => !IsEntry(value.Kind, e, directory)).ToList();
            if (others.Count == entries.Length - 1 && IsEntry(value.Kind, entries[^1], directory))
                return null;
            var rest = string.Join(';', others);
            return rest.Length == 0 ? directory : $"{rest};{directory}";
        });
    }

    /// <summary>Takes the directory out wherever it stands. Null when it is gone; else why nothing was written.</summary>
    public string? Remove(string directory)
    {
        return Guarded(value =>
        {
            var entries = value.Text.Split(';');
            var others = entries.Where(e => !IsEntry(value.Kind, e, directory)).ToList();
            return others.Count == entries.Length ? null : string.Join(';', others);
        });
    }

    /// <summary><paramref name="change" /> gives the new text, or null to leave the value.</summary>
    private string? Guarded(Func<RegistryText, string?> change)
    {
        try
        {
            var value = registry.ReadText(key, Name);
            if (value.Kind == RegistryTextKind.Other)
                return "its registry value is not a text";
            if (change(value) is not { } text)
                return null;
            registry.WriteText(key, Name, text, value.Kind == RegistryTextKind.Missing ? RegistryTextKind.Expandable : value.Kind);
            registry.AnnounceEnvironment();
            return null;
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return e.GetBaseException().Message.Trim();
        }
    }

    /// <summary>Compared as the directory Windows makes of the entry; it expands variables in the expandable kind only.</summary>
    private bool IsEntry(RegistryTextKind kind, string entry, string directory)
    {
        var expanded = kind == RegistryTextKind.Expandable && entry.Contains('%', StringComparison.Ordinal) ? registry.ExpandMachineVariables(entry) : entry;
        return GrantPaths.Same(Normalised(expanded), Normalised(directory));
    }

    /// <summary>Null when the entry names no full path: then it is no directory of ours.</summary>
    private static string? Normalised(string entry)
    {
        var path = entry.Replace("\"", "", StringComparison.Ordinal).Trim();
        if (!Path.IsPathFullyQualified(path))
            return null;
        try
        {
            return GrantPaths.Full(path);
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            return null;
        }
    }
}
