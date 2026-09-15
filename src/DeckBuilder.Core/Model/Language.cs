namespace DeckBuilder.Core.Model;

public enum Language
{
    En = 0,
    Pl = 1,
}

/// <summary>A short text in both supported languages.</summary>
public sealed class LocalizedText
{
    public string En { get; set; } = "";
    public string Pl { get; set; } = "";

    public string Get(Language language) => language == Language.Pl && Pl.Length > 0 ? Pl : En;

    public static LocalizedText Of(string en, string? pl = null) => new() { En = en, Pl = pl ?? en };
}
