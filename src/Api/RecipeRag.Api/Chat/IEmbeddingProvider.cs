namespace RecipeRag.Api.Chat;

public interface IEmbeddingProvider
{
    float[] CreateEmbedding(string text);
}
