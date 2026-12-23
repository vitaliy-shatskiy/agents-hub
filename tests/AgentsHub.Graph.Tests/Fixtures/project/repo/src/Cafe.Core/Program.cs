namespace Cafe.Core;

static class Program
{
    static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddSingleton<IOrderStore, SqlOrderStore>();
        builder.Services.AddSingleton<Barista>();
        builder.WebHost.ConfigureKestrel(k => k.ListenNamedPipe("cafe"));
        var app = builder.Build();
        app.MapGrpcService<OrdersService>();
        app.Run();
    }
}

/// <summary>The receipts on disk: a declared store of the fixture.</summary>
sealed class ReceiptSpool
{
    public void Write(string line) => File.AppendAllText("receipts.jsonl", line);
}
