namespace RecipeRag.Api.Chat;

public sealed record RecipeSearchRequest(string Query);

public sealed record RecipeSearchParameters(
    string SearchQuery,
    string Category,
    int Limit,
    string Language,
    bool NeedsClarification,
    string? ClarifyingQuestion);

public sealed record WikibooksRecipePage(
    long PageId,
    string Title,
    string Snippet,
    string SourceUrl,
    string Wikitext,
    bool ContentTruncated);

public sealed record RecipeSearchResponse(
    RecipeSearchParameters Parameters,
    IReadOnlyList<WikibooksRecipePage> Results);
