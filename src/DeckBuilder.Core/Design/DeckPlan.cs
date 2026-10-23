namespace DeckBuilder.Core.Design;

/// <summary>What a card does in a deck, as Claude assigns it; a card may have several.</summary>
public static class Roles
{
    /// <summary>An enabler or a payoff of the engine.</summary>
    public const string Engine = "engine";
    public const string Threat = "threat";
    /// <summary>Removal, counterspells, discard: answers to what the opponent does.</summary>
    public const string Interaction = "interaction";
    /// <summary>Something to do on turns 1-2.</summary>
    public const string Early = "early";
    public const string CardAdvantage = "card-advantage";
    /// <summary>Mana: acceleration or fixing.</summary>
    public const string Ramp = "ramp";
    public const string Protection = "protection";

    public static readonly string[] All = [Engine, Threat, Interaction, Early, CardAdvantage, Ramp, Protection];
}

public static class Paces
{
    public const string Aggro = "aggro";
    public const string Midrange = "midrange";
    public const string Control = "control";
    public const string Combo = "combo";

    public static readonly string[] All = [Aggro, Midrange, Control, Combo];
}

/// <summary>A package of the engine: the cards that make something happen, the cards that turn it into an advantage (by name), and how.</summary>
public sealed record EnginePackage(string Name, IReadOnlyList<string> Enablers, IReadOnlyList<string> Payoffs, string How);

/// <summary>What one card (by name) does in the deck: its roles and why it is there.</summary>
public sealed record CardNote(string Name, IReadOnlyList<string> Roles, string Why);

/// <summary>
/// Claude's idea of a deck: its name, pace, how it wins, its engine, how many lands it plays and a note on each card. It is stored with
/// the deck and is the brief of every later suggestion.
/// </summary>
public sealed record DeckPlan(string Name, string Pace, string Plan, IReadOnlyList<EnginePackage> Engine, int Lands, IReadOnlyList<CardNote> Notes)
{
    public CardNote? NoteOf(string name) => Notes.FirstOrDefault(n => n.Name == name);

    /// <summary>The plan with notes on <paramref name="notes"/>' cards replaced (or added), and only on cards of <paramref name="keep"/> when given.</summary>
    public DeckPlan WithNotes(IEnumerable<CardNote> notes, IReadOnlySet<string>? keep = null)
    {
        var merged = new Dictionary<string, CardNote>(StringComparer.Ordinal);
        foreach (var n in Notes) merged[n.Name] = n;
        foreach (var n in notes) merged[n.Name] = n;
        return this with { Notes = merged.Values.Where(n => keep is null || keep.Contains(n.Name)).ToList() };
    }
}
