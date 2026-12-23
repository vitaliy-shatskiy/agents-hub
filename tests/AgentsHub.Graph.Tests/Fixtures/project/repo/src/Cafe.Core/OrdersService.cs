namespace Cafe.Core;

public sealed class OrdersService(IOrderStore store, Barista barista) : Orders.OrdersBase
{
    public override async Task<PlaceReply> Place(PlaceRequest request, ServerCallContext context)
    {
        var id = await store.AddAsync(request.Drink, context.CancellationToken);
        barista.Brew(request.Drink);
        return new PlaceReply { Id = id };
    }

    public override async Task Find(FindRequest request, IServerStreamWriter<FindReply> stream, ServerCallContext context) =>
        await stream.WriteAsync(new FindReply { Id = await store.FindAsync(request.Text, context.CancellationToken) ?? 0 });
}

public sealed class Barista
{
    public void Brew(string drink) => Steam(drink);

    public void Clean()
    {
    }

    static void Steam(string drink)
    {
    }
}
