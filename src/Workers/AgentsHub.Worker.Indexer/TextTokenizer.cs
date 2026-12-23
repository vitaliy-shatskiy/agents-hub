using System.Text.Json;
using AgentsHub.Search.Embeddings;
using Google.Protobuf;
using Microsoft.ML.Tokenizers;

namespace AgentsHub.Worker.Indexer;

internal interface ITextTokenizer
{
    /// <summary>The id that fills a shorter row of a batch.</summary>
    long PaddingId { get; }

    /// <summary>At most maxTokens ids, the start and end tokens included; a longer text is cut.</summary>
    long[] Encode(string text, int maxTokens);
}

internal static class TextTokenizers
{
    public static ITextTokenizer Load(EmbeddingModelFiles files, bool lowercase)
    {
        try
        {
            if (files.Kind == TokenizerKind.WordPiece)
                return new WordPieceTokenizer(BertTokenizer.Create(files.Tokenizer,
                    new BertOptions { LowerCaseBeforeTokenization = lowercase }));
            if (files.Kind == TokenizerKind.TokenizerJson)
                return HfBpeTokenizer.Load(files.Tokenizer);
            using var stream = File.OpenRead(files.Tokenizer);
            return new XlmRobertaTokenizer(SentencePieceTokenizer.Create(stream, false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or InvalidOperationException
                                       or FormatException or NotSupportedException or InvalidProtocolBufferException
                                       or JsonException or KeyNotFoundException)
        {
            throw new EmbeddingUnavailableException(
                $"the tokenizer file '{files.Tokenizer}' cannot be loaded: {ex.Message}", ex);
        }
    }
}

internal sealed class WordPieceTokenizer(BertTokenizer bert) : ITextTokenizer
{
    public long PaddingId => bert.PaddingTokenId;

    public long[] Encode(string text, int maxTokens)
    {
        var ids = bert.EncodeToIds(text, maxTokens, true, out _, out _);
        var row = new long[ids.Count];
        for (var i = 0; i < row.Length; i++)
            row[i] = ids[i];
        return row;
    }
}

// XLM-RoBERTa id layout: the SentencePiece vocabulary shifted up by one, with <s> 0, <pad> 1, </s> 2, <unk> 3
internal sealed class XlmRobertaTokenizer(SentencePieceTokenizer pieces) : ITextTokenizer
{
    private const long Start = 0;
    private const long Padding = 1;
    private const long End = 2;
    private const long Unknown = 3;
    private const int Shift = 1;

    public long PaddingId => Padding;

    public long[] Encode(string text, int maxTokens)
    {
        var room = Math.Max(0, maxTokens - 2);
        var ids = room == 0 ? [] : pieces.EncodeToIds(text, false, false, room, out _, out _);
        var row = new long[ids.Count + 2];
        row[0] = Start;
        for (var i = 0; i < ids.Count; i++)
            row[i + 1] = ids[i] == pieces.UnknownId ? Unknown : ids[i] + Shift;
        row[^1] = End;
        return row;
    }
}