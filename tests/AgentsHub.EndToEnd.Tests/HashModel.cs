using System.Security.Cryptography;
using System.Text;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A deterministic model: a text's vector comes from SHA-256 of the text, unless <see cref="Script" /> answers.</summary>
public sealed class HashModel(string name = "fake-model-1", int dimensions = 32) : IEmbeddingModel
{
    private readonly List<IReadOnlyList<string>> _calls = [];
    private readonly List<EmbedRole> _roles = [];

    public IReadOnlyList<IReadOnlyList<string>> Calls => _calls;
    public IReadOnlyList<EmbedRole> Roles => _roles;
    public Func<string, float[]?>? Script { get; set; }
    public EmbeddingModelInfo Info { get; } = new(name, dimensions, 512);

    public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
        CancellationToken ct)
    {
        lock (_calls)
        {
            _calls.Add([.. texts]);
            _roles.Add(role);
        }

        return Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>([
            .. texts.Select(t => (ReadOnlyMemory<float>)(Script?.Invoke(t) ?? Vector(t)))
        ]);
    }

    public float[] Vector(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        var v = new float[Info.Dimensions];
        for (var i = 0; i < v.Length; i++)
            v[i] = (hash[i % hash.Length] - 127.5f) / 127.5f;
        var norm = MathF.Sqrt(v.Sum(x => x * x));
        for (var i = 0; i < v.Length; i++)
            v[i] /= norm;
        return v;
    }
}
