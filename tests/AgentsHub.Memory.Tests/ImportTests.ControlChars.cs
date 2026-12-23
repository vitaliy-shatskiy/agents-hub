using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using AgentsHub.Memory.Persistence;
using AgentsHub.Paths;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AgentsHub.Memory.Tests;

/// <summary>A card holding a raw NUL comes back byte for byte: a fact over 512 UTF-8 bytes, which the SQLite driver binds by length, is never cut at the NUL.</summary>
public abstract partial class ImportTests
{
    private static readonly string LongNulParagraph =
        "**A stray NUL can reach a card through any writer** (a tool wrote a literal 0x00 where `\0` was meant). The file still\n"
        + "builds and runs, but a diff calls it binary and a search skips it, so the card goes unseen until someone looks at the bytes.\n"
        + string.Concat(Enumerable.Range(1, 6).Select(i =>
            $"Line {i} of the same paragraph keeps the fact long enough to cross the binding limit of the driver.\n"))
        + "Sweep every written file for the byte before it is kept.";

    /// <summary>Stands for a driver that cuts a value: a fact text inserted with the marker keeps only what precedes it.</summary>
    private sealed class LossyFactText : DbCommandInterceptor
    {
        private const string Marker = " [lost on store]";

        private static void Cut(DbCommand command)
        {
            if (!command.CommandText.Contains("INSERT INTO \"mem_Fact\"", StringComparison.Ordinal))
                return;
            foreach (var p in command.Parameters.OfType<SqliteParameter>())
                if (p.Value is string s && s.IndexOf(Marker, StringComparison.Ordinal) is var at and >= 0)
                    p.Value = s[..at];
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Cut(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Cut(command);
            return ValueTask.FromResult(result);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class ControlChars : ImportTests
    {
        [Fact]
        public async Task CardWithARawNul_LongFact_StoredWhole_RendersFromTheDatabaseByteForByte()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "nul-card.md");
            File.WriteAllText(path,
                CardText("nul-card", "A short fact first.\n\n" + LongNulParagraph + "\n\n- a short item \0 too"));
            File.AppendAllText(Path.Combine(Personal, "MEMORY.md"), "- [Nul](nul-card.md) — a stray NUL\n");
            var real = RealPaths.Resolve(path);
            Assert.True(Encoding.UTF8.GetByteCount(LongNulParagraph) > 600);

            var r = await ImportAsync();

            Assert.Empty(r.RoundTripFailures);
            var texts = await ReadAsync(db => db.Cards.Where(c => c.RealPath == real)
                .Join(db.CardFacts, c => c.Id, cf => cf.CardId, (c, cf) => cf.FactId)
                .Join(db.Facts, id => id, f => f.Id, (id, f) => f.Text).ToListAsync());
            Assert.Contains(LongNulParagraph, texts);
            Assert.Equal(File.ReadAllText(path), await RenderFromDbAsync(real));
            Assert.Empty((await Importer().VerifyAsync(Roots(), None)).RoundTripFailures);
        }

        [Fact]
        public async Task StoreKeepsLessThanItWasGiven_TheImportItselfReportsTheRoundTrip()
        {
            await StartAsync();
            // registered after the memory service's own context, so the writer's memory context gets the lossy store
            _db.Writer.Register<MemoryDbContext>(o =>
                new MemoryDbContext(new DbContextOptionsBuilder<MemoryDbContext>(o).AddInterceptors(new LossyFactText())
                    .Options));
            var path = Path.Combine(Personal, "lossy.md");
            File.WriteAllText(path,
                CardText("lossy", "The kettle boils in two minutes. [lost on store] The rest of the fact."));
            File.AppendAllText(Path.Combine(Personal, "MEMORY.md"), "- [Lossy](lossy.md) — a store that loses text\n");

            var r = await ImportAsync();

            Assert.Contains(r.RoundTripFailures,
                f => f.StartsWith(RealPaths.Resolve(path), StringComparison.OrdinalIgnoreCase));
        }
    }
}