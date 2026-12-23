using System.CommandLine;
using Cafe.Core;

namespace Cafe.Cli.Verbs;

static class OrderVerbs
{
    public static Command Place(Bind bind)
    {
        var command = new Command("place", "Place an order");
        command.SetAction(async (r, ct) => (await bind.Client.PlaceAsync(new(), ct)).Id);
        return command;
    }

    public static Command FindOrder(Bind bind, IOrderStore store)
    {
        var command = new Command("find", "Find an order");
        command.SetAction(async (r, ct) => await store.FindAsync("x", ct));
        command.SetAction(async (r, ct) => await bind.Client.FindAsync(new(), ct));
        return command;
    }

    static Command Helper(Bind bind) => bind.Root;
}
