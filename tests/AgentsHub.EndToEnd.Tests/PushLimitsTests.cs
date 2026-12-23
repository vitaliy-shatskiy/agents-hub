using System.Reflection;
using System.Runtime.Loader;
using AgentsHub.Memory.Push;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The hook's per-call limits equal the hub's default push budget.</summary>
public class PushLimitsTests
{
    [Fact]
    public void HookPerCallLimits_AreTheHubsDefaultBudget()
    {
        // read from the hooks library beside the built aghub, which this test project does not reference (it runs from its own output)
        var context = new AssemblyLoadContext("aghub-push-limits", true);
        try
        {
            var limits = context
                .LoadFromAssemblyPath(Path.Combine(Path.GetDirectoryName(AghubRunner.Exe)!, "AgentsHub.Hooks.dll"))
                .GetType("AgentsHub.Hooks.PushLimits", true)!;

            int Constant(string name)
            {
                return (int)limits.GetField(name, BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
            }

            Assert.Equal((PushBudget.Default.FactsPerCall, PushBudget.Default.CharsPerCall),
                (Constant("FactsPerCall"), Constant("CharsPerCall")));
        }
        finally
        {
            context.Unload();
        }
    }
}
