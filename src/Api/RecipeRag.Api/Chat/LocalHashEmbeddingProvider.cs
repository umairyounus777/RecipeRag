using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RecipeRag.Api.Chat;

/// <summary>
/// A deterministic local embedding for the first runnable RAG slice.
/// Replace this provider with a hosted semantic embedding model when configured.
/// </summary>
public sealed partial class LocalHashEmbeddingProvider : IEmbeddingProvider
{
    public const int Dimensions = 1536;

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "can", "for", "find", "have", "how", "i", "in", "is", "it", "me", "of", "on", "or", "recipe", "show", "the", "to", "what", "with"
    };

    public float[] CreateEmbedding(string text)
    {
        var vector = new float[Dimensions];
        var tokens = TokenPattern().Matches(text.ToLowerInvariant())
            .Select(match => match.Value)
            .Where(token => token.Length > 1 && !StopWords.Contains(token));

        foreach (var token in tokens)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
            var index = BitConverter.ToUInt32(hash, 0) % Dimensions;
            var sign = (hash[4] & 1) == 0 ? 1f : -1f;
            vector[index] += sign;
        }

        var norm = MathF.Sqrt(vector.Sum(value => value * value));
        if (norm > 0)
        {
            for (var index = 0; index < vector.Length; index++)
                vector[index] /= norm;
        }

        return vector;
    }

    [GeneratedRegex("[\\p{L}\\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();
}
