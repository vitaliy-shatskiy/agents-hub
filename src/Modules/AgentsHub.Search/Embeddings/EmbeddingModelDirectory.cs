using System.Security;

namespace AgentsHub.Search.Embeddings;

/// <summary>How a model directory's text is tokenized, chosen by the file the directory holds.</summary>
public enum TokenizerKind
{
    /// <summary><c>vocab.txt</c>: BERT WordPiece.</summary>
    WordPiece,

    /// <summary><c>sentencepiece.bpe.model</c>: SentencePiece with the XLM-RoBERTa id layout.</summary>
    SentencePiece,

    /// <summary><c>tokenizer.json</c> (Hugging Face byte-pair), read when neither file above exists.</summary>
    TokenizerJson
}

public sealed record EmbeddingModelFiles(string Directory, string Model, string Tokenizer, TokenizerKind Kind);

/// <summary>The version of the <c>Embedder</c> service the core and the worker must share. Raise it whenever an rpc changes meaning in a way an old peer would misread.</summary>
public static class EmbedderProtocol
{
    public const int Version = 1;
}

/// <summary>
/// A local model directory, never downloaded: <see cref="ModelFile"/> and one tokenizer file (<see cref="VocabFile"/>, <see cref="SentencePieceFile"/> or <see cref="TokenizerJsonFile"/>).
/// Checked by the core before it starts the worker and again by the worker before it loads.
/// </summary>
public static class EmbeddingModelDirectory
{
    public const string ModelFile = "model.onnx";
    public const string VocabFile = "vocab.txt";
    public const string SentencePieceFile = "sentencepiece.bpe.model";
    public const string TokenizerJsonFile = "tokenizer.json";

    /// <summary>The files of <paramref name="directory"/>.</summary>
    /// <exception cref="EmbeddingUnavailableException">
    /// Not configured, not a local path, unreadable or incomplete. Never another exception: a bad model directory means "no vectors".
    /// </exception>
    public static EmbeddingModelFiles Resolve(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new EmbeddingUnavailableException("no model directory is configured (Embedding:ModelDir)");
        if (directory.Contains("://", StringComparison.Ordinal))
            throw new EmbeddingUnavailableException(
                $"the model directory '{directory}' is an address: the model is a local directory, never fetched");
        if (IsNetworkShare(directory))
            throw new EmbeddingUnavailableException(
                $"the model directory '{directory}' is a network share: the model is a local directory");
        if (!Path.IsPathFullyQualified(directory))
            throw new EmbeddingUnavailableException($"the model directory '{directory}' is not a full path");
        try
        {
            var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            RefuseRemote(dir, $"the model directory '{directory}'");
            if (!Directory.Exists(dir))
                throw new EmbeddingUnavailableException(
                    $"the model directory '{dir}' does not exist or is not readable by this account");
            // a junction or symbolic link is judged by where it leads
            if (new DirectoryInfo(dir).ResolveLinkTarget(true) is { } target)
                RefuseRemote(target.FullName, $"the model directory '{directory}' (a link to '{target.FullName}')");
            var model = Path.Combine(dir, ModelFile);
            if (!File.Exists(model))
                throw new EmbeddingUnavailableException($"the model directory '{dir}' holds no {ModelFile}");
            if (new FileInfo(model).ResolveLinkTarget(true) is { } modelTarget)
                RefuseRemote(modelTarget.FullName, $"the model file '{model}' (a link to '{modelTarget.FullName}')");
            var vocab = Path.Combine(dir, VocabFile);
            if (File.Exists(vocab))
                return new EmbeddingModelFiles(dir, model, vocab, TokenizerKind.WordPiece);
            var pieces = Path.Combine(dir, SentencePieceFile);
            if (File.Exists(pieces))
                return new EmbeddingModelFiles(dir, model, pieces, TokenizerKind.SentencePiece);
            var json = Path.Combine(dir, TokenizerJsonFile);
            if (File.Exists(json))
                return new EmbeddingModelFiles(dir, model, json, TokenizerKind.TokenizerJson);
            throw new EmbeddingUnavailableException(
                $"the model directory '{dir}' holds no tokenizer file ({VocabFile}, {SentencePieceFile} or {TokenizerJsonFile})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException
                                       or SecurityException)
        {
            throw new EmbeddingUnavailableException($"the model directory '{directory}' cannot be read: {ex.Message}",
                ex);
        }
    }

    private static void RefuseRemote(string path, string what)
    {
        if (path.Contains("://", StringComparison.Ordinal))
            throw new EmbeddingUnavailableException(
                $"{what} is an address: the model is a local directory, never fetched");
        if (IsNetworkShare(path))
            throw new EmbeddingUnavailableException($"{what} is a network share: the model is a local directory");
        if (OperatingSystem.IsWindows() && Path.GetPathRoot(path) is { Length: > 0 } root &&
            !root.StartsWith(@"\\", StringComparison.Ordinal)
            && new DriveInfo(root).DriveType == DriveType.Network)
            throw new EmbeddingUnavailableException($"{what} is on a network drive: the model is a local directory");
    }

    /// <summary><c>\\server\share</c> and <c>\\?\UNC\server\share</c>; a local drive's device path (<c>\\?\C:\</c>) is local.</summary>
    private static bool IsNetworkShare(string path)
    {
        var p = path.Replace('/', '\\');
        if (!p.StartsWith(@"\\", StringComparison.Ordinal))
            return false;
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal))
            return p[4..].StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase);
        return true;
    }
}