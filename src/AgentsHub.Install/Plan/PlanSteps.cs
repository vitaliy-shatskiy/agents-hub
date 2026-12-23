namespace AgentsHub.Install.Plan;

/// <summary>The step tags of the plan's lines, in step order.</summary>
public static class PlanSteps
{
    public const string Preflight = "1 preflight";
    public const string Backup = "2 backup";
    public const string Binaries = "3 binaries";
    public const string Rights = "4 rights";
    public const string Config = "5 config";
    public const string After = "6 after";
    public const string Undo = "7 undo";
    public const string Next = "next";
    public const string Repair = "repair";
    public const string FirstInstall = "plan";
}