namespace Cafe.Core.Domain;

[LogEntity("order")]
public sealed class Order
{
    public long Id { get; set; }
}

[LogEntity("receipt")]
public sealed record Receipt(long Id);
