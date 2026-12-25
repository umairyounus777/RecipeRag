namespace RecipeRag.Api.Tests;

public sealed class RecipeValidationTests
{
    [Fact]
    public void RequiresIngredientsAndInstructions()
    {
        var request = new RecipeRequest("Soup", "French", "A soup", 5, 20, 4, [], [], "Test", null);

        var errors = RecipeValidation.Validate(request);

        Assert.Contains(nameof(RecipeRequest.Ingredients), errors.Keys);
        Assert.Contains(nameof(RecipeRequest.Instructions), errors.Keys);
    }

    [Fact]
    public void RejectsInvalidSourceScheme()
    {
        var request = new RecipeRequest("Soup", "French", "A soup", 5, 20, 4, ["Water"], ["Cook it"], "Test", "javascript:alert(1)");

        var errors = RecipeValidation.Validate(request);

        Assert.Contains(nameof(RecipeRequest.SourceUrl), errors.Keys);
    }

    [Fact]
    public void AcceptsValidRecipe()
    {
        var request = new RecipeRequest("Soup", "French", "A soup", 5, 20, 4, ["Water"], ["Cook it"], "Test", "https://example.com/soup");

        Assert.Empty(RecipeValidation.Validate(request));
    }
}
