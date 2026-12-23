namespace AgentsHub.Install.Plan;

/// <summary>The lines a run prints, in order.</summary>
public sealed class PlanText
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines => _lines;

    public void Say(string step, string text)
    {
        _lines.Add($"[{step}] {text}");
    }

    public void SayAll(string step, IEnumerable<string> texts)
    {
        foreach (var text in texts)
            Say(step, text);
    }

    public void Plain(string line)
    {
        _lines.Add(line);
    }

    /// <summary>Blocked lines a repair does not need, printed as notes.</summary>
    public void SayNotes(IEnumerable<string> blocked)
    {
        foreach (var line in blocked)
            _lines.Add($"note (the repair does not need it; the next run checks it): {line}");
    }

    /// <summary>Adds each blocked line and the closing <c>blocked: nothing was changed</c>.</summary>
    public Blocked Blocked(IEnumerable<string> blocked)
    {
        foreach (var line in blocked)
            _lines.Add($"blocked: {line}");
        _lines.Add("blocked: nothing was changed");
        return new Blocked([.. _lines]);
    }

    /// <summary>Adds the one line of a blocked option.</summary>
    public Blocked BlockedAtOnce(string line)
    {
        _lines.Add($"blocked: {line}; nothing was changed");
        return new Blocked([.. _lines]);
    }

    /// <summary>Adds the <c>FAILED step</c> line.</summary>
    public Failed Failed(string step, string message)
    {
        _lines.Add($"FAILED step '{step}': {message}");
        return new Failed([.. _lines]);
    }
}
