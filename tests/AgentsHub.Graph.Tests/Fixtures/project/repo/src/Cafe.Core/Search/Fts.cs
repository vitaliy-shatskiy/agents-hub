namespace Cafe.Core.Search;

static class Fts
{
    public const string Create = "CREATE VIRTUAL TABLE IF NOT EXISTS ord_Fts USING fts5(drink, content='ord_Order')";
}
