namespace AgentsHub.Worker.Indexer;

internal static class Pooling
{
    /// <summary>
    /// One row's pooled vector, not normalised. Last suits decoder models: only their last token has seen the whole
    /// text.
    /// </summary>
    public static float[] Pool(PoolingKind kind, ReadOnlySpan<float> hidden, ReadOnlySpan<long> mask, int row,
        int tokens, int dimensions)
    {
        return kind switch
        {
            PoolingKind.Cls => hidden.Slice(row * tokens * dimensions, dimensions).ToArray(),
            PoolingKind.Last => Last(hidden, mask, row, tokens, dimensions),
            _ => Mean(hidden, mask, row, tokens, dimensions)
        };
    }

    /// <summary>The vector of the row's last unmasked token; zeros for a row with none.</summary>
    public static float[] Last(ReadOnlySpan<float> hidden, ReadOnlySpan<long> mask, int row, int tokens, int dimensions)
    {
        for (var t = tokens - 1; t >= 0; t--)
            if (mask[row * tokens + t] != 0)
                return hidden.Slice((row * tokens + t) * dimensions, dimensions).ToArray();
        return new float[dimensions];
    }

    /// <summary>
    ///     The mean of the row's unmasked token vectors (rows x tokens x dimensions); zeros for a row with none.
    /// </summary>
    public static float[] Mean(ReadOnlySpan<float> hidden, ReadOnlySpan<long> mask, int row, int tokens, int dimensions)
    {
        var sum = new double[dimensions];
        var kept = 0;
        for (var t = 0; t < tokens; t++)
        {
            if (mask[row * tokens + t] == 0)
                continue;
            kept++;
            var token = hidden.Slice((row * tokens + t) * dimensions, dimensions);
            for (var d = 0; d < dimensions; d++)
                sum[d] += token[d];
        }

        var mean = new float[dimensions];
        if (kept > 0)
            for (var d = 0; d < dimensions; d++)
                mean[d] = (float)(sum[d] / kept);
        return mean;
    }

    /// <summary>
    ///     Scales to length 1 in place; false, leaving the vector untouched, when it has no direction or a non-number.
    /// </summary>
    public static bool Normalise(Span<float> vector)
    {
        var sum = 0d;
        foreach (var x in vector)
        {
            if (!float.IsFinite(x))
                return false;
            sum += (double)x * x;
        }

        var length = Math.Sqrt(sum);
        if (length is 0 || !double.IsFinite(length))
            return false;
        for (var i = 0; i < vector.Length; i++)
            vector[i] = (float)(vector[i] / length);
        return true;
    }
}