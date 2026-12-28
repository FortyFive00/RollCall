namespace RollCall.Core;

/// <summary>
/// The name as the game's search sends it: never the full name, only the first name, or the last name marked by a space
/// in front. A full name counts as a first name nobody has, so it finds no one.
/// </summary>
public static class SearchText
{
    /// <summary>The longest first or last name there can be. The game cuts off the rest.</summary>
    private const int MaxLength = 15;

    public static string FirstName(string name) => Cut(Parts(name).FirstOrDefault() ?? "");

    /// <summary>Empty when there is only one name.</summary>
    public static string LastName(string name) => Parts(name) is { Length: > 1 } parts ? $" {Cut(parts[^1])}" : "";

    /// <summary>The last name if there is one: usually rarer, so the answer is less likely to be cut short.</summary>
    public static string Best(string name) => LastName(name) is { Length: > 0 } last ? last : FirstName(name);

    private static string[] Parts(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Cut(string part) => part.Length > MaxLength ? part[..MaxLength] : part;
}
