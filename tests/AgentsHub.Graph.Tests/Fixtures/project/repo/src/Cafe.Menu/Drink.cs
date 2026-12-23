namespace Cafe.Menu;

[LogEntity("drink")]
public sealed class Drink
{
    public long Id { get; set; }
}

[LogEntity("price")]
public sealed record Price(long Id);
