using System.Text.Json;
using System.Text.Json.Serialization;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Import;

/// <summary>The stored body plan: segments and layouts keyed by the fact's ordinal in the card, never by fact id.</summary>
public sealed record BodyPlan(IReadOnlyList<CardSegment> Segments, IReadOnlyDictionary<int, FactLayout> Layouts);

/// <summary>Writes a card back from the database (D93), in the card's own wording.</summary>
public static class StoredCards
{
    /// <summary>Enums are stored by name; a plan stored with numbers (before the names) still reads.</summary>
    private static readonly JsonSerializerOptions Json = new()
    { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };

    /// <summary><paramref name="position"/> maps a cut ordinal to the card position; null = the same.</summary>
    public static string Serialize(CutCard cut, Func<int, int>? position = null)
    {
        ArgumentNullException.ThrowIfNull(cut);
        var at = position ?? (o => o);
        return JsonSerializer.Serialize(new BodyPlan(
            [.. cut.Segments.Select(s => s.Fact is { } o ? s with { Fact = at(o) } : s)],
            cut.Facts.ToDictionary(f => at(f.Ordinal), f => f.Layout)), Json);
    }

    public static BodyPlan Deserialize(string json)
    {
        return JsonSerializer.Deserialize<BodyPlan>(json, Json)
               ?? throw new InvalidOperationException("an empty body plan");
    }

    /// <summary>A retired fact's position is left out; a fact added after the import is appended.</summary>
    public static string Render(Card card, IReadOnlyList<(CardFact Position, Fact Fact)> live)
    {
        return Render(card, live, out _);
    }

    public static async Task<IReadOnlyList<(CardFact Position, Fact Fact)>> LiveAsync(MemoryDbContext db, long cardId,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await EntityFrameworkQueryableExtensions.ToListAsync(
            from cf in db.CardFacts
            where cf.CardId == cardId && !cf.IsRemoved
            join f in db.Facts on cf.FactId equals f.Id
            orderby cf.Ordinal
            select new { cf, f }, ct).ConfigureAwait(false);
        return [.. rows.Select(x => (x.cf, x.f))];
    }

    /// <summary>Also returns the positions in the order written; a fact added through the hub gets a blank line before it.</summary>
    public static string Render(Card card, IReadOnlyList<(CardFact Position, Fact Fact)> live,
        out IReadOnlyList<(CardFact Position, Fact Fact)> order)
    {
        return new CardRenderer().Render(Build(card, live, out order, out _));
    }

    /// <summary>The rendering with the 1-based lines of each live fact, one span per fact.</summary>
    public static (string Text, IReadOnlyList<FactSpan> Spans) RenderWithSpans(Card card,
        IReadOnlyList<(CardFact Position, Fact Fact)> live)
    {
        var rendered = CardRenderer.RenderWithSpans(Build(card, live, out _, out var factIds));
        // a fact at two positions has one span, where it is written first
        return (rendered.Text,
        [
            .. rendered.Spans.OrderBy(x => x.FirstLine).DistinctBy(x => factIds[x.Fact])
                .Select(x => new FactSpan(factIds[x.Fact], x.FirstLine, x.LastLine))
        ]);
    }

    /// <summary><param name="factIds">The fact id of each entry of the render input, by index.</param></summary>
    private static RenderCard Build(Card card, IReadOnlyList<(CardFact Position, Fact Fact)> live,
        out IReadOnlyList<(CardFact Position, Fact Fact)> order,
        out IReadOnlyList<long> factIds)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(live);
        var plan = Deserialize(card.BodyPlan);
        var byOrdinal = live.ToDictionary(x => x.Position.Ordinal);
        var facts = new List<RenderFact>();
        var ids = new List<long>();
        var index = new Dictionary<int, int>();
        foreach (var (ordinal, (position, fact)) in byOrdinal.OrderBy(x => x.Key))
        {
            var layout = plan.Layouts.TryGetValue(ordinal, out var l) ? l : new FactLayout(BlockKind.Paragraph, "", "");
            index[ordinal] = facts.Count;
            facts.Add(new RenderFact(position.TextVariant ?? fact.Text, position.WhyVariant ?? fact.Why,
                position.HowVariant ?? fact.HowToApply, layout));
            ids.Add(fact.Id);
        }

        var segments = new List<CardSegment>();
        var written = new List<(CardFact Position, Fact Fact)>();
        foreach (var s in plan.Segments)
            if (s.Kind == SegmentKind.Literal)
            {
                segments.Add(s);
            }
            else if (s.Fact is { } o && index.TryGetValue(o, out var i))
            {
                segments.Add(s with { Fact = i });
                if (s.Kind == SegmentKind.FactText)
                    written.Add(byOrdinal[o]);
            }

        foreach (var o in index.Keys.Where(o => !plan.Segments.Any(s => s.Fact == o && s.Kind == SegmentKind.FactText))
                     .Order())
        {
            var afterBlank = segments.Count > 0
                ? segments[^1] is { Kind: SegmentKind.Literal } last && string.IsNullOrWhiteSpace(last.Literal)
                : card.FrontmatterRaw is null;
            if (!afterBlank)
                segments.Add(new CardSegment(SegmentKind.Literal, null, ""));
            segments.Add(new CardSegment(SegmentKind.FactText, index[o], null));
            written.Add(byOrdinal[o]);
        }

        order = written;
        factIds = ids;
        return new RenderCard(card.FrontmatterRaw, facts, segments, card.LineEnding, card.EndsWithNewline, card.HasBom);
    }
}