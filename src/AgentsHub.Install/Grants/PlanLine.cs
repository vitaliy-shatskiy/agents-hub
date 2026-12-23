namespace AgentsHub.Install.Grants;

/// <summary>One printed plan line and the step it is printed under.</summary>
public sealed record PlanLine(string Step, string Text)
{
    public const string Preflight = "1 preflight";
    public const string Rights = "4 rights";

    public override string ToString()
    {
        return $"[{Step}] {Text}";
    }
}
