namespace Cafe.Core;

public interface IOrderStore
{
    Task<long?> FindAsync(string text, CancellationToken ct);
}
public sealed class SqlOrderStore(CafeDbContext db) : IOrderStore
{
    public async Task<long> AddAsync(string drink, CancellationToken ct)
    {
        db.Orders.Add(new Order());
        await db.SaveChangesAsync(ct);
        return 1;
    }

    public async Task<long?> FindAsync(string text, CancellationToken ct) => await Lookup(text, ct);

    public int Count() => db.Orders.Count();

    async Task<long?> Lookup(string text, CancellationToken ct) => (await db.Orders.FirstOrDefaultAsync(ct))?.Id;
}
