using DeckBuilder.Contracts;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Web.Services;

public enum ThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>Single in-memory state of the app. Components subscribe to <see cref="Changed"/>.</summary>
public sealed class AppState
{
    public event Action? Changed;

    // API and rules
    public StatusDto? Status { get; set; }
    /// <summary>True once the API answered and the rules are loaded; the app is usable.</summary>
    public bool Ready { get; set; }
    /// <summary>"unreachable", "index" or a message from the API; null when fine.</summary>
    public string? StartupError { get; set; }
    public bool Offline { get; set; }

    // Collection: the index holds only the owned cards (plus basics) returned by the API.
    public CardIndex? Index { get; set; }
    public string? RawText { get; set; }
    public ParsedCollection? Parsed { get; set; }
    public Collection? Collection { get; set; }
    public bool Importing { get; set; }
    public string? ImportError { get; set; }
    public string? ImportErrorDetail { get; set; }

    // Analysis
    public IReadOnlyList<FeasibilityResult>? Ranked { get; set; }
    public Dictionary<string, Deck> Decks { get; } = new(StringComparer.Ordinal);
    public bool Analyzing { get; set; }
    public string AnalysisStatus { get; set; } = "";
    public double AnalysisProgress { get; set; }
    public string? AnalysisError { get; set; }

    // Account
    public bool AuthAvailable { get; set; }
    public IReadOnlyList<string> AuthProviders { get; set; } = [];
    public UserInfo? User { get; set; }

    // Settings
    public Language Language { get; set; } = Language.En;
    public Format? Format { get; set; }
    public ThemeMode Theme { get; set; } = ThemeMode.System;

    public bool HasCollection => Collection is not null && Collection.Cards.Count > 0 && Index is not null;

    public void Notify() => Changed?.Invoke();

    public void ClearResults()
    {
        Ranked = null;
        Decks.Clear();
        AnalysisError = null;
        AnalysisProgress = 0;
        AnalysisStatus = "";
    }
}
