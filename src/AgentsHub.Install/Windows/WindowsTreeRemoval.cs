using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows;

/// <summary>
///     Deletes a tree this program may run from. Windows refuses to delete a loaded file but lets it be renamed on its
///     volume, so this process's own files move out of the tree and only their new paths are deleted at the next restart.
/// </summary>
/// <param name="files">Deletes the rest.</param>
/// <param name="deleteAtRestart">Schedules one path; a directory after its files.</param>
[SupportedOSPlatform("windows")]
internal sealed class WindowsTreeRemoval(WindowsFiles files, Action<string> deleteAtRestart)
{
    /// <summary><c>MoveFileEx</c> with <c>MOVEFILE_DELAY_UNTIL_REBOOT</c>.</summary>
    public static void DeleteAtRestart(string path)
    {
        if (NativeFiles.MoveFileEx(EntryHandle.LongForm(path), null, NativeFiles.MoveDelayUntilReboot))
            return;
        var error = Marshal.GetLastPInvokeError();
        throw new Win32Exception(error,
            $"{path} is not set to be deleted at the next restart ({Marshal.GetPInvokeErrorMessage(error)})");
    }

    public TreeRemoval Remove(string path)
    {
        if (Delete(path) is null)
            return new TreeRemoval(null, []);
        string? aside = null, unscheduled = null;
        List<string> left = [];
        foreach (var file in FilesLeft(path))
        {
            var moved = "";
            if (Refusal(() => ThrowIfHeldByOthers(file)) is { } held)
                left.Add($"{file} ({held})");
            else if (Refusal(() => moved = MoveOut(file, aside ??= MakeAside(path))) is { } refused)
                left.Add($"{file} ({refused})");
            else if (Refusal(() => Schedule(moved)) is { } why)
                unscheduled ??= why;
        }

        if (aside is not null && Refusal(() => deleteAtRestart(aside)) is { } kept)
            unscheduled ??= kept;
        // the directories that held the moved files
        if (Delete(path) is { } stays && left.Count == 0)
            left.Add($"{path} ({stays})");
        return new TreeRemoval(aside, left, unscheduled);
    }

    private string MoveOut(string file, string aside)
    {
        var moved = Path.Join(aside, $"{Guid.NewGuid():N}-{Path.GetFileName(file)}");
        files.Move(file, moved);
        return moved;
    }

    /// <summary>A plain delete refuses a read-only file, and nobody is there to see the restart's fail.</summary>
    private void Schedule(string moved)
    {
        var attributes = File.GetAttributes(moved);
        if (attributes.HasFlag(FileAttributes.ReadOnly))
            File.SetAttributes(moved, attributes & ~FileAttributes.ReadOnly);
        deleteAtRestart(moved);
    }

    /// <summary>Null when the step was done.</summary>
    private static string? Refusal(Action step)
    {
        try
        {
            step();
            return null;
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return e.Message.Trim();
        }
    }

    /// <summary>Null when the tree is gone, else the first refusal; everything that can go goes.</summary>
    private string? Delete(string path)
    {
        try
        {
            files.DeleteTree(path);
            return null;
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return Directory.Exists(path) ? e.Message.Trim() : null;
        }
    }

    /// <summary>No link is entered or named; what cannot be listed is the second delete's refusal.</summary>
    private static List<string> FilesLeft(string path)
    {
        var options = new EnumerationOptions
        { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return [.. Directory.EnumerateFiles(path, "*", options)];
    }

    private static void ThrowIfHeldByOthers(string file)
    {
        var others = FileHolders.Others(file)
            .Select(h => string.Create(CultureInfo.InvariantCulture, $"{h.Name}, process {h.ProcessId}")).ToList();
        if (others.Count > 0)
            throw new IOException($"in use by {string.Join("; ", others)}");
    }

    /// <summary>With the tree's own access list: its files were closed to other users and stay so until the restart.</summary>
    private static string MakeAside(string path)
    {
        var list = new WindowsAccessControl().Read(path) ?? throw new DirectoryNotFoundException(path);
        var aside = $"{Path.TrimEndingDirectorySeparator(path)}.removed-{Guid.NewGuid():N}";
        WindowsAccessControl.CreateDirectory(aside, list.Sddl);
        return aside;
    }
}
