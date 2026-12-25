using RecipeRag.Api.Ingestion;

namespace RecipeRag.Api.Tests;

public sealed class WikibooksRecipeParserTests
{
    private readonly WikibooksRecipeParser parser = new();

    [Fact]
    public void ParsesCommonRecipeSectionsAndMetadata()
    {
        const string wikitext = """
            A comforting weeknight meal.

            Prep time: 15 minutes
            Cook time: 30 minutes
            Serves: 4

            == Ingredients ==
            * 2 cups rice
            * 1 onion
            * [[Chicken]]

            == Directions ==
            # Heat the pan.
            # Add the onion and cook until soft.
            # Stir in the rice and chicken.
            """;

        var result = parser.Parse("Chicken Rice", wikitext);

        Assert.Equal("Chicken Rice", result.Name);
        Assert.Equal("Wikibooks", result.Cuisine);
        Assert.Equal(15, result.PrepMinutes);
        Assert.Equal(30, result.CookMinutes);
        Assert.Equal(4, result.Servings);
        Assert.Equal(["2 cups rice", "1 onion", "Chicken"], result.Ingredients);
        Assert.Equal(["Heat the pan.", "Add the onion and cook until soft.", "Stir in the rice and chicken."], result.Instructions);
    }

    [Fact]
    public void RejectsPagesWithoutRecipeSections()
    {
        var exception = Assert.Throws<FormatException>(() => parser.Parse("Not a recipe", "This page has no ingredients or method."));

        Assert.Contains("recognizable ingredient and instruction sections", exception.Message);
    }

    [Fact]
    public void RejectsOversizedContent()
    {
        var content = new string('x', 100_001);

        var exception = Assert.Throws<FormatException>(() => parser.Parse("Large recipe", content));

        Assert.Contains("too large", exception.Message);
    }
}
