using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace RecipeRag.Api.Ingestion;

public sealed record ParsedRecipe(
    string Name,
    string Cuisine,
    string Description,
    int PrepMinutes,
    int CookMinutes,
    int Servings,
    string[] Ingredients,
    string[] Instructions);

public sealed class JsonLdRecipeParser
{
    public const string ParserName = "schema-org-jsonld-v1";

    public ParsedRecipe Parse(string jsonLd)
    {
        if (string.IsNullOrWhiteSpace(jsonLd))
            throw new FormatException("Recipe JSON-LD is required.");
        if (jsonLd.Length > 200_000)
            throw new FormatException("Recipe JSON-LD must be 200 KB or smaller.");

        using var document = JsonDocument.Parse(jsonLd, new JsonDocumentOptions { MaxDepth = 32 });
        var recipe = FindRecipe(document.RootElement)
            ?? throw new FormatException("No Schema.org Recipe object was found in the JSON-LD.");

        var name = ReadText(recipe, "name");
        var description = ReadText(recipe, "description");
        var ingredients = ReadTextList(recipe, "recipeIngredient");
        var instructions = ReadInstructions(recipe);

        if (string.IsNullOrWhiteSpace(name)) throw new FormatException("The recipe name is missing.");
        if (string.IsNullOrWhiteSpace(description)) throw new FormatException("The recipe description is missing.");
        if (ingredients.Length == 0) throw new FormatException("The recipe has no ingredients.");
        if (instructions.Length == 0) throw new FormatException("The recipe has no instructions.");

        var prepMinutes = ReadDurationMinutes(recipe, "prepTime");
        var cookMinutes = ReadDurationMinutes(recipe, "cookTime");
        if (prepMinutes == 0 && cookMinutes == 0)
            cookMinutes = ReadDurationMinutes(recipe, "totalTime");

        return new ParsedRecipe(
            name.Trim(),
            ReadText(recipe, "recipeCuisine")?.Trim() ?? "Unspecified",
            description.Trim(),
            prepMinutes,
            cookMinutes,
            ReadServings(recipe),
            ingredients,
            instructions);
    }

    private static JsonElement? FindRecipe(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindRecipe(item);
                if (found.HasValue) return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            if (IsRecipeType(element)) return element;
            if (element.TryGetProperty("@graph", out var graph))
            {
                var found = FindRecipe(graph);
                if (found.HasValue) return found;
            }
        }
        return null;
    }

    private static bool IsRecipeType(JsonElement element)
    {
        if (!element.TryGetProperty("@type", out var type)) return false;
        return type.ValueKind == JsonValueKind.String
            ? IsRecipeName(type.GetString())
            : type.ValueKind == JsonValueKind.Array && type.EnumerateArray()
                .Any(item => item.ValueKind == JsonValueKind.String && IsRecipeName(item.GetString()));
    }

    private static bool IsRecipeName(string? value) =>
        string.Equals(value?.TrimEnd('/').Split('/').Last(), "Recipe", StringComparison.OrdinalIgnoreCase);

    private static string? ReadText(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.Object when value.TryGetProperty("text", out var text) => text.ToString(),
            JsonValueKind.Object when value.TryGetProperty("name", out var name) => name.ToString(),
            JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(item => item.ToString())),
            _ => null
        };
    }

    private static string[] ReadTextList(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return [];
        IEnumerable<JsonElement> items = value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray()
            : [value];
        return items.Select(ReadValueText).Where(text => !string.IsNullOrWhiteSpace(text))
            .Select(text => text!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? ReadValueText(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        if (value.ValueKind == JsonValueKind.Number) return value.ToString();
        if (value.ValueKind != JsonValueKind.Object) return null;
        var valueText = value.TryGetProperty("value", out var itemValue) ? itemValue.ToString() : null;
        var name = value.TryGetProperty("name", out var itemName) ? itemName.ToString() : null;
        if (!string.IsNullOrWhiteSpace(valueText) && !string.IsNullOrWhiteSpace(name))
            return $"{valueText} {name}";
        return valueText ?? name ?? (value.TryGetProperty("text", out var text) ? text.ToString() : null);
    }

    private static string[] ReadInstructions(JsonElement recipe)
    {
        var result = new List<string>();
        if (recipe.TryGetProperty("recipeInstructions", out var instructions))
            AddInstruction(instructions, result, 0);
        return result.Where(step => !string.IsNullOrWhiteSpace(step))
            .Select(step => step.Trim()).Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void AddInstruction(JsonElement value, List<string> result, int depth)
    {
        if (depth > 12) return;
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            if (!string.IsNullOrWhiteSpace(text)) result.Add(text);
            return;
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray()) AddInstruction(item, result, depth + 1);
            return;
        }
        if (value.ValueKind != JsonValueKind.Object) return;

        if (value.TryGetProperty("text", out var stepText) && !string.IsNullOrWhiteSpace(stepText.ToString()))
        {
            result.Add(stepText.ToString());
            return;
        }
        if (value.TryGetProperty("item", out var itemValue))
        {
            AddInstruction(itemValue, result, depth + 1);
            return;
        }
        var beforeNestedSteps = result.Count;
        if (value.TryGetProperty("itemListElement", out var list))
            AddInstruction(list, result, depth + 1);
        if (value.TryGetProperty("step", out var nestedSteps))
            AddInstruction(nestedSteps, result, depth + 1);
        if (result.Count == beforeNestedSteps && value.TryGetProperty("name", out var name) && !string.IsNullOrWhiteSpace(name.ToString()))
            result.Add(name.ToString());
    }

    private static int ReadServings(JsonElement recipe)
    {
        var value = ReadText(recipe, "recipeYield");
        if (string.IsNullOrWhiteSpace(value)) return 1;
        var match = Regex.Match(value, @"\d+", RegexOptions.CultureInvariant);
        return match.Success && int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            ? Math.Clamp(count, 1, 1000)
            : 1;
    }

    private static int ReadDurationMinutes(JsonElement recipe, string property)
    {
        var value = ReadText(recipe, property);
        if (string.IsNullOrWhiteSpace(value)) return 0;
        try
        {
            return (int)Math.Clamp(XmlConvert.ToTimeSpan(value).TotalMinutes, 0, 24 * 60);
        }
        catch (FormatException)
        {
            return 0;
        }
    }
}
