using System.Security.Cryptography;
using System.Text;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.Search.Tests;

/// <summary>A deterministic stand-in for the local model: a vector comes from SHA-256 of the words, so equal texts give equal vectors and shared words lean together.</summary>
public sealed class FakeEmbeddingModel(string name = "fake-model-1", int dimensions = 32) : IEmbeddingModel
{
    public int Calls { get; private set; }

    public List<string> Embedded { get; } = [];

    public List<EmbedRole> Roles { get; } = [];

    public EmbeddingModelInfo Info { get; } = new(name, dimensions, 512);

    public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
        CancellationToken ct)
    {
        Calls++;
        Embedded.AddRange(texts);
        Roles.Add(role);
        return Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>([.. texts.Select(Vector)]);
    }

    public ReadOnlyMemory<float> Vector(string text)
    {
        var v = new float[Info.Dimensions];
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var h = SHA256.HashData(Encoding.UTF8.GetBytes(word.ToUpperInvariant()));
            for (var i = 0; i < v.Length; i++)
                v[i] += (h[i % h.Length] - 127.5f) / 127.5f;
        }

        var norm = MathF.Sqrt(v.Sum(x => x * x));
        if (norm > 0)
            for (var i = 0; i < v.Length; i++)
                v[i] /= norm;
        return v;
    }
}