using System.Net;
using System.Text.RegularExpressions;

namespace RollCall.Core;

public sealed record ListedName(string Name, string World);

/// <summary>Finds character names in pasted text, one per line: "First Last", "First Last@World", or a spreadsheet row.</summary>
public static partial class NameListParser
{
    [GeneratedRegex(@"(?<![\w'-])(?<name>[A-Z][A-Za-z'\-]{1,14} [A-Z][A-Za-z'\-]{1,14})(?![\w'-])(?:\s*@\s*(?<world>[A-Za-z]+))?")]
    private static partial Regex NamePattern();

    public static List<ListedName> Parse(string text) =>
        text.Split(['\n', '\r', ';', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => NamePattern().Match(line))
            .Where(m => m.Success)
            .Select(m => new ListedName(m.Groups["name"].Value, m.Groups["world"].Value))
            .Distinct()
            .ToList();
}

public sealed record LodestonePage(string FcName, int PageCount, List<ListedName> Members);

/// <summary>Reads the public member list of a free company from the English Lodestone.</summary>
public static partial class LodestoneParser
{
    [GeneratedRegex(@"freecompany/(?<id>\d{5,20})|^\s*(?<id>\d{5,20})\s*$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"entry__freecompany__name"">(?<v>[^<]*)<")]
    private static partial Regex FcNamePattern();

    [GeneratedRegex(@"btn__pager__current"">\s*Page \d+ of (?<v>\d+)")]
    private static partial Regex PagePattern();

    // The page also has a side box of unrelated characters and linkshells, so only rows of the member list count.
    [GeneratedRegex(@"<li class=""entry""><a href=""/lodestone/character/\d+/"" class=""entry__bg"">(?:(?!</li>|<p class=""entry__name"">)[\s\S])*<p class=""entry__name"">(?<name>[^<]+)</p>\s*<p class=""entry__world"">(?:<i[^>]*></i>)?\s*(?<world>[A-Za-z]+)")]
    private static partial Regex MemberPattern();

    [GeneratedRegex(@"freecompany__text__tag"">(?:&laquo;|«)(?<v>[^<]*?)(?:&raquo;|»)<")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"entry__freecompany__gc"">\s*<i[^>]*></i>\s*(?<v>[A-Za-z]+)")]
    private static partial Regex FcWorldPattern();

    [GeneratedRegex(@"estate__text"">\s*Plot (?<plot>\d+), (?<ward>\d+) Ward, (?<district>[^(<]+?) \((?<size>[^)]+)\)")]
    private static partial Regex EstatePattern();

    [GeneratedRegex(@"<a href=""/lodestone/freecompany/(?<id>\d+)/"" class=""entry__freecompany__link"">")]
    private static partial Regex CompanyLinkPattern();

    [GeneratedRegex(@"<p class=""entry__name"">(?<name>[^<]+)</p>\s*<p class=""entry__world"">(?:<i[^>]*></i>)?\s*(?<world>[A-Za-z]+)")]
    private static partial Regex CharacterPattern();

    /// <summary>A free company's own page: name, tag and the address of its house, if it has one.</summary>
    public static FreeCompany ParseCompany(string id, string html)
    {
        var estate = EstatePattern().Match(html);
        // The page's label comes first and reads «Company Tag»; the tag itself is the last match.
        var tag = TagPattern().Matches(html).LastOrDefault()?.Groups["v"].Value ?? "";
        return new FreeCompany(
            id,
            WebUtility.HtmlDecode(FcNamePattern().Match(html).Groups["v"].Value).Trim(),
            WebUtility.HtmlDecode(tag).Trim(),
            estate.Success
                ? new FcHouse(
                    FcWorldPattern().Match(html).Groups["v"].Value,
                    WebUtility.HtmlDecode(estate.Groups["district"].Value).Trim(),
                    int.Parse(estate.Groups["ward"].Value),
                    int.Parse(estate.Groups["plot"].Value),
                    estate.Groups["size"].Value)
                : null);
    }

    /// <summary>Finds one character in a search page. Null: not listed. Empty: listed without a free company.</summary>
    public static string? ParseCompanyIdOf(string html, string name, string world)
    {
        foreach (var entry in html.Split("<div class=\"entry\">").Skip(1))
        {
            var character = CharacterPattern().Match(entry);
            if (character.Success
                && WebUtility.HtmlDecode(character.Groups["name"].Value).Trim().Equals(name, StringComparison.OrdinalIgnoreCase)
                && character.Groups["world"].Value.Equals(world, StringComparison.OrdinalIgnoreCase))
                return CompanyLinkPattern().Match(entry).Groups["id"].Value;
        }

        return null;
    }

    /// <summary>Accepts a Lodestone link or the bare id; only the id is ever used to build a request.</summary>
    public static string? ParseId(string linkOrId)
    {
        var match = IdPattern().Match(linkOrId);
        return match.Success ? match.Groups["id"].Value : null;
    }

    public static LodestonePage ParsePage(string html)
    {
        var name = FcNamePattern().Match(html);
        var pages = PagePattern().Match(html);
        return new LodestonePage(
            WebUtility.HtmlDecode(name.Groups["v"].Value).Trim(),
            pages.Success ? int.Parse(pages.Groups["v"].Value) : 1,
            MemberPattern().Matches(html)
                .Select(m => new ListedName(WebUtility.HtmlDecode(m.Groups["name"].Value).Trim(), m.Groups["world"].Value))
                .ToList());
    }
}
