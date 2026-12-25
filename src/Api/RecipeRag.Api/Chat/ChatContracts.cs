namespace RecipeRag.Api.Chat;

public sealed record ChatRequest(string Question);

public sealed record ChatSource(
    Guid RecipeId,
    string Name,
    string Cuisine,
    string SourceName,
    string? SourceUrl,
    double Relevance,
    int TotalMinutes);

public sealed record ChatResponse(
    string Answer,
    bool HasGroundedResults,
    double Confidence,
    IReadOnlyList<ChatSource> Sources);
