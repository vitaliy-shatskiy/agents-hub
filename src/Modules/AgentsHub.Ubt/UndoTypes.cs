namespace AgentsHub.Ubt;

public enum UndoDirection
{
    Undo,
    Redo
}

/// <summary>What a change line does: a field (a status with its closed fields counts as one), a create, or a removal flag.</summary>
public enum UndoChangeKind
{
    Field,
    Status,
    Create,
    Removal
}

/// <summary>
/// One change of a step: <c>Owner</c> is the value the step's write left, <c>Current</c> the value now, <c>Result</c> the value after.
/// </summary>
/// <remarks>A conflict reverts only when confirmed, and never when it is not <c>Confirmable</c>.</remarks>
public sealed record UndoChange(
    string Entity,
    long EntityId,
    string TaskDisplayId,
    UndoChangeKind Kind,
    string Field,
    string? Text,
    string? Owner,
    string? Current,
    string? Result,
    bool Conflict,
    bool Confirmable,
    string? Reason,
    Provenance? CurrentBy);

/// <summary>One site write on the stack: its tasks at their current revision, and its change lines.</summary>
public sealed record UndoStep(
    long WriteId,
    DateTimeOffset At,
    IReadOnlyList<UndoTaskAt> Tasks,
    IReadOnlyList<UndoChange> Changes);

public sealed record UndoTaskAt(long Id, string DisplayId, long Revision);

/// <param name="More">An older step exists past the ones asked for.</param>
/// <param name="CapReached">The next step would pass <see cref="UbtService.MaxBulk" /> tasks in one request.</param>
public sealed record UndoPreview(IReadOnlyList<UndoStep> Steps, bool More, bool CapReached);

/// <summary>A conflict the user confirmed: reverted although someone changed it later.</summary>
public sealed record UndoFieldRef(string Entity, long EntityId, string Field);

public sealed record UndoStepInput(long WriteId, IReadOnlyList<TaskAt> Tasks, IReadOnlyList<UndoFieldRef> Confirmed);

/// <param name="Reverted">Change lines reverted.</param>
/// <param name="Kept">Change lines left as they are (a conflict not confirmed, or one that cannot be).</param>
public sealed record UndoResult(IReadOnlyList<TaskView> Tasks, int Reverted, int Kept);

/// <summary>The requested steps are no longer the top of the stack; nothing was written.</summary>
public sealed class UndoStackChangedException() : Exception("the undo stack changed: open the preview again");