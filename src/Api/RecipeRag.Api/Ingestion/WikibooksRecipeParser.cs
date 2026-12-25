using System.Globalization;
using System.Text.RegularExpressions;

namespace RecipeRag.Api.Ingestion;

public sealed class WikibooksRecipeParser
{
    public const string ParserName = "wikibooks-wikitext-v1";
    private const int MaxContentCharacters = 100_000;

    private static readonly Regex HeadingPattern = new(@"^\s*=+\s*(?<heading>[^=]+?)\s*=+\s*$", RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex MetadataPattern = new(@"^\s*(?<key>prep(?:aration)?\s*time|cook(?:ing)?\s*time|total\s*time|serves?|yield)\s*:\s*(?<value>.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TemplatePattern = new(@"\{\{[^{}]*(?:\{\{[^{}]*\}\}[^{}]*)*\}\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex TagPattern = new(@"<[^>]+>", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex LinkPattern = new(@"\[\[(?:[^\]|]+\|)?([^\]]+)\]\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ExternalLinkPattern = new(@"\[(?:https?://\S+\s+)?([^\]]+)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex FormattingPattern = new(@"'{2,5}|&nbsp;|<ref[^>]*>.*?</ref>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    public ParsedRecipe Parse(string title, string wikitext)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new FormatException("The Wikibooks page title is missing.");
        if (string.IsNullOrWhiteSpace(wikitext)) throw new FormatException("The Wikibooks page has no recipe content.");
        if (wikitext.Length > MaxContentCharacters) throw new FormatException("The Wikibooks page is too large to import.");

        var lines = wikitext.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sections = FindSections(lines);
        var ingredientLines = FindSectionLines(lines, sections, "ingredient", "what you need");
        var instructionLines = FindSectionLines(lines, sections, "instruction", "direction", "method", "preparation", "procedure", "how to make");

        var ingredients = CleanList(ingredientLines, removeNumber: false);
        var instructions = CleanList(instructionLines, removeNumber: true);
        if (ingredients.Length == 0 || instructions.Length == 0)
            throw new FormatException("The Wikibooks page did not contain recognizable ingredient and instruction sections.");

        var metadata = lines.Select(line => MetadataPattern.Match(CleanText(line))).Where(match => match.Success)
            .ToDictionary(match => match.Groups["key"].Value.ToLowerInvariant(), match => match.Groups["value"].Value.Trim(), StringComparer.OrdinalIgnoreCase);

        var prep = ReadMinutes(metadata, "prep time", "preparation time");
        var cook = ReadMinutes(metadata, "cook time", "cooking time");
        if (prep == 0 && cook == 0) cook = ReadMinutes(metadata, "total time");
        var servings = ReadNumber(metadata, "serves", "serve", "yield");
        var description = BuildDescription(lines, title);

        return new ParsedRecipe(CleanText(title), "Wikibooks", description, prep, cook, servings, ingredients, instructions);
    }

    private static Dictionary<string, (int Start, int End)> FindSections(string[] lines)
    {
        var matches = lines.Select((line, index) => (line, index, match: HeadingPattern.Match(line)))
            .Where(item => item.match.Success).ToArray();
        var result = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < matches.Length; index++)
        {
            var heading = CleanText(matches[index].match.Groups["heading"].Value).ToLowerInvariant();
            var end = index + 1 < matches.Length ? matches[index + 1].index : lines.Length;
            result[heading] = (matches[index].index + 1, end);
        }
        return result;
    }

    private static IEnumerable<string> FindSectionLines(string[] lines, Dictionary<string, (int Start, int End)> sections, params string[] names)
    {
        foreach (var section in sections)
            if (names.Any(name => section.Key.Contains(name, StringComparison.OrdinalIgnoreCase)))
                return lines[section.Value.Start..section.Value.End];
        return [];
    }

    private static string[] CleanList(IEnumerable<string> rawLines, bool removeNumber)
    {
        return rawLines.Select(line => line.Contains('|') ? line[(line.IndexOf('|') + 1)..] : line)
            .Select(CleanText)
            .Select(line => Regex.Replace(line, removeNumber ? @"^\s*[#;:*]+\s*(?:\d+[.)]?\s*)?" : @"^\s*[*;:]+\s*", "", RegexOptions.CultureInvariant))
            .Select(line => Regex.Replace(line, @"^\s*\d+[.)]\s*", "", RegexOptions.CultureInvariant).Trim())
            .Where(line => line.Length >= 2 && !line.StartsWith("#REDIRECT", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
    }

    private static string BuildDescription(string[] lines, string title)
    {
        var text = string.Join(" ", lines.TakeWhile(line => !HeadingPattern.IsMatch(line)).Select(CleanText).Where(line => line.Length > 0));
        if (text.Length == 0) text = $"A Wikibooks recipe for {CleanText(title)}.";
        return text.Length > 2000 ? text[..2000].TrimEnd() : text;
    }

    private static string CleanText(string value)
    {
        var text = TemplatePattern.Replace(value, " ");
        text = TagPattern.Replace(text, " ");
        text = LinkPattern.Replace(text, "$1");
        text = ExternalLinkPattern.Replace(text, "$1");
        text = FormattingPattern.Replace(text, " ");
        return Regex.Replace(text, @"\s+", " ", RegexOptions.CultureInvariant).Trim();
    }

    private static int ReadMinutes(Dictionary<string, string> metadata, params string[] keys)
    {
        var value = keys.Select(key => metadata.GetValueOrDefault(key)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        if (value is null) return 0;
        var match = Regex.Match(value, @"(?<hours>\d+)\s*(?:h|hr|hours?)?\s*(?<minutes>\d+)?\s*(?:m|min|minutes?)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return 0;
        var hasHourUnit = Regex.IsMatch(value, @"\b(?:h|hr|hours?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var hours = hasHourUnit && int.TryParse(match.Groups["hours"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedHours) ? parsedHours : 0;
        var minutes = int.TryParse(match.Groups["minutes"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMinutes) ? parsedMinutes : 0;
        if (!hasHourUnit && minutes == 0 && int.TryParse(match.Groups["hours"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var standaloneMinutes))
            minutes = standaloneMinutes;
        return Math.Clamp(hours * 60 + minutes, 0, 24 * 60);
    }

    private static int ReadNumber(Dictionary<string, string> metadata, params string[] keys)
    {
        var value = keys.Select(key => metadata.GetValueOrDefault(key)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        var match = value is null ? null : Regex.Match(value, @"\d+", RegexOptions.CultureInvariant);
        return match is { Success: true } && int.TryParse(match.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? Math.Clamp(number, 1, 1000) : 1;
    }
}
