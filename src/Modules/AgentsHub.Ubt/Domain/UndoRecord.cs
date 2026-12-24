namespace AgentsHub.Ubt.Domain;

/// <summary>One step of an undo or redo: which site write it reverted, by which write, and what it actually reverted. Not logged: the stack is read from it.</summary>
public sealed class UndoRecord
{
    public const string Undo = "undo";
    public const string Redo = "redo";

    /// <summary>Also the order of the records.</summary>
    public long Id { get; set; }

    /// <summary>The newest log position before the apply (its write id - 1): a site write above it came after the apply.</summary>
    public long Horizon { get; set; }

    /// <summary>The apply's write id; null when the apply logged no row.</summary>
    public long? UndoWriteId { get; set; }

    public long TargetWriteId { get; set; }

    public string Kind { get; set; } = Undo;

    /// <summary>The changes actually reverted, JSON (<c>[{"e":entity,"id":entityId,"f":field}]</c>), possibly empty.</summary>
    public string Fields { get; set; } = "[]";

    public DateTimeOffset At { get; set; }
}